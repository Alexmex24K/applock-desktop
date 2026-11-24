# Fase 0 — Diseño: servicio de Windows + agentes por sesión

Estado: **propuesta, pendiente de visto bueno.** No hay código escrito para esto. Nada de lo que
sigue está implementado ni probado; lo que no se ha verificado todavía lo pone al lado.

Objetivo: pasar de «AppLock protege la sesión de una persona» a «AppLock protege el equipo»:
todas las cuentas, las que existen y las que se creen después, con PIN y política únicos por
máquina, y sin que un usuario estándar pueda apagarlo.

---

## 0. Lo que hay que decidir antes de seguir

Este diseño se separa del enunciado en un punto. Hay además varias decisiones que son tuyas. Las
pongo aquí arriba para que no queden enterradas; el detalle de cada una está en su sección.

### 0.1 La desviación: tres procesos, no dos

El enunciado propone que el **agente de UI** de cada sesión ejecute la ocultación. Así no se cumple
el requisito principal. El agente de UI corre como el usuario, y un usuario estándar puede terminar
cualquier proceso suyo desde el Administrador de tareas. Con el agente muerto nadie reimpone la
ocultación y nadie cierra las ventanas nuevas de una aplicación bloqueada: la protección se apaga
con un clic, que es justo lo que H30 costó cerrar en el modelo actual.

Propuesta: separar el agente en dos.

| Proceso | Cuenta | Sesión | Qué hace | ¿Lo puede matar un usuario estándar? |
|---|---|---|---|---|
| **Servicio** `AppLock.Service.exe` | LocalSystem | 0 | Política, PIN, persistencia, supervisión | No |
| **Ejecutor** `AppLock.Service.exe --enforcer` | LocalSystem | la del usuario | Oculta, vigila y cierra ventanas. **Sin UI** | No |
| **Agente** `AppLock.exe` | el usuario | la del usuario | Bandeja, PIN, overlay, atajos. **Sin poder** | Sí, y no pasa nada |

El ejecutor es un proceso SYSTEM que el servicio lanza **dentro** de la sesión del usuario
(duplicando su propio token y cambiando `TokenSessionId`: la técnica documentada que usan
`PsExec -s -i` y las herramientas de gestión). Tiene acceso al escritorio `WinSta0\Default` de esa
sesión, así que `SetWinEventHook`, `ShowWindowAsync` y `EnumWindows` funcionan sobre las ventanas
del usuario. El usuario estándar no puede abrirlo, suspenderlo, depurarlo ni terminarlo.

Efecto colateral bueno: desaparece la limitación de UIPI de `05-seguridad-limitaciones.md` §6.4.3.
Un proceso con integridad System puede manipular ventanas de procesos elevados (integridad High).

La regla que evita convertir esto en un agujero: **el ejecutor no crea ventanas.** Un proceso SYSTEM
con ventanas en el escritorio de un usuario es la receta clásica de un *shatter attack*. Los
ganchos `WINEVENT_OUTOFCONTEXT` sólo necesitan un hilo que bombee mensajes, no una ventana, así que
el `MessageLoopThread` actual sirve tal cual. Toda la interfaz vive en el agente, sin privilegios.

### 0.2 Decisiones pendientes, con la recomendación

| # | Pregunta | Recomendación | Sección |
|---|---|---|---|
| D1 | ¿Aceptas el ejecutor SYSTEM por sesión (0.1)? | **Sí.** Sin él no se cumple el requisito principal | 2 |
| D2 | ¿Un único PIN (administración = desbloqueo) o dos? | **Uno.** «El usuario estándar no tiene el PIN» implica que tampoco desbloquea. Dos PIN es otra política, y puede añadirse después | 4.4 |
| D3 | Longitud del PIN de administración | **6–8 dígitos, mínimo 6.** Con 4 dígitos y tiempo ilimitado, un usuario estándar lo saca en semanas | 4.4 |
| D4 | Estado inicial de una sesión nueva | **Bloqueado por defecto** (política de máquina `LockAllOnStartup = true`). Configurable | 3.3 |
| D5 | ¿Preferencias cosméticas por usuario? | **Sí:** tema y posición del overlay en `%LOCALAPPDATA%`. Lo demás, máquina | 3.3 |
| D6 | Cifrado del estado | **DPAPI de la cuenta SYSTEM** en vez de `LocalMachine`, más ACL. El motivo está en 5.2 | 5.2 |
| D7 | Arranque en cada sesión | **Lo lanza el servicio** al abrirse la sesión, no `HKLM\Run` ni una tarea programada. Comparativa en 6.1 | 6 |
| D8 | ¿La desinstalación pide también el PIN? | **No.** Ya exige administrador, y un PIN que el administrador puede saltarse con `sc delete` sólo aparenta proteger | 8.3 |
| D9 | ¿Registrar el servicio para modo seguro? | **Sí**, `SafeBoot\Minimal` y `SafeBoot\Network`. Pendiente de validar en un spike | 10 |

---

## 1. Modelo de amenazas objetivo

### 1.1 El supuesto, y es una condición

> **La protección vale sólo si quien usa el equipo inicia sesión con una cuenta estándar, y la
> cuenta de administrador la reserva el operador.**
>
> Si el usuario tiene una cuenta de administrador, o conoce su contraseña, AppLock no le detiene:
> puede parar el servicio, borrar el estado o desinstalar. Eso es correcto y no se va a intentar
> impedir.

Esta frase va en el README, en el asistente de instalación y en `05-seguridad-limitaciones.md`. Si
el operador no puede cumplirla, AppLock multiusuario no le da lo que promete.

### 1.2 Actores, antes y después

| Actor | Hoy (por usuario) | Con esta arquitectura |
|---|---|---|
| A1 Curioso ocasional | Protegido | Protegido |
| A2 Usuario insistente con cuenta estándar | Protegido en gran medida; puede matar AppLock y su guardián | **Protegido.** No puede matar servicio ni ejecutor, ni tocar la configuración |
| A3 Administrador local | No protegido | **No protegido, y a propósito.** Es el operador |
| A4 Acceso físico (USB, disco montado) | No protegido | No protegido. BitLocker + contraseña de firmware |
| A5 Otra cuenta de Windows | No aplica | **Protegido**, incluidas cuentas creadas después de instalar |
| A6 Malware en la sesión del usuario | No protegido | Como A2 si corre como usuario estándar; como A3 si se eleva |

### 1.3 Lo que sigue sin cubrirse

- **Nada de drivers, protección de procesos, ocultación de procesos ni `RtlSetProcessIsCritical`.**
  Se mantiene lo decidido en `07-hardening.md` §8.3.
- **AppLock oculta ventanas; no impide ejecutar programas.** Si el operador quiere que un programa
  no se pueda ejecutar en absoluto, la herramienta correcta es AppLocker o WDAC. Hay que decirlo en
  la documentación: un usuario estándar que copie un ejecutable portátil a su perfil puede evadir
  la identificación por ruta (ver 9).
- **Un PIN tecleado delante de otra persona** sigue siendo un PIN comprometido.

---

## 2. Arquitectura

```
┌───────────────────────── Sesión 0 ─────────────────────────┐
│  AppLock.Service.exe  (LocalSystem, auto, recuperación SCM)│
│    SessionSupervisor   ← SERVICE_CONTROL_SESSIONCHANGE     │
│    PolicyStore         ← %ProgramData%\AppLock (DPAPI+ACL) │
│    PinService          ← único punto que ve el verificador │
│    LockBroker          ← estado de bloqueo por usuario     │
│    PipeServer   \\.\pipe\AppLock.Enforcer.v1  (sólo SYSTEM)│
│                 \\.\pipe\AppLock.Client.v1    (interactivo)│
└──────┬──────────────────────────────────┬──────────────────┘
       │ CreateProcessAsUser               │ CreateProcessAsUser
       │ (token SYSTEM, TokenSessionId=N)  │ (WTSQueryUserToken(N))
┌──────▼────────────── Sesión N ──────────▼──────────────────┐
│  AppLock.Service.exe --enforcer      AppLock.exe (agente)  │
│  SYSTEM · sin ventanas               usuario · WPF         │
│    LockManager (el de hoy)             Bandeja, overlay    │
│    WindowTracker / Concealer           PIN pad, atajos     │
│    ProcessMonitor (sólo sesión N)      Configuración       │
│    IdleMonitor                         IAppLauncher        │
│         │                                   │              │
│         └──── Enforcer.v1 ──┐   ┌── Client.v1 ┘            │
└─────────────────────────────┼───┼──────────────────────────┘
                              ▼   ▼
                          (al servicio)
```

El ejecutor y el agente **no se hablan entre sí**. Todo pasa por el servicio, que es el único que
decide. Así hay un solo sitio donde razonar sobre permisos.

### 2.1 Flujo: bloquear

```
Agente (atajo / botón)  ─ Lock{appIds} ─▶  Servicio
   Servicio: bloquear nunca pide PIN (invariante 5.3). Acepta de cualquier cliente de esa sesión.
   Servicio ─ Lock{appIds} ─▶ Ejecutor(N) ─▶ LockManager.LockAsync (código actual)
   Ejecutor ─ LockStateReport{mementos} ─▶ Servicio ─▶ persiste antes de responder
   Servicio ─ StatusChanged ─▶ Agente(N) ─▶ overlay y lista
```

### 2.2 Flujo: desbloquear

```
Agente: PIN pad  ─ Unlock{appIds, pin} ─▶  Servicio
   Servicio: PinService.Verify (lockout global de máquina, persistido)
     ✗ ─▶ Denied{remaining, lockout}
     ✓ ─▶ Ejecutor(N): Unlock{appIds}
            └─ si no había ventanas que devolver (H28): Servicio ─ Launch{path} ─▶ Agente(N)
               (se lanza como el usuario, NUNCA desde el ejecutor: sería lanzar Chrome como SYSTEM)
```

El PIN va en la misma petición que la acción, así que no hay un estado «autorizado» del que
aprovecharse entre dos mensajes. Las operaciones de administración, que son varias seguidas, usan
una elevación ligada a la conexión (4.4).

### 2.3 Flujo: la aplicación bloqueada intenta abrirse

```
Ejecutor(N): WinEvent / barrido  ─▶ LockManager (igual que hoy: oculta, cierra la ventana nueva)
   Ejecutor ─ AccessAttempt{appId} ─▶ Servicio ─▶ Agente(N): muestra el PIN pad
   Si el agente no está, el servicio lo relanza (6.3). El bloqueo no depende de él.
```

---

## 3. Reparto de `AppLock.Core`

### 3.1 Interfaces

| Interfaz | Servicio | Ejecutor | Agente | Nota |
|---|---|---|---|---|
| `ILogger` | ✔ | ✔ | ✔ | Tres ficheros: `ProgramData\…\logs` (servicio y ejecutores) y `%LOCALAPPDATA%\…\logs` (agente) |
| `IAuditLog` | ✔ único escritor | → servicio | → servicio | La auditoría es de máquina; nadie más escribe en ella |
| `IStateStore` | ✔ `MachineStateStore` | — | `UserPreferencesStore` | El del agente no guarda nada de seguridad |
| `ISecretProtector` | ✔ | — | — | `DpapiProtector` con ámbito parametrizable (5.2) |
| `IConfigurationService` | ✔ autoritativo | lectura (instantánea) | lectura remota | Se parte en `IPolicyReader` + `IPolicyWriter`, ver 3.2 |
| `IPinService` | ✔ | — | proxy remoto | El agente nunca ve el `PinVault` |
| `ILockManager` | `LockBroker` (fachada por sesión) | ✔ `LockManager` actual | proxy `RemoteLockManager` | Los modelos de vista siguen hablando con `ILockManager` |
| `IProcessMonitor` | — | ✔ filtrado a su `SessionId` | — | Hoy enumera todo el equipo; en multisesión eso mezclaría Chrome de dos usuarios |
| `IWindowEnumerator` / `IWindowConcealer` / `IWindowTracker` | — | ✔ | — | Sin cambios de código previstos |
| `IAppLauncher` | — | → servicio → agente | ✔ `ShellAppLauncher` | Lanzar siempre como el usuario |
| `IIdleMonitor` | — | ✔ | — | En el ejecutor porque no se puede matar. `GetLastInputInfo` desde SYSTEM en la sesión: **a validar** |
| `ISessionMonitor` | ✔ vía SCM | — | — | `SystemEvents` pasa a notificaciones de servicio (7) |
| `IAppInventoryService` | — | — | ✔ | Recorre el menú Inicio del usuario; es sólo un selector |
| `IIconService` | — | — | ✔ caché propia | Cada agente extrae los iconos de la ruta. No hay carpeta compartida escribible |
| `IStartupManager` | **desaparece** | | | Lo sustituye el servicio (6) |
| `Guardian`, `DetachedProcess`, `CleanExitSignal` | **desaparecen** | | | Los sustituyen la recuperación del SCM y la supervisión del servicio |
| `IUiDispatcher`, bandeja, atajos, overlay, diálogos | — | — | ✔ | Sin cambios de fondo |

`LockManager` no se reescribe. Hoy persiste por su cuenta (`UpdateApp(... IsLocked,
ConcealedWindows)` + `Save()`). Pasa a hacerlo a través de un `ILockStateSink` que en el ejecutor
envía el informe al servicio. En las pruebas unitarias actuales ese sink es el mismo
`ConfigurationService` de hoy, así que las 71 unitarias deberían seguir valiendo con cambios
mínimos.

### 3.2 Partir la configuración

`IConfigurationService` mezcla tres cosas que ahora tienen dueños distintos:

```
IPolicyReader    Apps, Settings(política), FindById/FindByPath, Changed   → servicio, ejecutor, agente
IPolicyWriter    AddApp, RemoveApp, UpdateApp, UpdateSettings, PinVault   → sólo servicio
ILockStateSink   IsLocked + ConcealedWindows por app                       → ejecutor → servicio
```

### 3.3 Partir el modelo de datos

El `AppLockState` de hoy tiene un solo dueño y un solo usuario. Pasa a ser:

```
MachineState (servicio, ProgramData, cifrado)
├── schemaVersion: 2
├── pin: PinVault                          (el mismo formato; lockout global de máquina)
├── policy: MachinePolicy                  (AppSettings menos lo cosmético)
├── apps: ProtectedApp[]                   (sin IsLocked ni ConcealedWindows)
└── lockState: { "<SID de usuario>": UserLockState }
        UserLockState
        ├── locked: [appId]                (sobrevive a cierre de sesión y reinicio)
        └── sessions: { "<SessionId>:<LogonTime>": ConcealedWindow[] }
                                            (mementos de HWND: mueren con la sesión)

UserPreferences (agente, %LOCALAPPDATA%\AppLock\prefs.json, en claro, sin secretos)
└── theme, lockOverlay*, startMinimized
```

Por qué partido así:

- **El bloqueo es por usuario, no por máquina.** El Chrome de Ana y el de Luis son procesos y
  ventanas distintos. «BLOQUEAR TODO» en la sesión de Ana no toca la de Luis.
- **Los mementos son por sesión.** Un `HWND` sólo significa algo dentro de su sesión, y dos
  sesiones pueden tener el mismo valor numérico. La clave incluye la hora de inicio de sesión para
  no confundir la sesión 2 de hoy con la sesión 2 de ayer.
- **Estado inicial (D4):** una sesión nueva arranca con las apps de la política bloqueadas si
  `LockAllOnStartup` está activo. En el uso que describe el encargo (el operador decide, el usuario
  no tiene el PIN) lo coherente es que venga activado.
- **Lo cosmético por usuario (D5):** tema y overlay no afectan a la seguridad, y obligar al
  operador a meter el PIN para que alguien cambie a tema claro sería fricción sin motivo. Los
  atajos **son política**: apagarlos no desprotege nada, pero dejaría a otros usuarios sin forma de
  desbloquear con el teclado.

---

## 4. Canal de comunicación

### 4.1 Dos tuberías, dos ACL

| Tubería | Quién se conecta | DACL (protegida, sin herencia) |
|---|---|---|
| `\\.\pipe\AppLock.Enforcer.v1` | Ejecutores | `SYSTEM`: lectura/escritura/crear instancia. **Nadie más** |
| `\\.\pipe\AppLock.Client.v1` | Agentes y consola de administración | `SYSTEM`: todo · `INTERACTIVE (S-1-5-4)`: `ReadWrite` **sin `CreateNewInstance`** · **Deny** `NETWORK (S-1-5-2)` |

Detalles que importan:

- **`CreateNewInstance` es `FILE_APPEND_DATA`.** Conceder `GENERIC_WRITE` a los usuarios les
  dejaría crear instancias propias de la tubería y hacerse pasar por el servicio. Se concede
  `PipeAccessRights.ReadWrite`, que no la incluye. Tiene que haber una prueba que falle si alguien
  «simplifica» la ACL.
- **`FirstPipeInstance`** en la primera instancia de cada tubería. Si otro proceso ya creó el
  nombre (*pipe squatting*), el servicio no arranca en silencio: falla con ruido en el registro de
  eventos.
- **Clientes remotos:** las tuberías con nombre son accesibles por SMB. El `Deny NETWORK` lo
  cierra por ACL. Además, `PIPE_REJECT_REMOTE_CLIENTS`: **a validar** si `NamedPipeServerStreamAcl`
  lo pone por defecto; si no, se crea la tubería con `CreateNamedPipe` por P/Invoke.
- `System.IO.Pipes.AccessControl` está en el runtime compartido de .NET 9 (comprobado en esta
  máquina). No hace falta NuGet.

### 4.2 Autenticación en los dos sentidos

**El servicio autentica al cliente.** Al aceptar cada conexión:

1. `GetNamedPipeClientProcessId` y `GetNamedPipeClientSessionId`.
2. `ImpersonateNamedPipeClient` → token → SID de usuario, grupos y elevación.
3. Clasificación:

| Tubería | Condición | Rol concedido |
|---|---|---|
| Enforcer | token = `S-1-5-18` **y** PID ∈ ejecutores que este servicio lanzó **y** sesión coincide | `Enforcer(sesión)` |
| Client | PID = agente que este servicio lanzó en esa sesión | `Agent(sesión, SID)` |
| Client | token elevado con `BUILTIN\Administrators` habilitado (no *deny-only*) | `Admin` |
| Client | cualquier otro proceso interactivo | `Anonymous(sesión, SID)` |

Sobre el PID: el servicio **mantiene abierto el handle** de cada proceso que lanza, así que ese PID
no se puede reciclar mientras la conexión exista. En el ejecutor esto es autenticación de verdad:
es SYSTEM, el usuario no puede inyectarse en él. **En el agente no lo es**: el usuario puede
inyectar código en un proceso suyo. De ahí la regla siguiente.

**Regla de diseño: el agente no es de confianza.** Todo lo que un agente puede pedir es inocuo o
exige el PIN en la misma petición. Un cliente falso (`Anonymous`) o un agente comprometido puede:

| Petición | ¿Permitida sin PIN? | Consecuencia si la hace un atacante |
|---|---|---|
| Consultar el estado **de su propia sesión** | Sí | Ve lo que ya ve el overlay |
| Bloquear apps de su propia sesión | Sí | Se bloquea a sí mismo |
| Desbloquear / cambiar política / cambiar PIN | **Con PIN** | Cada intento consume del lockout **global de máquina** |
| Nada sobre otras sesiones | Nunca | La sesión la fija el servicio a partir del handle, no el mensaje |

La diferencia entre `Agent` y `Anonymous` sólo sirve para una cosa: el servicio **empuja** eventos
(«muestra el PIN pad», «lanza esta app») únicamente al agente que lanzó. Un proceso cualquiera no
puede ponerse a recibir las peticiones de PIN de la sesión.

**El cliente autentica al servicio.** El agente va a enviar el PIN, así que antes de hacerlo tiene
que saber que al otro lado está el servicio y no un impostor que lo recolecta:

1. `GetNamedPipeServerProcessId` sobre la conexión.
2. `QueryServiceStatusEx("AppLock")` → `dwProcessId` del servicio según el SCM. Un usuario
   estándar tiene `SERVICE_QUERY_STATUS` por defecto.
3. Si no coinciden: no se envía nada, se avisa en la interfaz y se registra.

Con `FirstPipeInstance` y la ACL sin `CreateNewInstance`, un impostor sólo podría existir si el
servicio está parado, y parar el servicio exige ser administrador.

### 4.3 Protocolo

- **Marco:** `uint32` de longitud (little-endian, máximo 64 KiB) + JSON UTF-8. `System.Text.Json`
  con contexto generado en compilación, sin reflexión.
- **Apretón de manos:** `Hello{protocol: 1, role, version}` ↔ `Welcome{protocol, session, role}`.
  Versión incompatible = desconexión con motivo, no «hacer lo que se pueda».
- **Petición/respuesta** con `id` de correlación, más **eventos empujados** por el servicio sin id.
- **Tiempos:** petición sin respuesta en 10 s = fallo. Un cliente que no manda nada en 30 s recibe
  un `Ping`; si no contesta, se cierra.
- Mensajes iniciales (la lista completa se cerrará en la fase de implementación):

```
Agente → Servicio   GetStatus · Lock{appIds} · LockAll · Unlock{appIds, pin} · UnlockAll{pin}
                    Elevate{pin} · AddApp{…} · RemoveApp{id} · UpdatePolicy{…} · ChangePin{old,new}
Servicio → Agente   StatusChanged · ShowPinPrompt{appId} · Launch{path} · PolicyChanged
Ejecutor → Servicio LockStateReport{appId, locked, mementos} · AccessAttempt{appId} · Audit{…} · Idle
Servicio → Ejecutor Policy{snapshot} · Lock{appIds} · Unlock{appIds} · EnforceNow · ReleaseAll · Exit
Admin    → Servicio SetInitialPin{pin} · ResetPin · ReleaseAll · Status
```

### 4.4 PIN, elevación y fuerza bruta

- El PIN viaja **en claro por la tubería local.** Es memoria del kernel entre dos procesos de la
  misma máquina, con ACL y servidor autenticado. Cifrarlo encima no añade nada frente a quien
  podría leer esa memoria.
- **Elevación por conexión** para administrar: `Elevate{pin}` marca esa conexión como
  administradora durante 5 minutos, o hasta desconectar, lo que ocurra antes. Así el operador abre
  Configuración, mete el PIN una vez y cambia varias cosas. Se ata a la conexión, no a un token que
  se pueda copiar.
- **Lockout global y persistido.** Hoy el contador vive en el `state.dat` del usuario. Ahora es uno
  por máquina, en el estado del servicio, que el usuario no puede leer ni borrar. Abrir cien
  conexiones no da cien contadores.
- **La cuenta que justifica D3.** Con 4 dígitos, 5 intentos y un tope de 15 minutos de espera, un
  usuario estándar que dedique días a probar recorre las 10 000 combinaciones en un plazo de
  **semanas**, y la mitad del espacio le basta de media. Hasta ahora el PIN corto se defendía
  porque el atacante tenía que estar sentado en el sitio un momento. Aquí tiene todo el tiempo del
  mundo. Recomendación: PIN de administración de **6 a 8 dígitos** (mejora 8.5.1 de
  `07-hardening.md`, ya prevista). Con 6 dígitos el mismo cálculo pasa a años. Además, cada fallo
  queda en la auditoría, así que el operador lo ve.

---

## 5. Persistencia

### 5.1 Dónde vive cada cosa

```
%ProgramFiles%\AppLock\                 binarios                        (heredado: sólo admin escribe)
%ProgramData%\AppLock\                  SYSTEM: Full · Administrators: Full · nadie más
    state.dat / state.bak / state.tmp   MachineState cifrado (5.2)
    logs\service.log, audit.jsonl       registro y auditoría de máquina
%LOCALAPPDATA%\AppLock\                 el usuario
    prefs.json                          preferencias cosméticas (D5)
    icons\  logs\agent.log              caché y registro del agente
HKLM\SYSTEM\CurrentControlSet\Services\AppLock   (heredado: sólo admin escribe)
```

**Los usuarios estándar no pueden ni leer** `%ProgramData%\AppLock`. El enunciado pedía negar
escritura y borrado. Hay que negar también la lectura, por dos motivos: 5.2 explica el primero; el
segundo es que la lista de aplicaciones protegidas y los intentos fallidos también son información.

### 5.2 Cifrado: por qué no `DPAPI LocalMachine` (D6)

`CRYPTPROTECT_LOCAL_MACHINE` cifra con una clave de la máquina, y **cualquier proceso de cualquier
usuario del equipo puede descifrar ese blob.** Si un usuario estándar pudiera leer `state.dat`, lo
descifraría y atacaría el PIN sin conexión, sin lockout. Con `LocalMachine` toda la protección
recae en la ACL de lectura. El cifrado sólo añadiría algo frente a una copia del fichero sacada del
equipo, y ni eso: la clave de máquina está en el mismo disco.

DPAPI-NG con el descriptor `LOCAL=machine` tiene la misma semántica y no aporta nada. Los
descriptores `SID=` están pensados para dominio.

**Propuesta:** el servicio llama a `CryptProtectData` **sin** `LOCAL_MACHINE`, es decir, con el
ámbito de usuario, y el usuario es SYSTEM. La clave maestra es la de `S-1-5-18`, y sólo un proceso
que corre como SYSTEM puede descifrar. Un administrador puede llegar a eso, y ya está fuera del
modelo. Un usuario estándar no, aunque la ACL fallara. Son dos defensas independientes en vez de
una. Es el mismo `DpapiProtector` de hoy con el ámbito como parámetro, y con otra entropía
(`AppLock.Desktop/v2/machine-state`), para que un blob de la versión por usuario nunca se confunda
con uno de máquina.

### 5.3 ACL y la carpeta ocupada de antemano

`%ProgramData%` deja por defecto a cualquier usuario **crear subcarpetas**, y el que la crea queda
como propietario (`CREATOR OWNER`). Un usuario estándar podría crear `%ProgramData%\AppLock` antes
de la instalación y conservar control total sobre ella. El instalador y el servicio, al arrancar:

1. Si la carpeta existe y su propietario no es `SYSTEM` ni `Administrators`: toman posesión y
   **reemplazan** la DACL. No basta con añadir entradas a la existente.
2. Aplican una DACL **protegida** (sin herencia): `SYSTEM:F`, `Administrators:F`. Nada más.
3. El servicio lo **comprueba en cada arranque** y, si encuentra otra cosa, lo corrige y lo apunta
   en la auditoría. Así una ACL modificada a mano no se queda así en silencio.

`System.IO.FileSystem.AccessControl` está en el runtime compartido (comprobado). Sin NuGet.

### 5.4 Estado ilegible: cerrado, no abierto

Hoy, si `state.dat` no se descifra, `StateStore` lo pone en cuarentena y **arranca limpio.** Para
un usuario es lo correcto: prefiere perder la lista a quedarse fuera de sus aplicaciones. Para una
máquina es un agujero: «estado limpio» significa «sin PIN», y sin PIN el primero que llegue
configura uno.

Con el servicio:

- Estado ilegible (primario y `.bak`) → cuarentena igual que hoy, pero el servicio entra en modo
  **`Unconfigured`**, sin política y sin protección, y **sólo acepta `SetInitialPin` de un cliente
  `Admin`** (token elevado). Un usuario estándar ve «AppLock no está configurado; avise al
  administrador».
- Lo mismo en una instalación nueva, hasta que el operador cree el PIN.
- Cómo se llega a ese estado: quitar la ACL o descifrar como SYSTEM exige ser administrador.
  Cualquier otro camino es corrupción del disco. En ambos casos quien arregla es el operador.

---

## 6. Despliegue a todas las sesiones, presentes y futuras

### 6.1 Tres formas, comparadas (D7)

| | `HKLM\…\Run` | Tarea programada «al iniciar sesión, grupo Usuarios» | **El servicio lanza en cada sesión** |
|---|---|---|---|
| Cuentas futuras | Sí | Sí | Sí |
| Un usuario estándar puede quitarlo | No (HKLM). Desactivar desde la pestaña Inicio del Administrador de tareas escribe en `HKLM\…\StartupApproved`: **a validar** que pide administrador | No (tarea de administrador en la raíz) | No |
| Relanzar si lo matan | **No** | Sólo con `RestartOnFailure`, mínimo 1 minuto, y sólo si el código de salida cuenta como fallo | **Sí, en milisegundos**: el servicio tiene el handle y espera a que termine |
| Sirve para el **ejecutor SYSTEM** | **No**: se ejecuta como el usuario | Sólo creando una tarea SYSTEM, que no tiene acceso a la sesión interactiva | **Sí**, es la única de las tres que puede |
| El servicio sabe qué PID es su agente | No | No | **Sí**: lo que hace fuerte la autenticación de 4.2 |
| Sesiones ya abiertas al instalar | No hasta el siguiente inicio de sesión | No, o hay que arrancar la tarea a mano en cada una | **Sí**, `WTSEnumerateSessions` al arrancar el servicio |
| Momento | Tras cargar el shell, con el retraso de arranque de Explorer | Al iniciar sesión | En `WTS_SESSION_LOGON`, antes del shell |
| Coste de implementación | Mínimo | Bajo (XML desde Inno) | Alto: `WTSQueryUserToken`, `CreateEnvironmentBlock`, `CreateProcessAsUser`, casos de sesión |

**Recomendación: que el servicio lance las dos cosas, ejecutor y agente.** El ejecutor no tiene
alternativa: `Run` y la tarea programada lanzan como el usuario, y el ejecutor tiene que ser SYSTEM.
Ya que el servicio tiene que saber lanzar en cada sesión, lanzar también el agente no cuesta casi
nada. A cambio da relanzamiento inmediato, cobertura de las sesiones abiertas al instalar y el PID
conocido que usa la autenticación. `HKLM\Run` y la tarea quedan descartados; no hay un segundo
mecanismo de respaldo, porque dos lanzadores compitiendo por la misma sesión es un fallo esperando
a ocurrir (el instalador actual ya evita la doble clave `Run` por eso mismo).

### 6.2 Cómo lanza

```
Ejecutor:  OpenProcessToken(self) → DuplicateTokenEx(Primary) → SetTokenInformation(TokenSessionId=N)
           → CreateProcessAsUser(…, lpDesktop="WinSta0\Default", CREATE_NO_WINDOW)
Agente:    WTSQueryUserToken(N)         ← para un administrador devuelve el token filtrado: el agente
           → CreateEnvironmentBlock        corre sin elevar también en su sesión, como debe
           → CreateProcessAsUser(…, lpDesktop="WinSta0\Default")
```

`WTSQueryUserToken` y cambiar `TokenSessionId` exigen `SeTcbPrivilege`, que LocalSystem tiene. El
host del servicio va por P/Invoke (`StartServiceCtrlDispatcher`, `RegisterServiceCtrlHandlerEx`,
`SetServiceStatus`). **`System.ServiceProcess.ServiceController` no está en el runtime compartido**
(comprobado: sólo existe como paquete NuGet), y la regla de cero NuGet se mantiene. Son unas 200
líneas, como ya se hizo con DPAPI.

### 6.3 Supervisión

| Suceso | Acción |
|---|---|
| `WTS_SESSION_LOGON`, `WTS_CONSOLE_CONNECT`, `WTS_REMOTE_CONNECT`, arranque del servicio con sesiones activas | Lanzar ejecutor y agente si no existen en esa sesión |
| Muere el ejecutor | Relanzar al instante; espera creciente 0 s → 1 s → 5 s → 30 s si vuelve a morir; auditoría. Mientras tanto lo oculto **sigue oculto** (5.2 de `CONTEXTO.md`) y el nuevo readopta los mementos |
| Muere el agente | Relanzar con la misma espera. No es un fallo de seguridad; sin agente no hay PIN pad |
| `WTS_SESSION_LOGOFF` | Dejar que mueran; marcar el bloqueo del usuario **en disco sin depender del ejecutor** (7); descartar los mementos de esa sesión |
| El servicio se cae | El SCM lo reinicia (8.1). Los ejecutores **siguen aplicando** la última política que recibieron e intentan reconectar. Un desbloqueo no es posible hasta que vuelva |
| El servicio se detiene con orden (sólo administrador) | Envía `Exit` a los ejecutores. **No revela nada**; al volver, readopta |

Ejecutor huérfano que sigue con la última política: así una caída del servicio no deja un hueco de
protección. La contrapartida es que un ejecutor sólo sale por orden, por cierre de sesión o porque
lo termine un administrador.

---

## 7. Sucesos de sesión y energía

Hoy los escucha el propio proceso de UI con `SystemEvents`, con unos 5 segundos prestados al
cerrar sesión (`SessionEndLockTimeout` = 4 s). Con el servicio mejoran:

| Suceso | Fuente | Acción |
|---|---|---|
| Win+L | `WTS_SESSION_LOCK` | Si `LockOnSessionLock`: `LockAll` a ese ejecutor |
| Cerrar sesión | `WTS_SESSION_LOGOFF` | Marcar todo bloqueado para ese SID **en el estado del servicio.** No hace falta que el ejecutor llegue a tiempo: sus ventanas van a morir de todos modos, y lo que importa es encontrarlo bloqueado al volver |
| Suspender / hibernar | `SERVICE_CONTROL_POWEREVENT` `PBT_APMSUSPEND` | `LockAll` a todos los ejecutores + persistir |
| Reanudar | `PBT_APMRESUMEAUTOMATIC` | `EnforceNow` a todos (H2) |
| Apagar / reiniciar | `SERVICE_CONTROL_PRESHUTDOWN` | Persistir; el servicio tiene un plazo configurable y más holgado que un proceso de usuario |
| Inactividad | Ejecutor (`IdleMonitor`) | `Idle` al servicio → `LockAll` si la política lo pide |

---

## 8. Instalador

### 8.1 Instalar

- `PrivilegesRequired=admin`. Desaparecen `PrivilegesRequiredOverridesAllowed`, `/CURRENTUSER` y
  el aviso de ámbito mezclado.
- `DefaultDirName={commonpf}\AppLock`.
- Registrar el servicio: `sc create AppLock binPath= "…\AppLock.Service.exe" start= auto obj=
  LocalSystem`. Arranque **automático, no diferido**: tiene que estar listo antes del primer inicio
  de sesión.
- Recuperación: `sc failure AppLock reset= 86400 actions= restart/0/restart/5000/restart/30000` y
  `sc failureflag AppLock 1`.
- DACL del servicio **explícita** con `sc sdset`: `INTERACTIVE` sólo consulta. No se confía en el
  valor por defecto aunque hoy ya lo haga.
- Crear `%ProgramData%\AppLock` con la DACL de 5.3, incluido el caso de carpeta ya existente.
- (D9) Claves `SafeBoot\Minimal\AppLock` y `SafeBoot\Network\AppLock` con valor `Service`.
- Arrancar el servicio. Éste enumera las sesiones abiertas y lanza ejecutor y agente en cada una,
  incluida la del administrador que instala.
- **Crear el PIN de administración:** al final, `AppLock.exe --setup-admin` se lanza con la
  elevación del instalador. Es el asistente de PIN de hoy, conectado como `Admin`. **El PIN nunca
  va en la línea de órdenes**: cualquier usuario puede leer las líneas de órdenes de todos los
  procesos (WMI, Administrador de tareas).
- Silenciosa: queda en `Unconfigured` y el operador ejecuta después, elevado,
  `AppLock.Service.exe set-pin`, que lo pide por consola.

### 8.2 Actualizar

Parar el servicio (con `Exit` a los ejecutores, **sin revelar**), sustituir binarios, arrancar. El
servicio nuevo migra el esquema si hace falta y los ejecutores nuevos readoptan los mementos (H1).
Ninguna ventana se ve durante la actualización.

### 8.3 Desinstalar

- Exige administrador: el desinstalador hereda `PrivilegesRequired=admin`, y un usuario estándar
  que lo lance desde Configuración recibe el UAC pidiendo credenciales que no tiene. Con eso se
  cumple «PIN **o** privilegios de administrador».
- (D8) No se pide además el PIN. Un administrador puede hacer `sc stop` + `sc delete` + borrar la
  carpeta sin pasar por el desinstalador, así que el PIN no protegería nada. Si lo quieres como
  confirmación ante un despiste del operador, es fácil de añadir; pero no debe venderse como
  seguridad.
- **Antes de parar, `release-all`:** el servicio ordena a todos los ejecutores restaurar todo lo
  que ocultan. Si no, desinstalar dejaría ventanas de otros usuarios ocultas para siempre. Es H1
  otra vez, a escala de máquina.
- Después: parar, `sc delete`, borrar las claves `SafeBoot`. Los datos de `%ProgramData%\AppLock`
  se conservan salvo que el operador marque borrarlos; en modo silencioso, se conservan, como hoy.

---

## 9. Recuperación para el administrador

El operador olvida el PIN. Nadie debe quedar bloqueado para siempre, y la salida no puede estar al
alcance de un usuario estándar.

**Vía principal, sin perder la configuración:**

```
(consola elevada)
AppLock.Service.exe reset-pin
```

- Se conecta a `Client.v1`. El servicio comprueba por suplantación que el token está **elevado**
  con `Administrators` habilitado. Un token filtrado de UAC lleva ese grupo como *deny-only* y no
  cuenta.
- Borra el `PinVault`, pone a cero el lockout y registra `PinReset` en la auditoría con la cuenta
  que lo hizo.
- Pide el PIN nuevo por consola, sin eco. **Conserva** la lista de aplicaciones, la política y el
  estado de bloqueo.
- Entre el borrado y el PIN nuevo el servicio sigue aplicando la política; sólo no se puede
  desbloquear.

**Último recurso, si el servicio no responde o el estado está dañado:**

```
sc stop AppLock
ren "%ProgramData%\AppLock\state.dat" state.dat.old
sc start AppLock          → Unconfigured → AppLock.Service.exe set-pin
```

Aquí sí se pierde la configuración. Las ventanas que estuvieran ocultas en ese momento se quedan
así hasta que su aplicación se cierre. Antes de parar conviene `AppLock.Service.exe release-all`.

**Otras órdenes de administración** (todas exigen token elevado): `status` (sesiones, ejecutores,
qué está bloqueado dónde), `release-all`, `set-pin`.

Esto va en `docs/08-despliegue.md` y en un `LEEME-ADMINISTRADOR.txt` junto a los binarios, porque
quien lo necesite no va a ir a buscar el repositorio.

---

## 10. Riesgos técnicos a validar antes de implementar

Los que pueden tumbar partes del diseño van primero. Cada uno se valida con un **spike**: un
programa de prueba desechable, fuera de `src/`, cuyo resultado queda anotado aquí antes de empezar
la fase que depende de él.

| # | Riesgo | Si falla |
|---|---|---|
| R1 | Un proceso SYSTEM en la sesión del usuario recibe los `SetWinEventHook` fuera de contexto y oculta ventanas de esa sesión con `ShowWindowAsync`, `DWMWA_CLOAK` e `ITaskbarList::DeleteTab` | Lo más crítico. Si `DeleteTab` o el cloak fallan desde SYSTEM, `SW_HIDE` sigue bastando (el pipeline ya degrada). Si fallan los ganchos, el ejecutor queda sólo con el barrido: más exposición |
| R2 | `GetLastInputInfo` desde SYSTEM en la sesión devuelve la inactividad de esa sesión | El agente informa de la inactividad; se pierde el bloqueo por inactividad si matan el agente |
| R3 | **Escritorios alternativos:** un usuario estándar puede crear otro escritorio en `WinSta0` (`CreateDesktop` + `SwitchDesktop`, como la utilidad Desktops de Sysinternals) y lanzar ahí la app. Los ganchos del ejecutor sólo ven `Default` | Mitigación: el barrido del ejecutor recorre todos los escritorios de `WinSta0` con `EnumDesktops` + `EnumDesktopWindows`. Riesgo residual: exposición de hasta un intervalo de barrido. Hay que medirlo |
| R4 | El icono de bandeja del agente, lanzado en `WTS_SESSION_LOGON` antes de que exista Explorer | Atender `TaskbarCreated`, que hace falta igualmente para cuando Explorer se reinicia |
| R5 | `PIPE_REJECT_REMOTE_CLIENTS` con `NamedPipeServerStreamAcl` | `CreateNamedPipe` por P/Invoke. El `Deny NETWORK` lo cubre mientras tanto |
| R6 | El servicio arranca en modo seguro con las claves `SafeBoot`, y los ejecutores funcionan ahí | Documentar el modo seguro como vector abierto |
| R7 | Tamaño: dos ejecutables autocontenidos duplican el runtime (~60 MB cada uno) | Publicar los dos en la misma carpeta, autocontenidos pero no *single-file*, compartiendo el runtime |
| R8 | La pestaña Inicio del Administrador de tareas no deja a un usuario estándar tocar nada de HKLM | Sólo afecta a la tabla 6.1; con la recomendación, el servicio no usa `Run` |

### Vector nuevo que el modelo actual no necesitaba mirar

**Copiar el ejecutable.** Hoy la identidad empareja por ruta canónica y, si la ruta ya no existe,
por `fileName + companyName + productName`. Un usuario estándar que copie `chrome.exe` (o una
versión portátil) a su perfil tiene otra ruta, y la original sigue existiendo, así que el respaldo
no se activa. Contra A1 daba igual; contra A2 con tiempo ilimitado, no. Propuesta para una fase
posterior: en modo máquina, emparejar también por `companyName + productName` **aunque la ruta
original exista**, y considerar la firma Authenticode. Aun así, la respuesta de fondo sigue siendo
la de 1.3: para que algo **no se ejecute**, AppLocker.

---

## 11. Fases siguientes (esbozo; se detallan al llegar)

| Fase | Contenido | Pruebas en el runner propio |
|---|---|---|
| 1 | Plan de migración de la configuración por usuario a máquina | — (documento) |
| 2 | Spikes R1–R6 | Resultado anotado en §10 |
| 3 | `Core/Ipc`: marco, mensajes, clasificador de clientes (función pura), `ILockStateSink`, partición de `IConfigurationService` | Unitarias: ida y vuelta de cada mensaje, marco truncado o gigante, tabla de 4.2 completa, **ACL: la de `Client.v1` no concede `CreateNewInstance`** |
| 4 | `MachineStateStore` + ACL + DPAPI SYSTEM + modo `Unconfigured` | Unitarias con directorio temporal; carpeta con propietario ajeno; estado ilegible → `Unconfigured` |
| 5 | Host de servicio por P/Invoke + `SessionSupervisor` | Supervisor con lanzador falso: logon, muerte, esperas, logoff. Banco `--service` (exige elevación) |
| 6 | Ejecutor: `LockManager` detrás del canal | Las unitarias de hoy + integración con ventanas reales lanzadas como SYSTEM en la sesión |
| 7 | Agente: proxies remotos, fuera `Guardian`/`StartupManager`/`SystemEvents` | Los diez bancos adaptados |
| 8 | Instalador, `reset-pin`, documentación y modelo de amenazas | Instalación, actualización y desinstalación en una VM con dos cuentas estándar, una creada después de instalar |

Regla heredada de `CONTEXTO.md` §6, ampliada: **el nombre del servicio, las tuberías y la carpeta
de datos serán parámetros**, y los bancos instalarán una instancia `AppLockTest` con su propio
`ProgramData\AppLockTest`. Ningún banco tocará jamás la instancia real ni su PIN.

Para la Fase 1, una restricción que ya se ve desde aquí: el servicio **no puede descifrar** el
`state.dat` actual, porque está cifrado con el DPAPI del usuario. La migración tiene que ejecutarse
dentro de la sesión de ese usuario, con el agente, y entregarse al servicio con elevación de
administrador.
