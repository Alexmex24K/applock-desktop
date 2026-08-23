# Despliegue en varios equipos

Cómo llevar AppLock de este ordenador a los demás.

---

## 8.1 Qué se reparte

Un único archivo:

```
artifacts\installer\AppLock-1.0.5-setup.exe      (~61 MB)
```

No hace falta nada más. El ejecutable que instala es **autocontenido**: lleva dentro el runtime de
.NET 9, así que funciona en un Windows recién puesto sin instalar nada previo.

| Requisito | Detalle |
|---|---|
| Sistema | Windows 10 versión 1809 o posterior, x64 |
| Permisos | Ninguno para la instalación por usuario; administrador sólo si se instala para todo el equipo |
| Red | Ninguna. El instalador no descarga nada y AppLock no se conecta a Internet |
| Antivirus | Ver 8.5 |

---

## 8.2 Instalación normal

Doble clic y siguiente. Por defecto instala **sólo para el usuario actual**, en
`%LOCALAPPDATA%\Programs\AppLock`, sin pedir administrador.

Es el modo recomendado, y no por comodidad: AppLock protege *la sesión de una persona*. Una
instalación por usuario deja los datos, el PIN y la lista de aplicaciones dentro del perfil, donde
otro usuario del mismo equipo no los ve.

---

## 8.3 Instalación desatendida

Para desplegar sin que nadie pulse nada:

```bat
:: Para el usuario que ejecuta el comando. No requiere administrador.
AppLock-1.0.5-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER

:: Para todo el equipo. Requiere ejecutarlo elevado.
AppLock-1.0.5-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /ALLUSERS

:: Con registro, útil cuando algo falla en un equipo concreto.
AppLock-1.0.5-setup.exe /VERYSILENT /NORESTART /CURRENTUSER /LOG="%TEMP%\applock-setup.log"
```

| Modificador | Para qué |
|---|---|
| `/VERYSILENT` | Sin ventanas ni barra de progreso |
| `/SILENT` | Sólo barra de progreso |
| `/SUPPRESSMSGBOXES` | Acepta los diálogos por defecto |
| `/NORESTART` | No reinicia (AppLock nunca lo necesita) |
| `/CURRENTUSER` / `/ALLUSERS` | Elige el ámbito |
| `/DIR="ruta"` | Cambia la carpeta de instalación |
| `/LOG="archivo"` | Registro detallado del instalador |
| `/TASKS="desktopicon"` | Añade el acceso directo del escritorio |

Códigos de salida: `0` correcto, `1` cancelado, `2` error de inicialización, `5` cancelado por el
usuario. Cualquier cosa distinta de 0 conviene tratarla como fallo en un script de despliegue.

### Desinstalación desatendida

```bat
"%LOCALAPPDATA%\Programs\AppLock\unins000.exe" /VERYSILENT /NORESTART
```

Pregunta si borrar los datos del usuario. En modo silencioso **los conserva**, que es la respuesta
segura: reinstalar no debe perder el PIN ni la lista.

---

## 8.4 Lo que cada equipo configura por su cuenta

Nada se comparte entre equipos, y es a propósito.

| Dato | Dónde vive |
|---|---|
| PIN, lista de aplicaciones, ajustes | `%LOCALAPPDATA%\AppLock\state.dat` |
| Iconos en caché | `%LOCALAPPDATA%\AppLock\icons` |
| Registro y auditoría | `%LOCALAPPDATA%\AppLock\logs` |
| Arranque con Windows | `HKCU\...\CurrentVersion\Run` |

`state.dat` está cifrado con **DPAPI ligado al usuario y al equipo**. Copiarlo a otra máquina no
sirve de nada: allí no se puede descifrar. Es una limitación deliberada — significa que llevarse el
archivo no se lleva el PIN — pero implica que **en cada equipo hay que crear el PIN y elegir las
aplicaciones a mano**, en el asistente del primer arranque.

Si algún día hiciera falta una configuración común para muchos equipos, habría que añadir un
formato exportable con su propia contraseña. No existe hoy.

---

## 8.5 Antivirus y SmartScreen

El instalador **no está firmado digitalmente**, así que en un equipo nuevo Windows mostrará
*"Windows protegió su PC"* y habrá que pulsar *Más información → Ejecutar de todas formas*.

Merece la pena decirlo claro: eso no es un defecto que se pueda arreglar escribiendo código. Firmar
requiere un certificado de firma de código comprado a una autoridad, y hasta que exista, cada equipo
verá el aviso. Con reputación acumulada SmartScreen deja de mostrarlo, pero eso lleva tiempo y
descargas.

Además, un programa que oculta ventanas de otros programas y engancha eventos del sistema se parece
a lo que hace cierto software indeseable. Algunos antivirus pueden marcarlo. AppLock no inyecta DLL
en otros procesos, no instala controladores ni ganchos de teclado globales, y todo el código fuente
está a la vista, pero eso hay que poder explicarlo al responsable de seguridad, no darlo por supuesto.

---

## 8.6 Comprobación después de instalar

En cada equipo, cinco cosas:

1. Arranca y aparece el asistente del PIN.
2. Tras crear el PIN, el icono está en la bandeja (puede estar en los iconos ocultos, tras la `^`).
3. Añadir una aplicación y bloquearla la oculta; el PIN la devuelve.
4. Los atajos responden. Si no, mirar `%LOCALAPPDATA%\AppLock\logs`: una combinación que otro
   programa ya tiene tomada queda anotada ahí y se cambia en Configuración.
5. Cerrar AppLock desde la bandeja retira su icono. Si queda uno muerto, es que se mató el proceso.

---

## 8.7 Actualizar

Ejecutar el instalador nuevo encima. Detecta la versión anterior, avisa si AppLock está en marcha y
conserva `state.dat`. No hace falta desinstalar primero.

Para actualizar sin intervención, con AppLock posiblemente en ejecución, conviene pedirle que salga
con orden antes — matarlo deja su icono muerto en la bandeja hasta que alguien pase el ratón:

```powershell
$h = $null
if ([System.Threading.EventWaitHandle]::TryOpenExisting("Local\AppLock.Quit.v1", [ref]$h)) {
    $null = $h.Set(); $h.Dispose(); Start-Sleep -Seconds 5
}
Start-Process .\AppLock-1.0.5-setup.exe -ArgumentList "/VERYSILENT","/NORESTART","/CURRENTUSER" -Wait
```
