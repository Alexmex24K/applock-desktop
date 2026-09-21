# Contexto del proyecto

Todo lo que hace falta para entender AppLock y seguir desarrollándolo, en un solo sitio.

Este archivo es el punto de entrada. El `README.md` cuenta qué es el producto para quien va a
usarlo; `docs/` tiene el detalle por áreas; esto explica **cómo está construido, por qué así, y qué
no romper**. Si sólo se va a leer una cosa antes de tocar código, que sea ésta.

---

## 1. Qué es, en dos frases

AppLock oculta las ventanas de las aplicaciones elegidas detrás de un PIN de cuatro dígitos **sin
tocar sus procesos**, de modo que lo que estuvieran reproduciendo sigue sonando mientras están fuera
de la vista. Y una aplicación bloqueada **no se puede abrir**: la ventana que intente aparecer se
cierra en el acto, aunque el programa siga vivo.

Esa segunda frase es más reciente que la primera y explica la mitad de las decisiones raras que hay
en el código.

## 2. Qué NO es

Conviene decirlo antes que nada, porque marca el listón de todo lo demás.

AppLock detiene a alguien que se sienta ante un ordenador desatendido. **No** detiene a alguien con
conocimientos y tiempo: quien pueda ejecutar código como el mismo usuario puede rehacer lo que
AppLock hace. El detalle honesto —qué se puede evadir, cómo, y por qué no se ha cerrado— está en
[`docs/05-seguridad-limitaciones.md`](docs/05-seguridad-limitaciones.md).

No prometer más que eso es parte del producto. Si alguna vez hay que elegir entre una frase que
suene mejor y una que sea cierta, gana la cierta.

---

## 3. Arranque rápido

```powershell
# compilar, pruebas y publicable autocontenido
.\build\build.ps1

# el instalador (requiere Inno Setup 6)
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\AppLock.iss

# pruebas unitarias y de integración
.\tests\AppLock.Tests\bin\Debug\net9.0-windows\win-x64\AppLock.Tests.exe --integration

# los diez bancos contra la aplicación real (≈2 min, mueve ventanas: no toque el ratón)
.\tests\AppLock.Tests\bin\Debug\net9.0-windows\win-x64\AppLock.Tests.exe --ui-all `
    .\src\AppLock.App\bin\Debug\net9.0-windows\win-x64\AppLock.exe
```

Detalle en [`docs/06-compilar-y-ejecutar.md`](docs/06-compilar-y-ejecutar.md).

---

## 4. Mapa del código

Dos proyectos y un tercero de pruebas. La regla de dependencias es **una sola y no se negocia**:

```
AppLock.Core   ← no conoce WPF, no conoce la interfaz, no toca el hilo de UI
     ↑
AppLock.App    ← WPF: ventanas, modelos de vista, bandeja, temas, atajos
     ↑
AppLock.Tests  ← consola: unitarias, integración y bancos contra la app real
```

| Carpeta | Qué vive ahí |
|---|---|
| `Core/Locking` | `LockManager`: el orquestador. Casi todo lo difícil está aquí |
| `Core/Windowing` | `WindowConcealer` (ocultar/restaurar una ventana), enumerador, gancho de eventos |
| `Core/Processes` | Monitor de procesos, identidad de aplicación, inventario del menú Inicio |
| `Core/Security` | `PinService` (PBKDF2 sobre DPAPI), bloqueo por intentos |
| `Core/Configuration` | `StateStore`: `state.dat` cifrado, con `.bak` y escritura atómica |
| `Core/SystemIntegration` | Vigilante, arranque con Windows, monitor de sesión e inactividad |
| `App/Views` + `App/ViewModels` | MVVM. La vista no decide política; el modelo de vista no sabe de temas |
| `App/Services` | Bandeja, diálogos, atajos globales, overlay, tema |

**Sin una sola dependencia de NuGet.** Es deliberado: reproducible sin red y con la menor superficie
de suministro posible para un programa de seguridad. Antes de añadir un paquete, preguntar si
compensa perder eso.

Arquitectura con más detalle en [`docs/02-arquitectura.md`](docs/02-arquitectura.md).

---

## 5. Los invariantes

Cosas que el código da por ciertas. Romper una no da error de compilación; da un fallo raro semanas
después.

### 5.1 Ocultar, nunca matar

El proceso de la aplicación protegida **no se toca jamás**. Ni `Kill`, ni suspender hilos, ni
inyectar nada. Si algo deja de sonar al bloquearlo, es un fallo grave, no un efecto secundario
aceptable.

La única excepción es cerrar **una ventana concreta** nacida bajo bloqueo — y sólo esa ventana.

### 5.2 A prueba de fallos

Si AppLock muere, lo oculto **sigue oculto**. `LockManager.Dispose()` no restaura a propósito, y el
estado bloqueado se persiste antes de que el proceso pueda desaparecer. Al arrancar se readopta.

El caso contrario —morir y dejarlo todo a la vista— sería la peor forma de fallar, así que no se
elige nunca.

### 5.3 Bloquear no pide PIN; desbloquear siempre

Ocultar no enseña nada, así que es instantáneo y sin fricción. Revelar siempre pregunta. Esta
asimetría es intencional y aparece en los atajos, en la bandeja y en la lista.

### 5.4 El hilo de los atajos

`RegisterHotKey` sólo acepta una ventana **del hilo que la creó**. `HotKeyService` captura el
`Dispatcher` de la interfaz y marshala hacia él todo lo que toque esa API. Llamarlo desde otro hilo
falla con `ERROR_WINDOW_OF_OTHER_THREAD` (1408) **en silencio**: los atajos simplemente no existen y
sólo queda una línea en el registro. Ya pasó una vez y costó semanas (H25).

### 5.5 Nada bloquea el hilo de interfaz

El `LockManager` no conoce `IUiDispatcher` y no debe conocerlo. Por eso se puede esperar a un
bloqueo desde el hilo de eventos del sistema al cerrar sesión sin riesgo de interbloqueo.

### 5.6 Los tiempos, y por qué son esos

| Constante | Valor | Por qué |
|---|---|---|
| `ReconcealCooldownMs` | 80 ms | Limita re-ocultados en ráfaga de una misma ventana |
| `AccessAttemptCooldownMs` | 5 s | Un navegador abre un proceso por pestaña; sin esto, un PIN por proceso |
| `UnlockGraceMs` | 3 s | Tras desbloquear, los `SHOW` que provoca no deben re-bloquear (H5) |
| `CloseGraceMs` | 700 ms | Margen para que una app obedezca a `WM_CLOSE` antes de juzgarla |
| `LockSettleMs` | 2,5 s | El barrido no puede distinguir una ventana nueva de una que ya estaba; antes de esto, no la trata como intrusa |
| `LaunchIntentMs` | 10 min | Caducidad de «el usuario intentaba abrirla» |
| `LaunchGraceMs` | 25 s | Un navegador tarda más de 3 s en pintar su primera ventana tras reabrirla con el PIN |
| `SessionEndLockTimeout` | 4 s | Windows concede ~5 s al cerrar sesión; mejor un aviso en el registro que colgar el apagado |

Cambiar cualquiera de estos sin entender su caso es una forma rápida de reabrir un fallo cerrado.

### 5.7 Nombres del sistema

```
Local\AppLock.SingleInstance.v1   mutex de instancia única
Local\AppLock.Activate.v1         "muestra la ventana" a la instancia existente
Local\AppLock.Quit.v1             "sal con orden" desde fuera (pruebas, instalador)
Local\AppLock.CleanExit.v1        el vigilante distingue salida limpia de muerte
```

`Quit.v1` importa más de lo que parece: matar AppLock deja su icono muerto en la bandeja hasta que
alguien pase el ratón por encima, porque un icono lo retira el proceso que lo puso. Nada debería
matarlo si puede pedírselo.

### 5.8 Dos caminos ocultan ventanas, no uno

El gancho de eventos (`SetWinEventHook`) y el barrido periódico compiten, y **suele ganar el
barrido**. Cualquier lógica nueva sobre «ventana que aparece» tiene que existir en los dos sitios o
funcionará la mitad de las veces. Esto costó tres intentos (H26).

---

## 6. Los datos del usuario

```
%LOCALAPPDATA%\AppLock\state.dat   PIN, lista de aplicaciones y ajustes (DPAPI)
%LOCALAPPDATA%\AppLock\state.bak   copia anterior
%LOCALAPPDATA%\AppLock\icons       iconos en caché
%LOCALAPPDATA%\AppLock\logs        registro y auditoría
```

`state.dat` está cifrado con **DPAPI ligado al usuario y al equipo**: copiarlo a otra máquina no
sirve de nada. Es una limitación deliberada (llevarse el archivo no se lleva el PIN) y por eso la
configuración no viaja entre equipos.

> **Regla, escrita con sangre.** Nada de desarrollo toca ese directorio a mano. Los bancos crean
> PIN, añaden aplicaciones y borran el directorio al terminar, así que ejecutar uno sobre la
> configuración real la destruye. Para eso está `--ui-all`, que la aparta y la devuelve pase lo que
> pase, y `--only <nombre>` para lanzar uno solo por ese mismo camino.
>
> Se perdió el PIN y la lista de un usuario real haciéndolo a mano. El detalle y las dos reglas que
> salieron de ahí están en [`docs/04-plan-de-pruebas.md`](docs/04-plan-de-pruebas.md).

---

## 7. Cómo se prueba

Tres capas, y la tercera es la que ha encontrado casi todo.

| Capa | Qué cubre | Cómo se lanza |
|---|---|---|
| Unitarias | Lógica pura con dobles de prueba | `AppLock.Tests.exe` |
| Integración | Ventanas reales del sistema | `--integration` |
| Bancos | La aplicación real, con clics y teclas de verdad | `--ui-all` |

Los diez bancos: `interfaz`, `atajos`, `ajustes`, `atajo-erroneo`, `relanzar`, `acceso-directo`,
`cierre-sesion`, `finalizar-tarea`, `salir-bandeja`, `animaciones`.

**Playwright, Selenium y parecidos no sirven aquí**, y se preguntó: automatizan navegadores por
protocolo de depuración, y esto es WPF — cero archivos web. Lo que hace su papel es **UI Automation**
de Windows para encontrar y leer controles, `SendInput` para pulsar de verdad, comparación de
píxeles para lo dibujado y ráfagas de fotogramas para lo que se mueve.

### Las tres reglas de los bancos

1. **Un banco que no distingue el antes del después no vale.** Varios daban verde *antes* de arreglar
   el fallo que decían comprobar. Antes de creerse uno nuevo: revertir el arreglo y ver que se pone
   rojo. Si no se pone, la prueba está midiendo otra cosa.
2. **Esperar a la condición, nunca a un reloj.** Las esperas de tiempo fijo producen pruebas
   intermitentes, y una prueba que a veces falla enseña a ignorar el rojo — peor que no tenerla.
3. **«Sin datos» no es «bien».** Si un banco no puede medir (Windows le niega el primer plano, el
   caso no llegó a darse), lo dice. Inventarse un aprobado es la única salida inaceptable.

---

## 8. Historia que conviene conocer

`docs/07-hardening.md` documenta **32 fallos** con su causa raíz. No hace falta leerlos todos, pero
estos cinco explican por qué el código es como es:

- **H5** — Desbloquear se deshacía a sí mismo: restaurar dispara `SHOW`, que re-ocultaba. De ahí el
  orden «limpiar el estado antes de restaurar» y la gracia post-desbloqueo.
- **H8** — Con el vigilante activo no se podía cerrar AppLock: el evento de salida limpia moría con
  su último manejador. El vigilante lo abre y lo sostiene.
- **H25** — Los atajos globales **nunca se registraron**, en silencio, por el hilo equivocado.
  Apareció leyendo el registro de un banco que investigaba otra cosa.
- **H26** — Ocultar no es impedir: la app bloqueada seguía abriendo ventanas. Dos caminos, dos
  reglas, y la distinción entre «bloqueo recién puesto» y «bloqueo asentado».
- **H31/H32** — Salir desde la bandeja reventaba con `MessageBox` sin ventana propietaria, **y no
  dejaba rastro** porque el menú de bandeja es WinForms y corre bajo su propio bucle de mensajes.

El patrón que se repite: el fallo casi nunca estaba donde parecía, y la forma de encontrarlo fue
**medir**, no razonar. Ampliar la captura, leer el registro, preguntarle al sistema dónde está el
foco, filmar la ventana. Conviene seguir haciéndolo así.

---

## 9. Publicar una versión

1. Subir el número en `Directory.Build.props` **y** en `installer/AppLock.iss` (dos sitios).
2. Entrada en `CHANGELOG.md`: qué cambió y **por qué**, no sólo qué.
3. `.\build\build.ps1` y compilar el instalador.
4. Commit, etiqueta `vX.Y.Z`, `git push --follow-tags`.
5. `gh release create` con el instalador y su SHA256 como activos.

**Cada corrección lleva su propio número y las publicaciones no se tocan.** El instalador de la
1.0.0 se reemplazó dos veces mientras se corregían fallos, así que llegaron a circular tres archivos
distintos con el mismo número — justo lo que un número de versión debería impedir.

Despliegue en varios equipos, modificadores de instalación desatendida y comprobaciones por equipo:
[`docs/08-despliegue.md`](docs/08-despliegue.md).

---

## 10. Lo que sigue pendiente

Honestamente, no todo está comprobado:

- **Bloque D del plan de pruebas**: Chrome con música sonando mientras está oculto. Es el caso que
  originó el encargo y nunca se ha verificado a mano.
- **Apagado, reinicio, suspensión e hibernación reales**: sólo se prueba enviando el mensaje que
  manda Windows, no apagando de verdad (bloque Q).
- **El clic real en el menú de la bandeja**: no automatizado a propósito — automatizar el
  desplegable del área de notificación es más frágil que lo que probaría.
- **El instalador no está firmado**: cada equipo nuevo verá el aviso de SmartScreen hasta que haya
  un certificado. No se arregla programando.

---

## 11. Índice de documentación

| Archivo | Contenido |
|---|---|
| [`README.md`](README.md) | Qué es, para quien lo va a usar |
| [`CHANGELOG.md`](CHANGELOG.md) | Qué cambió en cada versión y por qué |
| [`docs/01-analisis-tecnico.md`](docs/01-analisis-tecnico.md) | Comparación de técnicas y por qué se eligió ocultar ventanas |
| [`docs/02-arquitectura.md`](docs/02-arquitectura.md) | Capas, dependencias y decisiones de diseño |
| [`docs/03-ui-ux.md`](docs/03-ui-ux.md) | Sistema de diseño, paletas, movimiento, pantallas |
| [`docs/04-plan-de-pruebas.md`](docs/04-plan-de-pruebas.md) | Cómo se prueba, bancos y bloques manuales |
| [`docs/05-seguridad-limitaciones.md`](docs/05-seguridad-limitaciones.md) | Modelo de amenaza y qué se puede evadir |
| [`docs/06-compilar-y-ejecutar.md`](docs/06-compilar-y-ejecutar.md) | Requisitos y compilación |
| [`docs/07-hardening.md`](docs/07-hardening.md) | Los 32 fallos, con causa raíz y verificación |
| [`docs/08-despliegue.md`](docs/08-despliegue.md) | Instalación desatendida y despliegue en varios equipos |
