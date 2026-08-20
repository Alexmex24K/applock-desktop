# Compilar, ejecutar y distribuir

## 7.1 Requisitos

| Para | Necesita |
|---|---|
| Compilar | **.NET SDK 9.0** o superior · Windows 10 1809 (17763) o superior · x64 |
| Ejecutar el build de desarrollo | .NET Desktop Runtime 9.0 |
| Ejecutar el build publicado | **Nada.** Es self-contained |
| Construir el instalador | [Inno Setup 6](https://jrsoftware.org/isdl.php) |

**Dependencias NuGet: ninguna.** La solución compila sin conexión a internet. La única descarga que
puede hacer falta es el *runtime pack* de .NET, y sólo al publicar en modo self-contained.

Comprobar el SDK:

```powershell
dotnet --version      # debe indicar 9.x
```

## 7.2 Compilar y ejecutar en desarrollo

```powershell
cd "ruta\al\proyecto"

# Compilar todo
dotnet build AppLock.sln

# Ejecutar
dotnet run --project src\AppLock.App
```

En el primer arranque aparece el asistente: crear PIN → confirmarlo → elegir aplicaciones.

Argumentos de línea de comandos:

| Argumento | Efecto |
|---|---|
| *(ninguno)* | Arranque normal, muestra la ventana principal |
| `--silent` | Arranca en la bandeja sin ventana. Es lo que escribe la clave `Run` |
| `--guardian <pid>` | Modo vigilante interno. **No usar manualmente** |

## 7.3 Ejecutar las pruebas

```powershell
# Suite unitaria (rápida)
dotnet run --project tests\AppLock.Tests

# Con las pruebas contra ventanas reales
dotnet run --project tests\AppLock.Tests -- --integration

# Prueba de humo del ejecutable
.\tests\AppLock.Tests\bin\Debug\net9.0-windows\win-x64\AppLock.Tests.exe --smoke `
    .\src\AppLock.App\bin\Debug\net9.0-windows\win-x64\AppLock.exe
```

## 7.4 Publicar

```powershell
# Build + pruebas + publicación self-contained
powershell -ExecutionPolicy Bypass -File build\build.ps1

# Sin pruebas, y construyendo también el instalador
powershell -ExecutionPolicy Bypass -File build\build.ps1 -SkipTests -Installer
```

Salidas:

```
artifacts\publish\AppLock.exe                  65,1 MB  self-contained, single-file, x64
artifacts\installer\AppLock-1.0.0-setup.exe    60,3 MB  instalador
```

### Instalar Inno Setup

```powershell
winget install --id JRSoftware.InnoSetup --scope user
```

Con `--scope user` queda en `%LOCALAPPDATA%\Programs\Inno Setup 6` y **no pide UAC**.
`build.ps1` busca `ISCC.exe` tanto ahí como en las dos rutas de `Program Files`.

### Verificar el instalador sin interacción

El ciclo completo se puede comprobar en silencio, que es como conviene validarlo en CI:

```powershell
# Instalar sin tareas opcionales
.\artifacts\installer\AppLock-1.0.0-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=""

# Comprobar que el binario instalado arranca
.\tests\...\AppLock.Tests.exe --smoke "$env:LOCALAPPDATA\Programs\AppLock\AppLock.exe"

# Desinstalar
& "$env:LOCALAPPDATA\Programs\AppLock\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

Verificado en este proyecto: instala sin UAC en `%LOCALAPPDATA%\Programs\AppLock`, no escribe la
clave `Run` si no se marca la tarea, y la desinstalación deja limpios la carpeta de programa, la
clave `Run`, la entrada de Programas y el Menú Inicio. Los **datos de usuario no se borran sin
confirmación**; en modo silencioso se aplica el valor por defecto, que es conservarlos.

### Por qué no se usa trimming ni ReadyToRun

- `PublishTrimmed` **rompe WPF**: el cargador de XAML resuelve tipos por reflexión y el recortador
  elimina lo que no ve referenciado estáticamente.
- `PublishReadyToRun` casi duplica el tamaño a cambio de un arranque más rápido, algo irrelevante en
  una aplicación que arranca una vez por sesión y luego vive en la bandeja.

Ambas decisiones están comentadas en `build/build.ps1`.

## 7.5 Firma digital (producción)

El instalador y el ejecutable **deberían firmarse** en una versión real. Sin firma, SmartScreen
mostrará un aviso a los primeros usuarios.

```powershell
signtool sign /fd sha256 /tr http://timestamp.digicert.com /td sha256 /a `
    artifacts\publish\AppLock.exe
```

En `installer\AppLock.iss` hay una directiva `SignTool` comentada para firmar también el instalador.

## 7.6 Dónde vive todo en tiempo de ejecución

```
%LOCALAPPDATA%\AppLock\
├── state.dat                  configuración + verificador del PIN (cifrado con DPAPI)
├── state.bak                  copia de la versión anterior (escritura atómica)
├── guardian-restarts.txt      contador antirrebote del vigilante
├── icons\<appId>.png          iconos cacheados
└── logs\
    ├── applock-AAAAMMDD.log   registro de diagnóstico (rota a diario, 14 días)
    └── audit.jsonl            registro de auditoría (append-only)
```

Clave de registro: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AppLock`.

**Desinstalación limpia**: quitar la clave `Run`, borrar la carpeta de instalación y borrar
`%LOCALAPPDATA%\AppLock`. El instalador hace las tres cosas y **pregunta** antes de la tercera.

## 7.7 Resolución de problemas

| Síntoma | Causa probable | Solución |
|---|---|---|
| Una app protegida no se oculta y muestra un aviso ámbar | Corre elevada y AppLock no | Ejecutar AppLock como administrador |
| "Instalados 0 hooks WinEvent" en el log | Directiva de seguridad o software que bloquea los hooks | Revisar el antivirus; sin hooks el vigilante degrada a sondeo |
| El asistente reaparece en cada arranque | `state.dat` no se puede descifrar (perfil de Windows recreado) | Revisar el log: se pone en cuarentena como `.corrupt-*` |
| La app arranca dos veces | Clave `Run` duplicada por el instalador y por Ajustes | Desmarcar "Iniciar con Windows" y volver a marcarlo |
| Las ventanas siguen ocultas tras desinstalar | Fail-secure: nadie las restauró | Reinstalar AppLock y desbloquear con el PIN, o cerrar y reabrir la aplicación |

Registro detallado: **Configuración → Avanzado → Registro detallado**, y luego
**Abrir carpeta de registros**.

## 7.8 Portar a macOS / Linux

El código Win32 está confinado a `AppLock.Core/Interop` y a cuatro implementaciones. Un port
necesita reemplazar sólo estas piezas:

| Interfaz | macOS | Linux (X11) |
|---|---|---|
| `IWindowConcealer` | `NSWindow.orderOut(_:)` vía Accessibility API (requiere permiso del usuario) | `XUnmapWindow` |
| `IWindowEnumerator` | `CGWindowListCopyWindowInfo` | `XQueryTree` + `_NET_CLIENT_LIST` |
| `IWindowTracker` | `AXObserver` sobre `kAXWindowCreatedNotification` | `XSelectInput` con `SubstructureNotifyMask` |
| `IProcessMonitor` | `proc_listpids` / `libproc` | `/proc` |
| `IStartupManager` | `LaunchAgents` plist | archivo `.desktop` en `~/.config/autostart` |
| `ISecretProtector` | Keychain | Secret Service / libsecret |

Todo lo demás — PIN, persistencia, orquestación, MVVM — es portable tal cual. Wayland es el caso
difícil: **no permite manipular ventanas ajenas por diseño**, así que allí este enfoque no funciona.
