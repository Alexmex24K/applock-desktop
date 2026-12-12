# AppLock Desktop

[![CI](https://github.com/Alexmex24K/applock-desktop/actions/workflows/ci.yml/badge.svg)](https://github.com/Alexmex24K/applock-desktop/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet)
![Dependencies](https://img.shields.io/badge/NuGet%20Dependencies-Zero-2ea44f)
![Tests](https://img.shields.io/badge/Tests-92%20passed-2ea44f)
![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D6?logo=windows)

```mermaid
flowchart LR
    Tray["WPF UI & System Tray<br/>(AppLock.App)"] --> Core["Locking & PIN Engine<br/>(AppLock.Core · PBKDF2)"]
    Core --> Win["Win32 Window Cloaking<br/>(ShowWindow / Alt+Tab / Tray)"]
    Core --> Guard["Session & Power Guard<br/>(Lock / Sleep / Shutdown)"]
```


**Bloquea la vista y el uso de aplicaciones concretas de Windows, sin cerrarlas ni interrumpir lo
que están haciendo.**

Deje Chrome reproduciendo música, pulse *BLOQUEAR TODO*, váyase. La ventana desaparece de la
pantalla, de Alt+Tab y de la barra de tareas; la música sigue sonando y las descargas siguen
avanzando. Al volver, introduce su PIN de 4 dígitos y todo vuelve exactamente a donde estaba.

```
┌──────────────────────────────────────────────────────────────────┐
│  🔒  AppLock Desktop                                    — □ ✕    │
├──────────────────────────────────────────────────────────────────┤
│   ●  Protección activa · 2 de 4 bloqueada(s)                     │
│                                                                  │
│   🔍 Buscar aplicación...            [ + Agregar aplicación ]    │
│                                                                  │
│   ☑ 🌐 Google Chrome    2 ventanas · 14 procesos   🔒 Bloqueada  │
│   ☑ 🎵 Spotify          1 ventana · 3 procesos     🔒 Bloqueada  │
│   ☐ 💬 Discord          No se está ejecutando      ○ Protegida   │
│                                                                  │
│   ┌──────────────────────────────────────────────────────────┐   │
│   │                  🔒  BLOQUEAR TODO                       │   │
│   └──────────────────────────────────────────────────────────┘   │
│   [ Bloquear seleccionadas (2) ]            [ ⚙ Configuración ]  │
└──────────────────────────────────────────────────────────────────┘
```

---

## Cómo funciona

El bloqueo actúa **sobre las ventanas (`HWND`), nunca sobre el proceso**. Ese es el punto: el
proceso jamás se toca, así que el audio, las descargas y las tareas en segundo plano continúan.

Cada ventana protegida pasa por un pipeline con verificación:

```
1. DWM Cloak               → sin parpadeo durante la transición
2. ITaskbarList::DeleteTab → fuera de la barra de tareas
3. ShowWindowAsync(SW_HIDE)→ sin render, sin hit-testing, sin Alt+Tab, sin miniatura
4. VERIFICAR (~300 ms)     → porque ninguna de esas llamadas informa de si la app se resistió
5. Si falla → repliegue    → WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT + fuera de pantalla
```

Y un vigilante basado en `SetWinEventHook` (**sin inyección de DLL**) reimpone la ocultación en
20–60 ms si la aplicación reaparece: "Cambiar a" del Administrador de tareas, un diálogo nuevo, un
cambio de escritorio virtual o la propia app re-mostrándose.

El razonamiento completo, con las 10 estrategias evaluadas y descartadas, está en
[docs/01-analisis-tecnico.md](docs/01-analisis-tecnico.md).

## Atajos globales

**Ctrl + AltGr + .** abre una hoja con las aplicaciones bloqueadas; se elige una y se introduce el
PIN. Se maneja entera con el teclado — ↑ ↓ para recorrer la lista, Enter para desbloquear la fila
marcada — y se desvanece con Esc, con Cancelar o sola tras 3 s sin actividad.

**Ctrl + AltGr + ,** bloquea la aplicación que se esté usando. Si no está en la lista de protegidas,
pregunta si desea añadirla; al aceptar **la añade pero no la bloquea** — dar de alta una aplicación
y ocultarla son dos decisiones distintas.

**Ctrl + AltGr + L** oculta de una vez todas las aplicaciones protegidas que estén abiertas. No pide
PIN: bloquear nunca enseña nada, y tenerlo a mano es lo que hace que se use al levantarse de la mesa.

**Ctrl + AltGr + U** saca a la vez todo lo que esté oculto. Éste **sí** pide el PIN: el atajo ahorra
el paso por la lista, nunca la contraseña.

Ambos funcionan con AppLock en la bandeja y ambos se cambian en Configuración pulsando la
combinación que se prefiera; mientras se graba una combinación AppLock suelta sus atajos, porque si no la tecla que
se quiere grabar no llegaría nunca al campo. (Windows entrega AltGr como Ctrl+Alt, así que internamente se registran
Ctrl+Alt+. y Ctrl+Alt+,)

## Indicador de lo que está bloqueado

Una ventana oculta es indistinguible de una aplicación cerrada, así que AppLock lo dice en la
esquina superior izquierda, al estilo del overlay de llamada de Discord: una burbuja circular por
aplicación bloqueada, con su icono, al 50 % de opacidad y **click-through** — los clics la
atraviesan. Cinco espacios primarios y una sexta burbuja `+N` para las que no caben. Cuando no hay
nada bloqueado, no hay overlay.

Sin él, los usuarios relanzaban la aplicación creyéndola cerrada y acababan con ventanas vacías y
peticiones de PIN repetidas.

Se ajusta entero en Configuración → **Indicador en pantalla**: encenderlo o apagarlo, la esquina en
la que vive, el tamaño de las burbujas (28–72 px), cuántas caben antes de agruparse (1–12) y la
transparencia (15–100 %). No se arrastra con el ratón, y es a propósito: deja pasar los clics, y una
ventana que ignora el ratón tampoco se puede mover con él.

## Al dejar el equipo se bloquea todo

Cerrar sesión, apagar, reiniciar, suspender o hibernar: las cuatro formas de irse bloquean todo lo
que estuviera abierto, y el estado se escribe **antes** de que Windows se lleve el control. Al
volver, sigue oculto.

AppLock espera a que el bloqueo termine en vez de lanzarlo y confiar, porque un bloqueo a medias
cuando el proceso se congela deja el estado diciendo "desbloqueado". La espera tiene un tope de 4
segundos para no retrasar un apagado; si se agota, queda anotado en el registro.

## Una app bloqueada no se puede abrir

Pulsar el icono de una aplicación bloqueada no consigue nada. La ventana que intente abrir se cierra
en el acto, no se queda oculta esperando al desbloqueo.

Sólo se cierra **esa ventana**. El proceso no se toca, así que lo que estuviera reproduciendo sigue
sonando — que es la premisa del producto entero: ocultar, no matar. Si la aplicación se niega a
cerrarla (un navegador preguntando "¿cerrar 3 pestañas?"), se queda oculta como antes.

Se puede desactivar en Configuración → Bloqueo automático.

## Lo que hace bien y lo que no

| | |
|---|---|
| ✅ Alt+Tab, Win+Tab, barra de tareas, miniaturas, clics | Bloqueados |
| ✅ Administrador de tareas → "Cambiar a" | Se revierte en ~1 frame |
| ✅ Cerrar y reabrir la app protegida | Se vuelve a bloquear sola |
| ✅ Reiniciar Windows, suspender/reanudar | El bloqueo persiste |
| ✅ Matar AppLock | **No revela nada** — las ventanas siguen ocultas (*fail-secure*) |
| ⚠️ Un administrador decidido | Puede desactivarlo. Es un obstáculo, no una barrera |
| ❌ Modo seguro, otra cuenta, arranque desde USB | Fuera de alcance por diseño |

**Léalo entero antes de confiar en él**: [docs/05-seguridad-limitaciones.md](docs/05-seguridad-limitaciones.md).

Resumen honesto: AppLock detiene con fiabilidad a quien pasa por delante de su escritorio, y sólo
entorpece a quien sabe lo que hace y tiene permisos de administrador. Si lo que quiere es que nadie
use su PC, **Win+L es mejor** que este producto.

## Seguridad del PIN

```
PIN (nunca se almacena)
  └─ PBKDF2-HMAC-SHA256 · 210 000 iteraciones · salt de 16 bytes por instalación
       └─ todo el documento cifrado con DPAPI (CurrentUser + entropía de la app)
```

Un PIN de 4 dígitos son 10 000 combinaciones: PBKDF2 por sí solo no basta contra un ataque offline.
La protección real es **DPAPI**, que liga el fichero a la cuenta de Windows — copiar `state.dat` a
otro equipo no permite ni empezar a probar candidatos. Además hay bloqueo temporal exponencial
(30 s → 15 min) **persistido en disco**, así que matar y relanzar AppLock no reinicia el contador.

## Instalación

Descargue `AppLock-1.0.7-setup.exe` (60 MB), ejecútelo — **no pide permisos de administrador**, se
instala en `%LOCALAPPDATA%\Programs\AppLock` — y siga el asistente: crear PIN → confirmarlo →
elegir aplicaciones. Listo.

La desinstalación deja el sistema limpio y **pregunta antes de borrar su PIN y su configuración**.

Para compilar desde el código fuente, ver [docs/06-compilar-y-ejecutar.md](docs/06-compilar-y-ejecutar.md):

```powershell
powershell -ExecutionPolicy Bypass -File build\build.ps1
```

## Diseño

Minimalista con el lenguaje de iOS: superficies rellenas sin borde, radios amplios, filetes de 1 px
y un único botón relleno por pantalla. Tres modos —oscuro, claro y "seguir a Windows"— sobre un solo
tono base, azul pizarra:

```
oscuro   #151A23 fondo  #1F2732 superficies  #A8C6E8 acción  #F0C08A bloqueada  #9ED8B8 protegida
claro    #F3F5F9 fondo  #FFFFFF superficies  #3C5B7D acción  #8A5A2B bloqueada  #3F6B57 protegida
```

El color entra por el **estado** y por la **acción**, no por la decoración: bloqueada es ámbar,
protegida es verde, y todo lo demás sigue siendo gris azulado. En oscuro el pastel es el texto; en
claro, donde un pastel sobre blanco se lava, el pastel pasa al relleno de la etiqueta y el texto usa
el mismo tono llevado a fondo.

El contraste está medido, no supuesto: una prueba recorre las doce combinaciones de texto sobre
fondo de cada tema y falla la compilación si alguna baja de 4,5:1 (AA). Otra comprueba que los dos
estados se distingan por tono y no sólo por brillo. Cambiar de tema repinta en caliente.

Todo se mueve un poco: los botones se hunden al pulsarlos, el interruptor desliza su pomo, las hojas
suben al aparecer y las burbujas del overlay nacen con un rebote. Nada dura más de 220 ms y nada se
repite — el detalle de por qué está en [docs/03-ui-ux.md](docs/03-ui-ux.md).

## Rendimiento

Medido con la ventana principal abierta refrescando cada 2 s y 6 aplicaciones protegidas:

```
CPU            0,02 - 0,10 %  de la máquina (8 núcleos), en reposo con la ventana abierta
Memoria        60 - 69 MB     privados      Handles 559      Hilos 20
```

El coste crece con lo que hay bloqueado, no con el tamaño de la lista, y lo hace despacio.

Las animaciones no aparecen en esa cifra porque sólo existen mientras se toca algo. La excepción fue
un latido continuo en el punto de estado, que costaba **0,9 puntos de CPU permanentes**: se midió,
no compensaba, y se cambió por un golpe único al cambiar de estado.

Partía de 1,23 %. El coste real no era vigilar ventanas sino `ProtectedApp.Identity`, que
recanonicalizaba la ruta en cada acceso y se comparaba contra los ~245 procesos del sistema por cada
aplicación: unas 1.500 resoluciones de ruta cada dos segundos. Ahora la identidad se cachea, cada
proceso guarda su ruta canónica una sola vez, el monitor reutiliza las entradas de PIDs que no han
cambiado, y la lista de estados hace **una** enumeración de ventanas en lugar de una por aplicación.

## Tecnología

**C# / .NET 9 / WPF**, x64, self-contained. **Cero dependencias NuGet** — todo se resuelve con la
BCL. La comparativa razonada frente a WinUI 3, C++/Win32, Electron y Tauri está en
[docs/02-arquitectura.md](docs/02-arquitectura.md).

```
src/AppLock.Core/     Biblioteca sin UI: interop Win32, ocultación, PIN, persistencia, orquestación
src/AppLock.App/      WPF + MVVM: ventanas, bandeja, asistente
tests/AppLock.Tests/  Runner propio sin dependencias (unitarias + ventanas reales + humo)
installer/            Inno Setup
build/                Scripts de compilación y generación del icono
docs/                 Análisis, arquitectura, UI/UX, pruebas, seguridad, build
```

## Pruebas

```powershell
dotnet run --project tests\AppLock.Tests                                   # 71 unitarias
.\tests\...\AppLock.Tests.exe --integration                                # + 6 con ventanas reales
.\tests\...\AppLock.Tests.exe --smoke .\artifacts\publish\AppLock.exe      # extremo a extremo
```

Estado actual: **77 passed, 0 failed**. Las cinco de integración son las que sostienen el producto:
verifican contra una ventana de verdad que `IsWindowVisible == false` mientras `HasExited == false`,
y que forzar `ShowWindow(SW_SHOW)` desde fuera se revierte solo.

El plan manual (navegadores, evasión, privilegios, errores) está en
[docs/04-plan-de-pruebas.md](docs/04-plan-de-pruebas.md).

## Documentación

| Documento | Contenido |
|---|---|
| [01 — Análisis técnico](docs/01-analisis-tecnico.md) | 10 estrategias evaluadas y por qué se eligió esta |
| [02 — Arquitectura](docs/02-arquitectura.md) | Elección de tecnología, módulos, flujos, modelo de datos |
| [03 — UI/UX](docs/03-ui-ux.md) | Pantallas, bandeja, asistente, accesibilidad |
| [04 — Plan de pruebas](docs/04-plan-de-pruebas.md) | Automáticas + 7 bloques de pruebas manuales |
| [05 — Seguridad y limitaciones](docs/05-seguridad-limitaciones.md) | Modelo de amenazas. **Lectura obligatoria** |
| [06 — Compilar y ejecutar](docs/06-compilar-y-ejecutar.md) | Build, publicación, firma, portabilidad |
| [07 — Hardening](docs/07-hardening.md) | Análisis de evasión y mejoras aplicadas |
