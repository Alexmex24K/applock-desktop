# Registro de cambios

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/).
Versionado [semántico](https://semver.org/lang/es/).

---

## [1.0.7] — 2026-09-21

### Añadido

- **`CONTEXTO.md` en la raíz del repositorio.** Todo lo necesario para entender el proyecto y
  seguir desarrollándolo, en un solo archivo: qué es y qué no es, el mapa del código, los
  invariantes que no se pueden romper, por qué cada constante de tiempo vale lo que vale, los
  cuatro objetos con nombre del sistema, cómo se prueba y qué sigue sin comprobar.

  La documentación en `docs/` explica cada área por separado y el `README.md` habla a quien va a
  *usar* AppLock. Faltaba lo de en medio: el punto de entrada para quien abra el repositorio y
  tenga que tocar el código sin haberlo escrito. Varias decisiones raras del código —el hilo de
  los atajos, los dos caminos que ocultan ventanas, los 25 segundos de margen al reabrir— sólo se
  entienden con el fallo que las originó al lado, y eso hasta ahora vivía en la memoria de quien
  las hizo.

  Incluye también las tres reglas de los bancos de prueba y la regla de no tocar
  `%LOCALAPPDATA%\AppLock` a mano, que están escritas donde están porque saltárselas ya costó la
  configuración de un usuario real.

### Cambiado

- La documentación de despliegue y el `README.md` apuntan al instalador `AppLock-1.0.7-setup.exe`.

---

## [1.0.6] — 2026-09-20

### Añadido

- **Se puede bloquear una aplicación aunque no esté abierta.** El botón *Bloquear* estaba
  deshabilitado para todo lo que no estuviera en marcha.

  En su momento tenía sentido: bloquear sólo ocultaba ventanas, así que bloquear algo sin ventanas
  no hacía nada y ofrecerlo habría sido mentir. Eso dejó de ser cierto en la 1.0.2, cuando una
  aplicación bloqueada pasó a **no poder abrirse**. Desde entonces bloquear una aplicación cerrada
  es el caso más útil que hay — «que esto siga cerrado hasta que yo ponga el PIN» — y era justo el
  que el botón impedía.

  El motor ya lo hacía bien; lo único que sobraba era la condición en la interfaz.

### Cambiado

- Una aplicación bloqueada y cerrada dice **«Cerrada · no se puede abrir sin el PIN»** en lugar de
  «No se está ejecutando». Lo segundo es cierto y se lee como si el bloqueo no estuviera haciendo
  nada, cuando es justo la razón por la que no va a abrirse.
- En el selector de desbloqueo, una aplicación sin ventanas ocultas dice **«Cerrada · el PIN la
  abrirá»** en vez de «0 ventanas ocultas», que ahora es un caso normal y no una rareza.

---

## [1.0.5] — 2026-08-23

### Corregido

- **Salir desde la bandeja lanzaba un error de .NET.** *"Value cannot be null. (Parameter 'window')"*,
  y AppLock no se cerraba.

  La confirmación era un `MessageBox` con la ventana principal como propietaria. Desde la bandeja no
  hay ventana principal: `MessageBox` construye internamente un `WindowInteropHelper` a partir de
  ella y eso lanza esa excepción exacta. La confirmación de salida se pide **siempre** desde la
  bandeja, así que el único diálogo condenado a chocar con esto era justo el de la salida.

  Ahora usa la hoja del propio producto, que no necesita propietaria — y que se escribió
  precisamente para no depender de los diálogos del sistema. Estos dos eran los últimos que
  quedaban sin migrar.

- **Ese fallo no dejó ni una línea en el registro.** El menú de la bandeja es WinForms y sus
  manejadores corren bajo su propio bucle de mensajes, no bajo el de WPF, así que el manejador de
  excepciones no controladas nunca lo vio: WinForms mostró su propio diálogo crudo y no se escribió
  nada. Ahora esas excepciones se registran y se cuentan al usuario con las palabras del producto.

### Interno

- `--ui-all` ejecuta los diez bancos de prueba contra la aplicación real y devuelve una tabla.
  Aparta la configuración del usuario una vez y la devuelve pase lo que pase.
- Cada banco corre en su propio proceso. Dos de ellos crean una `Application` de WPF, y sólo puede
  haber una por proceso; además así ninguno hereda estado global de otro.
- Arreglado un banco que llevaba roto sin que se notara —se desplazaba un número fijo de muescas
  hasta un control que había cambiado de sitio— y otro que era intermitente por usar esperas de
  tiempo fijo en vez de esperar a la condición.

---

## [1.0.4] — 2026-08-23

### Corregido

- **La ventana no tenía animación al minimizar ni al restaurar.** Desaparecía y reaparecía de golpe
  mientras el resto del escritorio se deslizaba.

  Windows sólo anima una ventana que lleve el estilo `WS_CAPTION`, y `WindowStyle="None"` —el que
  permite tener una barra de título propia— se lo quita. Medido antes de tocar nada: los estilos de
  la ventana eran `0x360F0000`, con los botones de minimizar y maximizar presentes y el bit de
  caption ausente, en un equipo con las animaciones del sistema activadas.

  El estilo se devuelve al crear la ventana. No se dibuja nada por ello: `WindowChrome` ya extiende
  el área de cliente sobre todo el marco, así que la caption existe para el gestor de ventanas y no
  existe para quien mira la pantalla — que es como funciona cualquier aplicación con barra de
  título propia.

  Comprobado filmándolo, porque una captura no muestra movimiento: se disparan los mensajes reales
  de minimizar y restaurar y se toman catorce fotogramas separados 25 ms. Sin el arreglo, minimizar
  daba `[100% 100% 100% …]` — la ventana ya no estaba en el primer fotograma. Con él,
  `[51% 72% 86% 100% …]`, una rampa. Verificado también que no cambia nada más: sin barra de título
  nativa, y maximizada sigue respetando la barra de tareas.

---

## [1.0.3] — 2026-08-21

### Corregido

- **«Finalizar tarea» en el administrador de tareas desactivaba la protección por completo.** El
  vigilante era un proceso *hijo* de AppLock, y «Finalizar tarea» termina el árbol entero: el guardia
  moría en el mismo clic que aquello que guardaba. AppLock no volvía, nada re-ocultaba nada, y la
  ventana protegida se podía recuperar.

  Medido, no supuesto: matando el árbol, la ventana volvía a pantalla y ahí se quedaba.

  El vigilante se crea ahora **fuera del árbol de AppLock**, colgado del propio explorador de
  Windows, con el atributo de `CreateProcess` que existe precisamente para esto. Quien recorra los
  descendientes de AppLock ya no lo encuentra, así que sobrevive al clic y devuelve AppLock. En la
  prueba, la ventana no llegó a estar visible ni una décima de segundo.

  Sigue siendo un proceso normal y visible llamado `AppLock.exe`: quien quiera puede terminarlo
  también. Eso no es un descuido, es lo que dice el modelo de amenazas — AppLock detiene a quien se
  sienta ante un ordenador desatendido, no a quien sabe lo que hace y tiene tiempo.

  Verificado además en el otro sentido: al salir con orden desde la bandeja no queda ningún proceso
  colgado. Un vigilante que sobrevive a su padre tiene que saber también cuándo parar.

---

## [1.0.2] — 2026-08-21

### Corregido

- **El PIN no abría la aplicación cuando ésta no estaba en marcha.** Al pulsar el acceso directo de
  una aplicación bloqueada, AppLock rechazaba el lanzamiento —correcto— pero si la aplicación no
  estaba corriendo no quedaba **nada que restaurar**, así que el PIN desbloqueaba la nada y no
  ocurría nada visible.

  Rechazar el lanzamiento era sólo media respuesta. Ahora AppLock anota que el usuario intentaba
  abrirla y, si al desbloquear no hay ninguna ventana que devolver, **la abre él**. Sólo en ese caso:
  si las ventanas reaparecen, el usuario ya tiene lo que pidió, y un desbloqueo normal desde la
  bandeja o desde la lista nunca resucita algo que se cerró a propósito.

  La aplicación recién abierta recibe 25 segundos de margen antes de que «bloquear al iniciarse»
  pueda volver a esconderla: un navegador tarda más de tres segundos en pintar su primera ventana, y
  se habría ocultado justo la ventana por la que se acababa de pagar un PIN.

- **La pantalla del PIN no recibía el teclado.** Había que hacer clic sobre ella antes de poder
  escribir el código. Windows niega el primer plano a un proceso que no está en primer plano, y
  AppLock siempre lo está —vive en la bandeja—, así que `Activate()` fallaba **en silencio**: la
  ventana aparecía y las teclas se iban a otra parte. Una pantalla de bloqueo en la que hay que
  hacer clic antes de teclear no es una pantalla de bloqueo.

  Resuelto con el mecanismo documentado para esto (`AttachThreadInput` durante el instante que dura
  la llamada), el mismo que usa el propio shell de Windows. Afecta también al diálogo del PIN.

### Interno

- `IAppLauncher`, para que «¿el desbloqueo reabre lo que el usuario intentaba abrir?» sea una
  pregunta que se pueda responder en una prueba sin lanzar programas de verdad.

---

## [1.0.1] — 2026-08-21

### Añadido

- **Bloqueo al dejar el equipo.** Cerrar sesión, apagar, reiniciar, suspender e hibernar bloquean
  todo lo que esté abierto. Antes había ajustes para Win+L y para la reanudación, pero nada
  escuchaba el momento de *irse*, que es justo cuando importa. El estado se escribe antes de que
  Windows se lleve el control, así que al volver todo sigue oculto.

  Se controla con *Configuración → Bloqueo automático → «Bloquear todo al cerrar sesión, suspender o
  apagar»*, activado por defecto.

  AppLock **espera** a que el bloqueo termine en vez de lanzarlo y confiar: un bloqueo a medias
  cuando el proceso se congela deja el estado diciendo «desbloqueado», que es la respuesta
  equivocada para encontrarse al volver. La espera tiene un tope de 4 s para no retrasar un apagado;
  si se agota, queda anotado en el registro en vez de pasar en silencio.

- **`docs/08-despliegue.md`**, con los modificadores de instalación desatendida, los códigos de
  salida, la desinstalación silenciosa y una comprobación de cinco puntos para hacer en cada equipo.

### Corregido

- **El instalador fallaba en otros equipos con «no se puede encontrar la ruta especificada».**
  Creaba un acceso directo del menú Inicio apuntando a la *carpeta* `docs`. Un acceso directo a un
  directorio falla si la ruta no está disponible en ese instante —documentación omitida, o un menú
  Inicio redirigido a una ubicación de red que no responde— y en Inno Setup ese fallo **aborta la
  instalación entera**. Ahora el icono se omite si no puede crearse y la instalación continúa: un
  acceso directo a la documentación no vale una instalación fallida.

- **`/ALLUSERS` se ignoraba en silencio.** El instalador aceptaba cambiar de ámbito sólo por
  diálogo, no por línea de comandos, que es justo lo que hace falta para repartirlo por varios
  equipos.

### Nota sobre la 1.0.0

El instalador publicado como 1.0.0 se reemplazó dos veces mientras se corregían estos fallos, de
modo que pueden circular tres archivos distintos con el mismo número. A partir de aquí cada
corrección lleva su propio número y las publicaciones no se tocan.

Si tiene un `AppLock-1.0.0-setup.exe`, sustitúyalo por el 1.0.1 sin más: se instala encima y
conserva el PIN y la lista de aplicaciones.

---

## [1.0.0] — 2026-08-20

Primera versión.

Oculta las ventanas de las aplicaciones elegidas detrás de un PIN de cuatro dígitos **sin tocar sus
procesos**, de modo que lo que estuvieran reproduciendo sigue sonando mientras están fuera de la
vista.

### Lo que trae

- Bloqueo y desbloqueo por PIN, manual o automático: al arrancar, al iniciarse la aplicación
  protegida, por inactividad, al bloquear la sesión de Windows o al reanudar.
- Cuatro atajos globales configurables: elegir qué desbloquear, bloquear la aplicación actual,
  bloquear todo y desbloquear todo. Bloquear no pide PIN; desbloquear siempre.
- Una aplicación bloqueada no puede abrir ventanas nuevas: pulsar su icono no consigue nada, y sólo
  se cierra esa ventana — el proceso no se toca.
- Indicador en pantalla al estilo del overlay de llamada de Discord, con esquina, tamaño, número de
  burbujas y transparencia configurables.
- Tema claro, oscuro y «seguir a Windows», con el contraste medido y comprobado en cada compilación.
- Vigilante que relanza AppLock si alguien lo mata, y protección de salida por PIN.
- Registro y auditoría en `%LOCALAPPDATA%\AppLock\logs`.

### Cómo está construido

WPF sobre .NET 9, x64, autocontenido y **sin una sola dependencia de NuGet**: reproducible sin red y
con la menor superficie de suministro posible para un programa de seguridad.

PIN con PBKDF2-HMAC-SHA256 a 210.000 iteraciones sobre DPAPI, con bloqueo exponencial persistido
entre reinicios. A prueba de fallos por diseño: si AppLock muere, lo oculto sigue oculto.

### Lo que no hace

AppLock detiene a alguien que se sienta ante un ordenador desatendido. **No** detiene a alguien con
conocimientos y tiempo. El detalle honesto de lo que se puede evadir y por qué está en
`docs/05-seguridad-limitaciones.md`.
