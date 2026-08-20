# Graph Report - Bloqueador de app  (2026-08-19)

## Corpus Check
- Corpus is ~45,537 words - fits in a single context window. You may not need a graph.

## Summary
- 1233 nodes · 2476 edges · 80 communities (67 shown, 13 thin omitted)
- Extraction: 92% EXTRACTED · 8% INFERRED · 0% AMBIGUOUS · INFERRED: 188 edges (avg confidence: 0.81)
- Token cost: 0 input · 0 output

## Community Hubs (Navigation)
- Interop Win32 y ocultacion
- Interop de shell e iconos
- Arranque, instancia unica y salida
- Monitor de procesos
- ViewModel de configuracion
- Asistente de primer arranque
- Hilo con bomba de mensajes
- Almacenamiento cifrado del estado
- Bindings de la ventana principal
- Entrada de PIN (ViewModels)
- Modelo de amenazas y seguridad
- Interfaces de abstraccion del nucleo
- Espacios de nombres del nucleo
- Espacios de nombres de la app WPF
- Servicio de PIN y boveda
- Orquestacion de eventos de bloqueo
- Bindings del dialogo Agregar app
- ViewModel de agregar aplicaciones
- ViewModel del asistente
- ViewModel principal
- Dialogo de PIN (vista)
- Estado y configuracion de apps
- Vista de pantalla de bloqueo
- Servicio de configuracion
- Runner de pruebas y aserciones
- Control PinDots
- Servicio de bandeja del sistema
- Comandos de bloqueo y desbloqueo
- Inventario de aplicaciones
- Proyectos de pruebas y ventanas
- Convertidores de valores WPF
- Identidad de aplicacion
- Tema visual oscuro
- Guardian anti-cierre
- Falso monitor de procesos
- Falsos de ventana para pruebas
- Chrome personalizado de ventana
- Ajustes y politica de PIN
- Vigilancia y persistencia del bloqueo
- MVVM: comandos y base
- Servicio de dialogos
- Banco de pruebas del LockManager
- Eventos de dominio
- Monitor de sesion y energia
- API asincrona de bloqueo
- Monitores y enumeracion
- Pipeline de ocultacion de ventanas
- Interfaces de PIN y arranque
- Atajo global y WndProc
- Registro de auditoria
- Prueba de humo extremo a extremo
- Logger de fichero rotativo
- Ajustes y politica de salida
- Cache de iconos en la UI
- Despachador de UI
- Ventanas con barra arrastrable
- Abstraccion de logging
- Fila de aplicacion en la lista
- Loggers de prueba
- Proyectos y solucion MSBuild
- Ventana de bloqueo por monitor
- Monitor de inactividad
- Auditoria en pruebas
- Interfaz de inventario
- Enumerador de ventanas y adopcion
- Cifrado DPAPI
- Motor del runner de pruebas
- Emparejamiento multiproceso
- Interop de iconos nativos
- Arranque con Windows
- Suites de pruebas por area
- Seguridad: PIN y bloqueo temporal
- Rutas de datos en disco
- Colocacion de ventanas
- Ventana principal y atajo global
- Extensiones del contenedor DI
- Anti-captura descartado
- Escritorio alterno descartado
- Escritorios virtuales descartados
- Overlay topmost descartado

## God Nodes (most connected - your core abstractions)
1. `NativeMethods` - 51 edges
2. `LockManager` - 41 edges
3. `Window` - 40 edges
4. `Window` - 37 edges
5. `MainViewModel` - 35 edges
6. `ILogger` - 31 edges
7. `AppLock.Core.Abstractions` - 29 edges
8. `AppLock.Core.Models` - 29 edges
9. `ProtectedApp` - 28 edges
10. `Window` - 26 edges

## Surprising Connections (you probably didn't know these)
- `Bloqueo temporal persistido` --semantically_similar_to--> `H1 - Mementos de ventana persistidos`  [INFERRED] [semantically similar]
  docs/05-seguridad-limitaciones.md → docs/07-hardening.md
- `NullLogger` --implements--> `ILogger`  [EXTRACTED]
  tests/AppLock.Tests/Fakes.cs → src/AppLock.Core/Abstractions/Interfaces.cs
- `ConsoleLogger` --implements--> `ILogger`  [EXTRACTED]
  tests/AppLock.Tests/InventoryDiagnostic.cs → src/AppLock.Core/Abstractions/Interfaces.cs
- `RecordingAuditLog` --implements--> `IAuditLog`  [EXTRACTED]
  tests/AppLock.Tests/Fakes.cs → src/AppLock.Core/Abstractions/Interfaces.cs
- `FakeProcessMonitor` --implements--> `IProcessMonitor`  [EXTRACTED]
  tests/AppLock.Tests/Fakes.cs → src/AppLock.Core/Abstractions/Interfaces.cs

## Import Cycles
- None detected.

## Hyperedges (group relationships)
- **Pipeline de ocultacion de ventanas** — docs_01_analisis_tecnico_dwm_cloaking, docs_01_analisis_tecnico_sw_hide, docs_01_analisis_tecnico_verificacion_ocultacion, docs_01_analisis_tecnico_repliegue_fuera_de_pantalla, src_applock_core_windowing_windowconcealer [EXTRACTED 1.00]
- **Cadena de proteccion del PIN** — docs_05_seguridad_limitaciones_proteccion_pin, docs_05_seguridad_limitaciones_lockout_persistido, docs_05_seguridad_limitaciones_limite_pin_corto, src_applock_core_security_pinservice, src_applock_core_security_dpapiprotector [EXTRACTED 1.00]
- **Defensa en capas contra la evasion** — docs_01_analisis_tecnico_winevent_hook, docs_01_analisis_tecnico_sondeo_procesos, docs_07_hardening_h2_enforcenow_verifica, docs_07_hardening_h3_bloqueo_al_lanzar, docs_05_seguridad_limitaciones_fail_secure [INFERRED 0.95]

## Communities (80 total, 13 thin omitted)

### Community 0 - "Interop Win32 y ocultacion"
Cohesion: 0.06
Nodes (32): DATA_BLOB, EnumWindowsProc, LASTINPUTINFO, MSG, POINT, IWindowConcealer, DATA_BLOB, LASTINPUTINFO (+24 more)

### Community 1 - "Interop de shell e iconos"
Cohesion: 0.05
Nodes (20): Guid, IImageList, ITaskbarList, PreserveSig, IImageList, IPersistFile, IShellLinkW, ITaskbarList (+12 more)

### Community 2 - "Arranque, instancia unica y salida"
Cohesion: 0.05
Nodes (25): H4 - Guardian activable en caliente, ExitEventArgs, IServiceProvider, Mutex, Application, App, bool, EventWaitHandle (+17 more)

### Community 3 - "Monitor de procesos"
Cohesion: 0.08
Nodes (25): RECT, ProcessMonitor, VersionInfo, bool, ConcurrentDictionary, Dictionary, int, object (+17 more)

### Community 4 - "ViewModel de configuracion"
Cohesion: 0.06
Nodes (38): AutoLockOnIdle, ChangePinCommand, CloseCommand, DisableWindowInput, ExitOptions, GuardianEnabled, HasPinMessage, HideAppIdentityOnLockScreen (+30 more)

### Community 5 - "Asistente de primer arranque"
Cohesion: 0.06
Nodes (32): BackCommand, FinishCommand, HasMessage, IsAppsStep, IsLoadingApps, Message, MessageIsError, StepIndicator (+24 more)

### Community 6 - "Hilo con bomba de mensajes"
Cohesion: 0.07
Nodes (21): ManualResetEventSlim, SendOrPostCallback, MessageLoopThread, WindowsMessageSynchronizationContext, Action, bool, ConcurrentDictionary, IntPtr (+13 more)

### Community 7 - "Almacenamiento cifrado del estado"
Cohesion: 0.09
Nodes (15): SHFILEINFO, ISecretProtector, IStateStore, StateStore, JsonSerializerOptions, object, string, AppLockState (+7 more)

### Community 8 - "Bindings de la ventana principal"
Cohesion: 0.06
Nodes (33): ActionCaption, AddAppCommand, AppsView, CanToggleLock, DataContext, DataContext.ToggleLockCommand, HasApps, HasWarning (+25 more)

### Community 9 - "Entrada de PIN (ViewModels)"
Cohesion: 0.12
Nodes (11): LockScreenViewModel, PinPadViewModel, PinPromptViewModel, BitmapImage, bool, DispatcherTimer, ICommand, string (+3 more)

### Community 10 - "Modelo de amenazas y seguridad"
Cohesion: 0.11
Nodes (20): Limitacion UIPI con procesos elevados, Cero dependencias NuGet, Eleccion de C# .NET 9 WPF, Ocultar la identidad de la app bloqueada, Bloque de intentos de evasion, Criterio de exito del encargo, Actores considerados, Limite de un PIN de 4 digitos (+12 more)

### Community 11 - "Interfaces de abstraccion del nucleo"
Cohesion: 0.12
Nodes (10): Separacion Core / UI, Portabilidad a macOS y Linux, IDisposable, IAuditLog, IIdleMonitor, ISessionMonitor, IWindowTracker, WindowEventKind (+2 more)

### Community 12 - "Espacios de nombres del nucleo"
Cohesion: 0.24
Nodes (8): AppLock.Core.Interop, AppLock.Core.Configuration, AppLock.Core.Hosting, AppLock.Core.SystemIntegration, AppLock.Core.Processes, AppLock.Core.Abstractions, AppLock.Core.Diagnostics, Inyeccion de dependencias minima

### Community 13 - "Espacios de nombres de la app WPF"
Cohesion: 0.20
Nodes (6): AppLock.App, AppLock.App.Services, AppLock.App.Views, AppLock.Core.Models, AppLock.App.ViewModels, Icono en la bandeja del sistema

### Community 14 - "Servicio de PIN y boveda"
Cohesion: 0.24
Nodes (5): PinVault, DateTimeOffset, PinService, object, TimeSpan

### Community 15 - "Orquestacion de eventos de bloqueo"
Cohesion: 0.15
Nodes (9): LockManager, bool, Dictionary, EventArgs, int, IntPtr, long, object (+1 more)

### Community 16 - "Bindings del dialogo Agregar app"
Cohesion: 0.11
Nodes (17): AddSelectedCommand, Badge, IsLoading, IsSelectable, Window, BrowseCommand, CancelCommand, CandidatesView (+9 more)

### Community 17 - "ViewModel de agregar aplicaciones"
Cohesion: 0.14
Nodes (9): CancellationTokenSource, AddAppViewModel, DiscoveredAppViewModel, BitmapImage, bool, ICollectionView, ICommand, ObservableCollection (+1 more)

### Community 18 - "ViewModel del asistente"
Cohesion: 0.16
Nodes (10): INotifyPropertyChanged, SetupViewModel, bool, ICollectionView, ICommand, int, ObservableCollection, string (+2 more)

### Community 19 - "ViewModel principal"
Cohesion: 0.14
Nodes (10): MainViewModel, bool, Brush, DispatcherTimer, EventArgs, ICollectionView, ICommand, ObservableCollection (+2 more)

### Community 20 - "Dialogo de PIN (vista)"
Cohesion: 0.12
Nodes (16): AppName, HasAppName, Reason, Dots, Window, AppIcon, CancelCommand, BoolToVis (+8 more)

### Community 21 - "Estado y configuracion de apps"
Cohesion: 0.16
Nodes (6): IConfigurationService, AppResolutionState, ProtectedApp, DateTimeOffset, List, AppLockStatus

### Community 22 - "Vista de pantalla de bloqueo"
Cohesion: 0.13
Nodes (16): Headline, ShowsIdentity, Subline, Dots, Window, AppIcon, BoolToVis, NotNullToVis (+8 more)

### Community 23 - "Servicio de configuracion"
Cohesion: 0.23
Nodes (5): ConfigurationService, Action, IReadOnlyList, object, string

### Community 24 - "Runner de pruebas y aserciones"
Cohesion: 0.29
Nodes (3): Program, Assert, Action

### Community 25 - "Control PinDots"
Cohesion: 0.15
Nodes (10): ContentControl, AppLock.App.Controls, DependencyObject, DependencyProperty, DependencyPropertyChangedEventArgs, Validacion automatica al cuarto digito, PinDots, Brush (+2 more)

### Community 26 - "Servicio de bandeja del sistema"
Cohesion: 0.19
Nodes (7): Icon, NotifyIcon, TrayService, bool, Color, EventArgs, ToolStripMenuItem

### Community 27 - "Comandos de bloqueo y desbloqueo"
Cohesion: 0.21
Nodes (3): Task, ILockManager, Task

### Community 28 - "Inventario de aplicaciones"
Cohesion: 0.30
Nodes (6): DiscoveredApp, AppInventoryService, CancellationToken, IReadOnlyList, string, Task

### Community 29 - "Proyectos de pruebas y ventanas"
Cohesion: 0.19
Nodes (8): AppLock.Core.Windowing, AppLock.Tests, AppLock.Core.Locking, Continuidad de audio y descargas, Terminar o suspender el proceso (descartado), Prueba de humo de extremo a extremo, Pruebas contra ventanas reales, Suite automatica de pruebas

### Community 30 - "Convertidores de valores WPF"
Cohesion: 0.27
Nodes (7): AppLock.App.Converters, CultureInfo, IValueConverter, InverseBoolConverter, InverseBoolToVisibilityConverter, NotNullToVisibilityConverter, Type

### Community 31 - "Identidad de aplicacion"
Cohesion: 0.24
Nodes (3): IEquatable, AppIdentity, IReadOnlyList

### Community 32 - "Tema visual oscuro"
Cohesion: 0.16
Nodes (13): Bd, Box, Knob, PART_ContentHost, PART_Track, ResourceDictionary, Tick, Track (+5 more)

### Community 33 - "Guardian anti-cierre"
Cohesion: 0.18
Nodes (7): Guardian, bool, EventWaitHandle, int, Process, string, TimeSpan

### Community 34 - "Falso monitor de procesos"
Cohesion: 0.19
Nodes (4): DateTime, ProcessInfo, FakeProcessMonitor, IReadOnlyList

### Community 35 - "Falsos de ventana para pruebas"
Cohesion: 0.22
Nodes (6): HashSet, FakeConcealer, FakeWindowEnumerator, IntPtr, IReadOnlyCollection, List

### Community 36 - "Chrome personalizado de ventana"
Cohesion: 0.22
Nodes (7): HwndSource, MainWindow, bool, int, MouseButtonEventArgs, RoutedEventArgs, uint

### Community 37 - "Ajustes y politica de PIN"
Cohesion: 0.19
Nodes (9): SettingsViewModel, StrategyOption, bool, ICommand, IReadOnlyList, string, PinPolicy, int (+1 more)

### Community 38 - "Vigilancia y persistencia del bloqueo"
Cohesion: 0.20
Nodes (8): Sondeo diferencial de procesos, Vigilante SetWinEventHook, Modelo de hilos, Modelo de datos persistido, Propiedad fail-secure, H1 - Mementos de ventana persistidos, H2 - EnforceNow verifica lo que ya retiene, H3 - Bloqueo inmediato al lanzar la app

### Community 39 - "MVVM: comandos y base"
Cohesion: 0.20
Nodes (7): Patron MVVM, ICommand, AsyncRelayCommand, RelayCommand, Action, bool, Func

### Community 42 - "Eventos de dominio"
Cohesion: 0.20
Nodes (7): EventArgs, LockAttemptEventArgs, WindowEventArgs, LockStateChangedEventArgs, ProcessLifecycleEventArgs, IReadOnlyList, EventHandler

### Community 43 - "Monitor de sesion y energia"
Cohesion: 0.22
Nodes (6): PowerModeChangedEventArgs, SessionSwitchEventArgs, SessionMonitor, bool, EventHandler, string

### Community 44 - "API asincrona de bloqueo"
Cohesion: 0.40
Nodes (3): IReadOnlyList, Task, LockReason

### Community 45 - "Monitores y enumeracion"
Cohesion: 0.20
Nodes (3): IProcessMonitor, IReadOnlyCollection, IReadOnlyList

### Community 46 - "Pipeline de ocultacion de ventanas"
Cohesion: 0.31
Nodes (7): DWM Cloaking, Ocultacion en capas con verificacion, Repliegue fuera de pantalla, ShowWindow SW_HIDE, Verificacion de la ocultacion, Memento de ventana ocultada, Pantalla de bloqueo

### Community 47 - "Interfaces de PIN y arranque"
Cohesion: 0.22
Nodes (3): IPinService, IStartupManager, PinVerificationResult

### Community 48 - "Atajo global y WndProc"
Cohesion: 0.27
Nodes (4): DllImport, EventArgs, IntPtr, MarshalAs

### Community 49 - "Registro de auditoria"
Cohesion: 0.20
Nodes (8): AuditEntry, AuditJsonContext, AuditLog, DateTimeOffset, IReadOnlyList, JsonSerializerOptions, object, string

### Community 50 - "Prueba de humo extremo a extremo"
Cohesion: 0.31
Nodes (4): SmokeTest, Func, Process, string

### Community 51 - "Logger de fichero rotativo"
Cohesion: 0.25
Nodes (5): DateOnly, FileLogger, bool, int, StreamWriter

### Community 52 - "Ajustes y politica de salida"
Cohesion: 0.25
Nodes (5): Configuracion recomendada, ExitOption, Action, AppSettings, ExitProtectionMode

### Community 53 - "Cache de iconos en la UI"
Cohesion: 0.33
Nodes (4): IconImageCache, BitmapImage, ConcurrentDictionary, IIconService

### Community 54 - "Despachador de UI"
Cohesion: 0.28
Nodes (5): WpfUiDispatcher, Action, Dispatcher, IUiDispatcher, Action

### Community 55 - "Ventanas con barra arrastrable"
Cohesion: 0.22
Nodes (6): AddAppWindow, MouseButtonEventArgs, PinPromptWindow, MouseButtonEventArgs, RoutedEventArgs, Window

### Community 56 - "Abstraccion de logging"
Cohesion: 0.44
Nodes (4): ILogger, Exception, LoggerExtensions, Exception

### Community 57 - "Fila de aplicacion en la lista"
Cohesion: 0.29
Nodes (6): AppRowViewModel, BitmapImage, bool, Brush, int, string

### Community 58 - "Loggers de prueba"
Cohesion: 0.25
Nodes (5): LogLevel, NullLogger, Exception, ConsoleLogger, Exception

### Community 59 - "Proyectos y solucion MSBuild"
Cohesion: 0.38
Nodes (3): Microsoft.NET.Sdk, Microsoft.NET.Sdk, Microsoft.NET.Sdk

### Community 60 - "Ventana de bloqueo por monitor"
Cohesion: 0.29
Nodes (4): Rectangle, LockScreenWindow, EventArgs, RoutedEventArgs

### Community 61 - "Monitor de inactividad"
Cohesion: 0.43
Nodes (3): IdleMonitor, Timer, TimeSpan

### Community 62 - "Auditoria en pruebas"
Cohesion: 0.47
Nodes (4): Detail, AuditEventType, RecordingAuditLog, Type

### Community 63 - "Interfaz de inventario"
Cohesion: 0.33
Nodes (3): Task, IAppInventoryService, CancellationToken

### Community 66 - "Motor del runner de pruebas"
Cohesion: 0.50
Nodes (3): ConsoleColor, Test, List

### Community 67 - "Emparejamiento multiproceso"
Cohesion: 0.50
Nodes (4): Modelo multiproceso de los navegadores, Identidad de aplicacion por niveles, Bloque de pruebas con navegadores, Validacion doble al readoptar ventanas

### Community 68 - "Interop de iconos nativos"
Cohesion: 0.40
Nodes (4): NativeIcon, DllImport, IntPtr, MarshalAs

### Community 70 - "Suites de pruebas por area"
Cohesion: 0.50
Nodes (3): Audit, Configuration, Pin

### Community 72 - "Rutas de datos en disco"
Cohesion: 0.50
Nodes (3): Rutas de datos en tiempo de ejecucion, AppPaths, string

## Knowledge Gaps
- **140 isolated node(s):** `Microsoft.NET.Sdk`, `AppLock.App.Controls`, `AppLock.App.Converters`, `ScrollViewer`, `Path` (+135 more)
  These have ≤1 connection - possible missing edges or undocumented components.
- **13 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `ILogger` connect `Abstraccion de logging` to `Interop Win32 y ocultacion`, `Monitor de procesos`, `Hilo con bomba de mensajes`, `Almacenamiento cifrado del estado`, `Interfaces de abstraccion del nucleo`, `Orquestacion de eventos de bloqueo`, `ViewModel de agregar aplicaciones`, `ViewModel del asistente`, `ViewModel principal`, `Servicio de configuracion`, `Servicio de bandeja del sistema`, `Comandos de bloqueo y desbloqueo`, `Inventario de aplicaciones`, `Guardian anti-cierre`, `Ajustes y politica de PIN`, `Monitor de sesion y energia`, `Registro de auditoria`, `Logger de fichero rotativo`, `Loggers de prueba`, `Monitor de inactividad`, `Arranque con Windows`?**
  _High betweenness centrality (0.170) - this node is a cross-community bridge._
- **Why does `MainViewModel` connect `ViewModel principal` to `Arranque, instancia unica y salida`, `Servicio de dialogos`, `Bindings de la ventana principal`, `Eventos de dominio`, `Interfaces de abstraccion del nucleo`, `Espacios de nombres de la app WPF`, `Interfaces de PIN y arranque`, `ViewModel de agregar aplicaciones`, `ViewModel del asistente`, `Cache de iconos en la UI`, `Estado y configuracion de apps`, `Abstraccion de logging`, `Fila de aplicacion en la lista`, `Comandos de bloqueo y desbloqueo`?**
  _High betweenness centrality (0.130) - this node is a cross-community bridge._
- **Why does `SetupWindow` connect `Asistente de primer arranque` to `ViewModel del asistente`, `Espacios de nombres de la app WPF`, `Ventanas con barra arrastrable`?**
  _High betweenness centrality (0.095) - this node is a cross-community bridge._
- **What connects `Microsoft.NET.Sdk`, `AppLock.App.Controls`, `AppLock.App.Converters` to the rest of the system?**
  _140 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `Interop Win32 y ocultacion` be split into smaller, more focused modules?**
  _Cohesion score 0.05897435897435897 - nodes in this community are weakly interconnected._
- **Should `Interop de shell e iconos` be split into smaller, more focused modules?**
  _Cohesion score 0.05182443151771549 - nodes in this community are weakly interconnected._
- **Should `Arranque, instancia unica y salida` be split into smaller, more focused modules?**
  _Cohesion score 0.05185185185185185 - nodes in this community are weakly interconnected._