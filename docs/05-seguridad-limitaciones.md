# Seguridad: modelo de amenazas y limitaciones

> Este documento existe porque el encargo lo pidió explícitamente:
> **"No afirmes que el sistema es imposible de evadir si técnicamente no lo es."**
> Léalo entero antes de confiar en AppLock para algo que importe.

## 6.1 Qué es y qué no es este producto

**Es**: una barrera de conveniencia que impide que **alguien que se sienta un momento en su silla**
vea o use determinadas aplicaciones mientras usted no está, sin cortar lo que esas aplicaciones
estén haciendo.

**No es**: un control de acceso criptográfico, un DRM, ni una protección contra alguien con tiempo,
conocimientos y permisos de administrador.

Si su objetivo es *"que nadie use mi PC"*, la respuesta correcta no es AppLock: es **Win+L**. El
bloqueo de sesión de Windows está respaldado por el kernel y por sus credenciales. AppLock resuelve
un problema distinto y más estrecho: bloquear *unas* aplicaciones dejando el resto del equipo usable.

---

## 6.2 Actores considerados

| Actor | Capacidad | ¿Protegido? |
|---|---|---|
| **A1. Curioso ocasional** | Se sienta ante el equipo desbloqueado, usa ratón y teclado | **Sí.** Es el actor objetivo |
| **A2. Usuario normal insistente** | Prueba Alt+Tab, barra de tareas, Administrador de tareas, reabrir la app | **Sí**, en gran medida. Ver tabla 6.3 |
| **A3. Usuario con permisos de administrador** | Puede matar procesos, editar el registro, instalar software | **No.** Puede desactivar AppLock. Ver 6.5 |
| **A4. Atacante con acceso físico y tiempo** | Arranca desde USB, monta el disco, usa modo seguro | **No.** Fuera de alcance por diseño |
| **A5. Otra cuenta de Windows** | Inicia sesión con su propio usuario | **No aplica.** AppLock es por sesión; sus apps ni siquiera están ahí |
| **A6. Malware ya ejecutándose en su sesión** | Cualquier cosa que usted pueda hacer | **No.** Nada en el espacio de usuario protege contra esto |

---

## 6.3 Vectores concretos: qué pasa realmente

| Vector | Resultado | Por qué |
|---|---|---|
| Alt+Tab | ✅ Bloqueado | Sin `WS_VISIBLE` la ventana no está en la lista |
| Win+Tab / Vista de tareas | ✅ Bloqueado | Idem |
| Botón de la barra de tareas | ✅ Bloqueado | Se retira con `SW_HIDE` y con `ITaskbarList::DeleteTab` |
| Miniatura al pasar el ratón | ✅ Bloqueado | No hay ventana que componer |
| Alt+F4 | ✅ Irrelevante | No se puede enfocar lo que no está visible |
| Clic donde estaba la ventana | ✅ Bloqueado | Sin `WS_VISIBLE` no hay hit-testing; el clic va a lo que haya debajo |
| Administrador de tareas → "Cambiar a" | ✅ Bloqueado (~1 frame) | `SwitchToThisWindow` la muestra; el hook `EVENT_SYSTEM_FOREGROUND` la re-oculta en 20-60 ms |
| Cambiar de escritorio virtual | ✅ Bloqueado | La ocultación no depende del escritorio |
| Cerrar y reabrir la app protegida | ✅ Bloqueado | `ReLockOnRelaunch` + detección de arranque + hook de creación de ventana |
| Reiniciar Windows | ✅ Bloqueado | El estado bloqueado se persiste y se re-aplica al iniciar sesión |
| Suspender / reanudar | ✅ Bloqueado | `PowerModeChanged → EnforceNow()` |
| Bloquear y desbloquear la sesión | ✅ Bloqueado | Y opcionalmente bloquea todo al bloquear la sesión |
| **Ctrl+Shift+Esc / abrir el Administrador de tareas** | ⚠️ **No se impide** | Impedirlo requiere directiva de grupo o kernel. Ver 6.4 |
| **Finalizar el proceso de AppLock** | ⚠️ **Parcial** | Las apps siguen ocultas (fail-secure) y el guardián relanza AppLock. Pero es un obstáculo, no una barrera |
| **Finalizar AppLock y el guardián** | ⚠️ **Parcial** | Las ventanas siguen ocultas. Nadie puede restaurarlas sin el PIN... salvo con otra herramienta (ver abajo) |
| **Restaurar la ventana con otra utilidad** | ❌ **No protegido** | Cualquier "window manager" de terceros puede llamar `ShowWindow(SW_SHOW)` sobre el HWND |
| **Borrar la clave `Run` del registro** | ❌ **No protegido** | HKCU es escribible por el propio usuario |
| **Borrar `%LOCALAPPDATA%\AppLock`** | ❌ **No protegido** | Se pierde la configuración y el PIN. Las apps ya ocultas siguen ocultas, pero la protección desaparece |
| **Modo seguro** | ❌ **No protegido** | AppLock no arranca; nada está oculto |
| **Arrancar desde otro sistema / montar el disco** | ❌ **No protegido** | No hay cifrado de datos en reposo. Use BitLocker |
| **Captura de pantalla remota ya conectada (RDP, TeamViewer)** | ❌ **No protegido** | Fuera de alcance |

Leyenda: ✅ el producto lo cubre · ⚠️ lo dificulta sin garantizarlo · ❌ no lo cubre.

### La propiedad *fail-secure*, explicada

`LockManager.Dispose()` **no restaura las ventanas a propósito**. Consecuencia:

- Matar AppLock desde el Administrador de tareas **no revela nada**. Las ventanas quedan ocultas.
- El proceso protegido sigue vivo y sigue reproduciendo, descargando o calculando.
- Al volver a abrir AppLock, éste lee el estado persistido, re-adopta esas aplicaciones y pide el PIN.

Es deliberadamente lo contrario de lo intuitivo: cerrar la herramienta de seguridad no la desactiva,
la deja en su estado más restrictivo.

---

## 6.4 Limitaciones técnicas que no se pueden resolver con APIs normales

Estas no son omisiones: son límites del espacio de usuario en Windows.

1. **No se puede impedir el Administrador de tareas.** La única vía soportada es
   `DisableTaskMgr` por directiva de grupo (afecta a todo el sistema y requiere administrador) o un
   driver. Ambas cosas exceden el alcance declarado y perjudican más de lo que aportan.

2. **No se puede impedir que un administrador termine el proceso.** Existe
   `RtlSetProcessIsCritical`, que hace que matar el proceso provoque un pantallazo azul.
   **Deliberadamente no se usa**: convertir un bloqueador de aplicaciones en una causa de BSOD es
   inaceptable en un producto para usuarios finales.

3. **UIPI: no se pueden manipular ventanas de procesos con mayor nivel de integridad.**
   Si Chrome corre elevado y AppLock no, `ShowWindow`, `SetWindowPos` y `SetWinEventHook` fallan
   silenciosamente sobre sus ventanas. AppLock **lo detecta** (`PROCESS_QUERY_LIMITED_INFORMATION`
   devuelve acceso denegado) y lo muestra en la interfaz, en vez de fingir que funciona.
   Solución: ejecutar AppLock como administrador.

4. **Un PIN de 4 dígitos son 10 000 combinaciones.** Frente a un ataque *offline* sobre el fichero
   robado, PBKDF2 con 210 000 iteraciones da ~2 s por candidato en CPU, pero un atacante con GPU
   recorre el espacio completo en minutos. La defensa real aquí **no es el PIN, es DPAPI**
   (siguiente sección).

5. **Una ventana oculta se puede volver a mostrar con una línea de código.** Cualquiera que sepa
   escribir `ShowWindow(hwnd, SW_SHOW)` puede deshacer el bloqueo si AppLock no está corriendo. El
   vigilante lo revierte mientras AppLock viva; si no vive, no hay nada que lo revierta.

---

## 6.5 Cómo se protege el PIN

```
PIN (4 dígitos, nunca se almacena)
  │
  ├─ PBKDF2-HMAC-SHA256, 210 000 iteraciones (OWASP 2023), salt aleatorio de 16 bytes
  │     → clave derivada de 32 bytes
  │
  └─ El documento completo (clave derivada + salt + configuración)
        → DPAPI CryptProtectData, ámbito CurrentUser, entropía secundaria fija de la aplicación
        → %LOCALAPPDATA%\AppLock\state.dat
```

Decisiones y su motivo:

- **El PIN nunca se persiste**, ni cifrado. Sólo su derivación.
- **Comparación en tiempo constante** (`CryptographicOperations.FixedTimeEquals`): sin canal lateral
  por temporización.
- **Salt por instalación**: dos equipos con el mismo PIN producen material distinto; las tablas
  precalculadas no sirven.
- **DPAPI encima de todo**: aquí está la protección real de un PIN corto. El blob está ligado a la
  clave maestra de la cuenta de Windows. Alguien que copie `state.dat` a otro equipo **no puede
  siquiera empezar a probar candidatos**, porque no puede descifrar el contenedor.
  El coste: si el perfil de Windows se corrompe o se recrea, el fichero deja de poder descifrarse
  — por eso el store lo pone en cuarentena y arranca limpio en vez de romperse.
- **Lockout exponencial persistido**: 30 s, 60 s, 120 s… hasta 15 minutos. Se guarda en disco, así
  que matar y relanzar AppLock **no** reinicia el contador.
- **El PIN nunca llega a un control de UI.** No se usa `PasswordBox` en la pantalla de bloqueo: los
  dígitos existen sólo en una cadena del view model y se descartan justo después de verificar.
- **Los logs nunca contienen el PIN.** El registro de auditoría anota `PinAccepted` / `PinRejected`
  y el número de intentos restantes, nada más.

### Lo que esto NO consigue

- No protege frente a un **keylogger** ya instalado en su sesión.
- No protege frente a alguien que **le vea teclear** el PIN.
- No protege el contenido de las aplicaciones: AppLock oculta ventanas, no cifra datos.

---

## 6.6 Configuración recomendada (requisito 18)

Para el caso de uso descrito — *"dejo el PC un rato y no quiero que nadie vea mis cosas"*:

| Ajuste | Valor recomendado | Por qué |
|---|---|---|
| Comportamiento al salir | **Requiere PIN** | *Siempre activo* obliga a usar el Administrador de tareas para cerrar AppLock, lo cual es peor: enseña al usuario a matar el proceso |
| Vigilante anti-cierre | **Activado** | Sube el listón frente al actor A2 sin efectos secundarios |
| Re-bloquear al reabrir | **Activado** | Cierra el hueco más obvio |
| Bloquear al bloquear la sesión | **Activado** | Coherencia: si bloquea el equipo, bloquee las apps |
| Bloquear al reanudar | **Activado** | El estado de las ventanas puede haber cambiado tras suspender |
| Bloqueo por inactividad | **Activado, 5-10 min** | Es la red de seguridad para cuando se olvide de pulsar el botón |
| Iniciar con Windows | **Activado** | Sin esto, un reinicio deja el equipo sin protección |
| Intentos antes del bloqueo | **5** | Suficiente margen para un error de tecleo; poco para adivinar |
| Ocultar identidad en la pantalla de bloqueo | Opcional | Actívelo si el propio *nombre* de la aplicación ya es información sensible |

**No recomendado**: *Siempre activo* combinado con vigilante. Si algo va mal, la única salida es el
Administrador de tareas, y eso es exactamente el hábito que no queremos crear.

---

## 6.7 Superficie de ataque del propio AppLock

Decisiones tomadas para mantenerla pequeña:

- **Cero dependencias NuGet.** Ni una línea de código de terceros. No hay riesgo de cadena de
  suministro ni CVE heredados que parchear.
- **Sin inyección de DLL.** Los hooks usan `WINEVENT_OUTOFCONTEXT`: AppLock nunca carga código en
  Chrome ni en ningún otro proceso. Esto evita romper el sandbox de Chromium y evita el patrón de
  comportamiento que los antivirus marcan como malicioso.
- **Sin elevación por defecto.** El manifiesto pide `asInvoker`. Pedir administrador en cada
  arranque entrenaría al usuario a aceptar UAC a ciegas.
- **Sin red.** AppLock no abre sockets, no telemetría, no actualizaciones automáticas.
- **Sin escritura fuera de `%LOCALAPPDATA%\AppLock`** y la clave `Run` de HKCU.
- **Sin escritura en HKLM ni en `Program Files`** en tiempo de ejecución.

Riesgo residual conocido: el *guardian* relanza `AppPaths.ExecutablePath`. Si un atacante puede
sustituir el ejecutable de AppLock en disco, el guardián ejecutará el binario sustituido. Esto
requiere permisos de escritura sobre la carpeta de instalación, lo que en una instalación en
`Program Files` implica ser administrador — es decir, el actor A3, que ya está fuera del modelo.

---

## 6.8 Resumen honesto en una frase

> AppLock detiene con fiabilidad a **quien pasa por delante de su escritorio**, y sólo entorpece a
> **quien sabe lo que hace y tiene permisos de administrador**.
