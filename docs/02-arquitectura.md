# FASE 2 — Arquitectura

## 2.1 Elección de tecnología

Criterios ponderados según las prioridades del encargo (1 = peor, 5 = mejor).

| Criterio (peso) | C#/WPF | C#/WinUI 3 | C++/Win32 | Electron | Tauri |
|---|---|---|---|---|---|
| Integración profunda con Windows (x3) | 5 | 4 | 5 | 2 | 3 |
| Control de ventanas y procesos (x3) | 5 | 4 | 5 | 2 | 3 |
| Bajo consumo de recursos (x2) | 4 | 3 | 5 | 1 | 4 |
| Seguridad / superficie de ataque (x2) | 4 | 4 | 3 | 2 | 4 |
| Estabilidad (x2) | 5 | 3 | 4 | 4 | 3 |
| Mantenibilidad / velocidad de desarrollo (x2) | 5 | 4 | 2 | 5 | 4 |
| Ejecución en segundo plano + bandeja (x3) | 5 | 2 | 5 | 4 | 4 |
| **Total ponderado (máx. 85)** | **81** | 59 | 74 | 46 | 62 |

### Justificación de **C# / .NET 9 / WPF**

**A favor**
- **P/Invoke de primera clase.** Todo el núcleo del producto son llamadas a `user32`, `dwmapi`, `shell32`, `kernel32` y COM (`ITaskbarList`, `IShellLink`, `IImageList`). En C# esto es directo y seguro; en Electron/Tauri hay que escribir un módulo nativo o un *sidecar* y cruzar un puente IPC en el camino crítico del vigilante de ventanas (latencia y puntos de fallo extra).
- **Bandeja del sistema madura.** `System.Windows.Forms.NotifyIcon` está en el runtime de escritorio, sin dependencias. **WinUI 3 no tiene API de bandeja** y su modelo de "app sin ventana principal" sigue siendo problemático — descalificante para un producto que vive en segundo plano.
- **Hilo con bomba de mensajes propia.** `SetWinEventHook` necesita un hilo con `GetMessage`/`DispatchMessage`. En WPF es trivial montarlo aparte de la UI; en Electron implicaría el proceso principal de Node + addon nativo.
- **Un solo runtime, sin navegador embebido.** ~55–90 MB de RAM en reposo frente a los 180–350 MB de Electron. Importante: esta app está siempre encendida.
- **Superficie de ataque menor.** Sin motor JS, sin Chromium, sin `node_modules`. Para una app de seguridad, menos código de terceros es mejor.
- **DPAPI, registro, WMI, `FileVersionInfo`, `Process`** están todos en la BCL.

**En contra (asumido)**
- WPF no recibe funcionalidad nueva de UI; el look moderno hay que construirlo con estilos. Se resuelve con un tema propio (ya incluido) y no afecta a la funcionalidad.
- Requiere el runtime .NET, salvo publicación *self-contained* (que es lo que hace `build/build.ps1`).

**Por qué no C++/Win32**, siendo técnicamente el más capaz: triplica el tiempo de desarrollo y el riesgo de fallos de memoria en un servicio que corre 24/7, sin ganancia funcional real — todo lo que necesitamos es accesible por P/Invoke.

**Decisión: .NET 9 + WPF, x64, publicado self-contained y single-file.** El código Win32 está aislado en `AppLock.Core/Interop`, de modo que un futuro port a macOS/Linux sólo necesita reimplementar `IWindowConcealer`, `IWindowEnumerator`, `IProcessMonitor` y `IStartupManager`.

### Dependencias externas: **cero paquetes NuGet**
Todo se resuelve con la BCL y el runtime de escritorio. Motivos: compilación offline reproducible, superficie de ataque mínima y cero riesgo de cadena de suministro en una app de seguridad. Se ha implementado a mano lo poco que faltaba: contenedor DI (`ServiceContainer`), logger de fichero, DPAPI por P/Invoke y el runner de pruebas.

---

## 2.2 Estructura de la solución

```
AppLock.sln
├── src/AppLock.Core/          (biblioteca, net9.0-windows) — cero UI
│   ├── Abstractions/          interfaces de todos los módulos
│   ├── Models/                entidades persistidas + DTOs
│   ├── Hosting/               ServiceContainer (DI mínimo)
│   ├── Diagnostics/           FileLogger, AuditLog
│   ├── Security/              PinService, Pbkdf2, LockoutPolicy, DpapiProtector
│   ├── Configuration/         StateStore (JSON + DPAPI, escritura atómica)
│   ├── Interop/               NativeMethods, Dwm, ShellInterop, MessageLoopThread
│   ├── Processes/             ProcessMonitor, AppInventoryService, IconExtractor
│   ├── Windowing/             WindowEnumerator, WindowConcealer, WindowTracker
│   ├── Locking/               LockManager  ← orquestador central
│   └── SystemIntegration/     StartupManager, IdleMonitor, SessionMonitor, Guardian
├── src/AppLock.App/           (WPF exe, net9.0-windows)
│   ├── Views/ ViewModels/ Controls/ Converters/ Themes/ Services/
│   └── Bootstrapper.cs        composición de dependencias
├── tests/AppLock.Tests/       runner propio sin dependencias
├── installer/AppLock.iss      Inno Setup
├── build/                     build.ps1, make-icon.ps1
└── docs/
```

Regla de dependencias: **`App` → `Core`. Nunca al revés.** `Core` no referencia WPF.

---

## 2.3 Módulos e interfaces

| Módulo | Interfaz | Responsabilidad |
|---|---|---|
| Secure Storage | `IStateStore` | Cargar/guardar el estado cifrado con DPAPI; escritura atómica |
| PIN / Auth | `IPinService` | Alta, cambio y verificación del PIN; política de bloqueo por intentos |
| Configuration | `IConfigurationService` | Acceso tipado a `AppSettings` y a la lista de apps; notifica cambios |
| Process Monitor | `IProcessMonitor` | `ProcessStarted` / `ProcessStopped`; snapshot de procesos con ruta real |
| App Inventory | `IAppInventoryService` | Descubrir apps (Menú Inicio, procesos con ventana, manual) |
| Window Manager | `IWindowEnumerator` | Ventanas top-level de un conjunto de PIDs |
| Window Manager | `IWindowConcealer` | Ocultar/restaurar un `HWND` con verificación y degradación |
| Window Manager | `IWindowTracker` | Hooks WinEvent; notifica ventanas nuevas/mostradas/al frente |
| Lock Manager | `ILockManager` | **Orquestador**: qué está bloqueado, aplicar, reimponer, restaurar |
| Startup | `IStartupManager` | Clave `Run` de HKCU |
| Idle / Session | `IIdleMonitor`, `ISessionMonitor` | Inactividad, bloqueo de sesión, suspensión/reanudación |
| Tray | `ITrayService` (capa App) | Icono, menú contextual, notificaciones |
| Logging | `ILogger`, `IAuditLog` | Log rotativo + auditoría JSONL |

### Flujo: "BLOQUEAR AHORA"

```
MainViewModel.LockAllCommand
   -> ILockManager.LockAsync(appIds, reason: Manual)
        for each app:
          IProcessMonitor.FindProcesses(app.Identity)      // por ruta de exe
          IWindowEnumerator.GetTopLevelWindows(pids)
          for each hwnd: IWindowConcealer.Conceal(hwnd)    // pipeline + verificación
          registra ConcealedWindow en el estado en memoria
        marca app.IsLocked = true
   -> IConfigurationService.Save()                          // sobrevive a reinicios
   -> IAuditLog.Record(AppLocked)
   -> evento LockStateChanged -> UI + bandeja se actualizan
```

### Flujo: la app bloqueada intenta reaparecer

```
WinEvent (OBJECT_SHOW / FOREGROUND / UNCLOAKED / MINIMIZEEND)
   -> WindowTracker (hilo con bomba de mensajes)
   -> ¿PID pertenece a una app bloqueada?  (mapa PID -> appId, refrescado por ProcessMonitor)
        sí -> IWindowConcealer.Conceal(hwnd)   [reimposición, ~20-60 ms]
              IAuditLog.Record(ReconcealedWindow)
```

### Flujo: relanzar una app bloqueada (criterio de éxito 10-12)

```
ProcessMonitor (sondeo 2 s)  ->  ProcessStarted(pid, exePath)
   -> LockManager: ¿coincide con una app protegida?
        · app estaba bloqueada        -> ocultar sus ventanas al aparecer
        · Settings.LockOnAppLaunch    -> bloquearla ahora
   -> si Settings.ShowLockScreenOnAttempt -> mostrar LockScreen con el PIN
```

Como el sondeo puede llegar hasta 2 s tarde, `WindowTracker` escucha además `EVENT_OBJECT_CREATE` de **cualquier** proceso y resuelve el PID en el acto: en la práctica la ventana se oculta antes o justo al pintarse.

---

## 2.4 Modelo de datos persistido

Fichero: `%LOCALAPPDATA%\AppLock\state.dat` — JSON serializado, comprimido en DPAPI (`CRYPTPROTECT_UI_FORBIDDEN`, ámbito usuario actual, con entropía secundaria fija de la app). Escritura atómica: `state.tmp` → `File.Replace` → `state.bak`.

```jsonc
{
  "schemaVersion": 1,
  "pin": {
    "algorithm": "PBKDF2-SHA256",
    "iterations": 210000,
    "salt": "base64(16 bytes)",
    "hash": "base64(32 bytes)",
    "failedAttempts": 0,
    "lockoutUntilUtc": null,
    "updatedUtc": "2026-08-19T10:00:00Z"
  },
  "settings": {
    "startWithWindows": true,
    "startMinimized": true,
    "lockAllOnStartup": false,
    "reLockOnRelaunch": true,
    "lockOnAppLaunch": false,
    "lockOnSessionLock": true,
    "lockOnResume": true,
    "autoLockOnIdle": false,
    "idleMinutes": 10,
    "showLockScreenOnAttempt": true,
    "hideAppIdentityOnLockScreen": false,
    "exitProtection": "RequirePin",
    "guardianEnabled": true,
    "concealmentStrategy": "Auto",
    "disableWindowInput": true,
    "maxAttemptsBeforeLockout": 5
  },
  "apps": [
    {
      "id": "8f3c...",
      "displayName": "Google Chrome",
      "executablePath": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
      "fileName": "chrome.exe",
      "companyName": "Google LLC",
      "productName": "Google Chrome",
      "protectionEnabled": true,
      "isLocked": false,
      "iconFile": "8f3c.png",
      "addedUtc": "2026-08-19T10:00:00Z"
    }
  ]
}
```

### Identidad de aplicación (requisito 15: "no confíes sólo en el nombre del proceso")

`AppIdentity` empareja en tres niveles, en orden:

1. **Ruta canónica del ejecutable** (normalizada, mayúsculas/minúsculas ignoradas, `~1` de 8.3 resuelto). Es la que se usa el 99 % de las veces y cubre gratis todos los procesos hijos de Chrome.
2. Si esa ruta ya no existe → **`fileName` + `companyName` + `productName`** de `FileVersionInfo`. Cubre actualizaciones que mueven el binario (p. ej. `Application\\1.2.3\\app.exe`).
3. Si tampoco → la app se marca `Unresolved` en la UI, con acción "Buscar de nuevo".

Nunca se empareja sólo por nombre de proceso: dos `updater.exe` en rutas distintas son apps distintas.

---

## 2.5 Patrones aplicados

- **MVVM** en la capa App: Views sin lógica, ViewModels con `INotifyPropertyChanged` y `RelayCommand`; ni un `using System.Windows` en `Core`.
- **Inyección de dependencias** con `ServiceContainer` (registro por fábrica, singletons, `IDisposable` en orden inverso). Todo se compone en `Bootstrapper`.
- **Strategy** en `WindowConcealer` (`Auto` / `Cloak` / `Hide` / `OffScreen`), seleccionable desde ajustes para depurar apps problemáticas.
- **Repository** ligero: `IStateStore` aísla el formato de persistencia del resto.
- **Observer**: `ILockManager.LockStateChanged`, `IProcessMonitor.ProcessStarted`, `IWindowTracker.WindowEvent`.
- **Memento** en `ConcealedWindow`: guarda el estado exacto previo (rect, exstyle, visible, cloaked, enabled) para restaurar sin efectos colaterales.

## 2.6 Modelo de hilos

| Hilo | Qué corre | Notas |
|---|---|---|
| UI (STA) | WPF + `NotifyIcon` | Nunca hace P/Invoke bloqueante sobre apps ajenas |
| `MessageLoopThread` | `SetWinEventHook` + `GetMessage` | Hilo dedicado, prioridad normal; los callbacks se despachan a un `ThreadPool` acotado |
| `ProcessMonitor` timer | Sondeo cada 2 s | `System.Threading.Timer` |
| `IdleMonitor` timer | `GetLastInputInfo` cada 15 s | Coste despreciable |

Toda mutación del estado de bloqueo pasa por un `lock` único en `LockManager`; los eventos hacia la UI se marshalan con `IUiDispatcher`.
