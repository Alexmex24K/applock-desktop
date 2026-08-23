# FASE 6 — Hardening

Análisis de evasión posterior a la implementación, y qué se cambió como consecuencia.

El método fue recorrer cada vector de la lista del requisito 7 contra el código ya escrito y
preguntar *"¿qué pasa exactamente si alguien hace esto?"*. Cuatro respuestas fueron insatisfactorias.
Veintiocho fallos más (H5–H32) aparecieron después, con el producto ya en uso real: tres de ellos los
delató el propio registro de auditoría, que para eso está, y ocho los vio el usuario antes que
ninguna prueba. Uno (H20) no se ha logrado reproducir y está documentado como tal.

---

## 8.1 Fallos encontrados y corregidos

### H1 — Matar AppLock dejaba las aplicaciones ocultas para siempre 🔴 grave

**Cómo se descubrió.** Recorriendo el vector *"finalizar el proceso de AppLock desde el
Administrador de tareas"*. La propiedad *fail-secure* funcionaba: las ventanas seguían ocultas. Pero
al reabrir AppLock e introducir el PIN correcto, **las ventanas no volvían**.

**Causa.** `WindowEnumerator` filtra por `IsWindowVisible`. Una ventana ya oculta no tiene
`WS_VISIBLE`, así que la instancia nueva **no podía verla**. Los mementos de restauración vivían
sólo en memoria y morían con el proceso. Resultado: el usuario perdía el acceso a su propia
aplicación de forma permanente — sólo podía cerrarla y reabrirla, perdiendo su estado.

Es exactamente el fallo que un usuario normal encontraría el primer día, y convertía una virtud
(fail-secure) en pérdida de datos.

**Corrección.** `ConcealedWindow` ahora se serializa dentro de `ProtectedApp.ConcealedWindows` y se
persiste con el resto del estado. Al arrancar, `LockManager.AdoptPersistedRecords()` re-adopta esos
registros con **doble validación**:

1. `IWindowEnumerator.Exists(handle)` — la ventana debe seguir viva.
2. La ruta del ejecutable del proceso dueño debe seguir coincidiendo con la app configurada.

La segunda validación no es paranoia: Windows recicla PIDs **y** handles de ventana. Adoptar un
registro obsoleto haría que AppLock manipulase la ventana de una aplicación ajena.

Los registros obsoletos se descartan y se poda la lista persistida.

> Pruebas: *"After being killed, a restarted AppLock can still restore hidden windows"* y
> *"A stale persisted handle is discarded instead of restored blindly"*.

### H5 — Desbloquear se deshacía a sí mismo 🔴 grave (detectado en uso real)

**Cómo se descubrió.** En el registro de auditoría de una sesión real:

```
13:33:55.715  AppUnlocked (Manual)
13:33:55.773  WindowConcealed  "Nueva pestaña - Google Chrome"   <- 58 ms después
13:33:56.831  PinAccepted                                        <- el usuario reintenta
13:33:56.908  WindowConcealed  "new window: ..."
13:33:58.309  PinAccepted                                        <- y otra vez
```

**Causa.** `UnlockAsync` restauraba las ventanas **antes** de poner `IsLocked = false`. Al
reaparecer, cada ventana emitía `EVENT_OBJECT_SHOW`; el vigilante consultaba el estado, lo veía
todavía bloqueado, y las volvía a ocultar. El usuario introducía el PIN correcto, no pasaba nada
visible, y volvía a introducirlo.

**Corrección.** Se invierte el orden — primero se limpia el estado, después se restaura — y se
añade un **periodo de gracia de 3 s** tras cada desbloqueo durante el cual el vigilante ignora esa
aplicación. La gracia es necesaria además del orden: `ShowWindowAsync` es asíncrono, así que los
eventos llegan después de que `UnlockAsync` haya retornado. El mismo periodo impide que
`LockOnAppLaunch` vuelva a bloquear una app que el usuario acaba de desbloquear.

> Pruebas: *"Unlocking is not undone by the show events it causes"* (reproduce la carrera disparando
> el evento de ventana **dentro** de `Restore`, que es donde Windows lo emite de verdad) y
> *"A window appearing just after an unlock is left alone"*.

### H6 — Un proceso hijo por pestaña, una petición de PIN por proceso 🔴 grave

**Cómo se descubrió.** Reportado como *"con muchas pestañas hay que introducir la contraseña muchas
veces"*.

**Causa.** `OnProcessStarted` se dispara una vez **por proceso**, y Chromium arranca un proceso
*renderer* por pestaña, todos con la misma ruta de ejecutable. Cada uno superaba el emparejamiento,
lanzaba su propia tarea de bloqueo y llamaba a `RaiseAccessAttempt`. Diez pestañas, diez peticiones
de PIN — por procesos que ni siquiera poseen una ventana.

**Corrección**, en tres capas:

1. **Coalescencia por aplicación**: si ya hay una tarea de bloqueo en vuelo para esa app, los demás
   procesos se pliegan sobre ella en vez de arrancar la suya.
2. **Sólo se pide el PIN si apareció una ventana real**: un *renderer* no posee ninguna ventana de
   nivel superior, así que ya no genera petición.
3. **Enfriamiento de 5 s por aplicación** para las peticiones, y una única pantalla de PIN a la vez
   en toda la aplicación (antes sólo se deduplicaba por app, así que una ráfaga entre varias apps
   seguía encadenando diálogos).

> Pruebas: *"A burst of child processes produces exactly one PIN prompt"* (10 procesos, 1 petición),
> *"Repeated access attempts inside the cooldown are coalesced"* y *"No prompt is raised for an app
> that was unlocked meanwhile"*.

### H9 — La tarea de re-bloqueo sobrevivía al desbloqueo 🔴 grave (detectado en uso real)

**Cómo se descubrió.** El usuario informó de que seguía teniendo que introducir el PIN dos veces. El
log lo mostró con precisión:

```
14:43:38.755  WindowConcealed  new window: "Nueva pestaña"      <- clic en Chrome durante el bloqueo
14:43:40.766  PinAccepted
14:43:40.943  WindowRestored   "Prompt aplicación..."
14:43:40.975  WindowRestored   "Nueva pestaña"
14:43:40.975  WindowConcealed  "Prompt aplicación..."           <- re-ocultada al desbloquear
14:43:44.970  PinAccepted                                        <- segundo PIN
```

La pista está en el detalle: ese último `WindowConcealed` **no lleva el prefijo `new window:`**, así
que no venía del vigilante (corregido en H5) sino de `ConcealApp`.

**Causa.** Al relanzar una app bloqueada, `OnProcessStarted` lanza una tarea que sondea hasta 1,5 s
esperando a que aparezca la ventana. Esa tarea comprobaba el periodo de gracia **sólo al entrar**.
Si el usuario desbloqueaba mientras seguía en el bucle, la tarea volvía a ocultar las ventanas recién
restauradas y, peor aún, ponía `IsLocked = true` de nuevo — sin registro de auditoría, porque ese
camino no audita el bloqueo. El usuario veía la app desaparecer y tenía que desbloquear otra vez.

**Corrección.** La gracia se comprueba **en cada iteración** del bucle y una vez más antes de tocar
el estado. Si el usuario desbloquea, la tarea se abandona y lo deja registrado.

> Prueba: *"An in-flight relaunch lock gives up when the user unlocks"*.

### H10 — La pestaña vacía que aparecía al desbloquear 🟠 medio

**Cómo se descubrió.** Reportado como *"crea 1 pestaña cuando lo desbloqueas"*.

**Causa.** No se creaba al desbloquear: se creaba **durante** el bloqueo. El log lo sitúa tres
segundos después de bloquear, cuando el usuario pulsó el icono de Chrome. Chrome no arranca una
instancia nueva — reenvía la orden a la que ya corre, que abre una ventana en blanco. AppLock la
ocultaba de inmediato, así que nadie la veía… hasta el desbloqueo, cuando se restauraba junto con las
demás y aparecía como una pestaña suelta.

**Corrección.** Las ventanas nacidas después del bloqueo se marcan (`CreatedWhileLocked`) y, al
desbloquear, se cierran con `WM_CLOSE` en lugar de revelarse. Es seguro por construcción: una ventana
creada durante el bloqueo estuvo oculta todo el tiempo, así que nadie pudo escribir nada en ella.
Detalles que hacen que el fallo sea benigno:

- Se **restaura primero y se cierra después**: si la aplicación ignora el `WM_CLOSE`, la ventana
  queda visible en vez de quedarse atrapada invisible.
- El mensaje se **postea, no se envía**: una aplicación colgada no puede bloquear el desbloqueo.
- Cada cierre se anota en la auditoría como `WindowDiscarded`; nunca es silencioso.
- Hay interruptor en **Configuración → Pantalla de bloqueo** para desactivarlo.

El overlay (H7) ataca la causa —que el usuario crea la app cerrada—, y esto limpia el residuo cuando
aun así ocurre.

> Pruebas: *"A window opened while locked is discarded on unlock"*, *"Windows that predate the lock
> are never discarded"* y *"Discarding can be turned off"*.

### H8 — Con el guardián activado, AppLock no se podía cerrar 🔴 grave (detectado en uso real)

**Cómo se descubrió.** El usuario eligió Salir, introdujo el PIN, y AppLock volvió. Lo intentó dos
veces. En el log:

```
14:32:27.425  PinAccepted
14:32:27.437  ServiceStopped: user requested exit        <- salida limpia señalizada
14:32:27.588  Guardian: Parent terminated unexpectedly.  <- el guardián no vio la señal
14:32:27.596  Guardian: AppLock restarted (pid 16340).
```

**Causa.** La señal de "salida deliberada" era un evento con nombre creado por el proceso principal.
Un objeto del kernel con nombre **se destruye al cerrarse su último handle**, y el guardián sólo lo
abría con `TryOpenExisting` **después** de que el padre hubiera muerto — momento en el que el objeto
ya no existía. Resultado: toda salida limpia se leía como una caída, y el vigilante relanzaba la
aplicación. Con el vigilante activado, *salir era imposible*.

Es el peor de los fallos encontrados: convierte una medida de hardening en una trampa para el
usuario legítimo, que es justo lo contrario de lo que debe hacer.

**Corrección.** La señal se encapsula en `CleanExitSignal`, y el guardián **abre y retiene su propio
handle antes de esperar**, de modo que el objeto sobrevive a la muerte del padre y su estado sigue
siendo legible. Además el padre hace `Reset()` al lanzar el vigilante, para que una señal residual de
una generación anterior no pueda suprimir un reinicio legítimo, y `App.OnExit` también señaliza —
`OnExit` sólo se ejecuta cuando el bucle de mensajes termina de forma ordenada, nunca ante un
`TerminateProcess`, así que cerrar sesión en Windows deja de provocar un relanzamiento mientras que
"Finalizar tarea" sigue disparándolo.

> Pruebas: *"A clean exit is still visible after the app process is gone"*, y su contraparte
> *"The flag evaporates when nobody holds it (the original defect)"*, que documenta la causa.

### H7 — La ventana oculta parecía cerrada 🟠 medio

Segundo síntoma del mismo informe: *"abre una nueva pestaña vacía porque pareciera que la app
estuviera cerrada"*. No es un fallo de código sino de diseño: al no haber ninguna señal de que la
aplicación seguía viva pero bloqueada, el usuario pulsaba su icono, el navegador creaba una ventana
nueva dentro de la instancia oculta, y el ciclo se repetía.

**Corrección.** El indicador permanente de aplicaciones bloqueadas
(ver [03-ui-ux.md](03-ui-ux.md#34-bis-indicador-de-aplicaciones-bloqueadas-overlay)). Elimina la
ambigüedad en el origen en lugar de mitigar sus consecuencias.

### H2 — `EnforceNow` no comprobaba lo que ya tenía oculto 🟠 medio

**Cómo se descubrió.** Vector *"suspender y reanudar"*. `EnforceNow()` sólo llamaba a `ConcealApp`,
que **salta las ventanas que ya están en el registro**. Si al despertar DWM había perdido el cloak o
la aplicación se había re-mostrado sola, `EnforceNow` no hacía nada en absoluto: veía el handle en
su diccionario y asumía que seguía oculto.

**Corrección.** `EnforceNow` ahora verifica cada memento con `IsStillConcealed` y reimpone los que
estén expuestos, *antes* de buscar ventanas nuevas.

> Prueba: *"EnforceNow re-imposes concealment on windows exposed while asleep"*.

### H3 — "Bloquear al iniciar la aplicación" tenía hasta 2 s de exposición 🟡 leve

**Cómo se descubrió.** Vector *"abrir directamente el ejecutable"* con `LockOnAppLaunch` activado.
Ese ajuste sólo se aplicaba desde `OnProcessStarted`, es decir, desde el sondeo de procesos de 2
segundos. El hook de ventanas, que es instantáneo, hacía `return` porque la app todavía no estaba
marcada como bloqueada.

**Corrección.** `OnWindowEvent` ahora también atiende a aplicaciones protegidas **no** bloqueadas: si
`LockOnAppLaunch` está activo, dispara el bloqueo al ver la primera ventana. La exposición baja de
"hasta 2 s" a "el tiempo de pintar un frame".

### H4 — Activar el vigilante en Ajustes no hacía nada hasta reiniciar 🟡 leve

**Cómo se descubrió.** Leyendo `App.StartApplication`: el guardián sólo se lanzaba en el arranque,
comprobando el ajuste una única vez. Marcar la casilla en Configuración dejaba al usuario **creyendo
que estaba protegido cuando no lo estaba** — que es peor que no ofrecer la opción.

**Corrección.** La activación se movió a `ApplySettings`, que se re-ejecuta con cada cambio de
configuración.

---

### H11 — El tema claro no se aplicaba a nada 🟡 leve

**Síntoma.** Elegir "Claro" en Configuración no cambiaba un solo píxel. Sin error, sin excepción,
sin nada en el registro.

**Causa.** `ThemeService` recorría los pinceles del diccionario de recursos y les asignaba el color
nuevo. WPF **congela** los `Freezable` declarados en un `ResourceDictionary` compilado; asignar
`Color` sobre un pincel congelado no lanza, simplemente no hace nada. El código parecía correcto en
la revisión y era inerte en ejecución.

**Corrección.** Las 123 referencias a color pasaron de `StaticResource` a `DynamicResource`, y el
servicio ahora **sustituye el objeto** pincel en `Application.Resources` en lugar de mutarlo,
conservando la opacidad de cada uno. Verificado midiendo píxeles de una captura real, no a ojo.

**Lección.** Un `set` que no lanza no es un `set` que funciona. Con `Freezable` conviene comprobar
`IsFrozen` antes de dar por hecho que una asignación tuvo efecto.

### H12 — La hoja emergente se veía en punta 🟡 leve (detectado en uso real)

**Síntoma.** El usuario informó de que en el selector "se llega a ver una curva pero la ventana en
sí tiene puntas".

**Causa.** No era el `CornerRadius`. Con `AllowsTransparency="True"` la ventana recorta cuanto pinta
a su propio rectángulo, y el `DropShadowEffect` quedaba cortado en escuadra justo por fuera de la
curva: la esquina redonda estaba bien dibujada y encima de ella se pintaba un ángulo recto de sombra.

**Corrección.** `Margin="22"` en el borde raíz, para que la sombra se difumine dentro de la ventana.
Lleva comentario en el XAML: parece decoración y es estructural.

**Lección.** Un fallo visual descrito como "la esquina está mal" no siempre está en la esquina.

### H13 — El campo de atajos no se podía editar 🟠 medio (detectado en uso real)

**Síntoma.** "Cuando hago clic dentro del campo de las 2 combinaciones no me deja editarlo."

**Diagnóstico.** El control, aislado en un banco de pruebas con un clic y una pulsación sintéticos,
funcionaba perfectamente: recibía el foco y grababa la combinación. El fallo estaba en el contexto.

**Causa.** `RegisterHotKey` **se queda la combinación a nivel de sistema**: cuando una combinación
está registrada, Windows la entrega como `WM_HOTKEY` a la ventana receptora y no se la ofrece a
nadie más. Es decir, el campo nunca podía recibir la tecla que el usuario iba a pulsar de forma más
natural — la que AppLock ya tenía asignada — porque el propio atajo se la comía. Pulsar Ctrl+Alt+.
sobre el campo no editaba nada: abría el selector de desbloqueo.

**Corrección.** `HotKeyService` gana `SuspendAll()` / `ResumeAll()`, y el campo avisa por evento
cuando empieza y termina de escuchar. Mientras se graba, AppLock no posee ningún atajo; al salir del
campo los vuelve a reclamar, y si otro programa se hizo con alguno en ese hueco se informa en vez de
fingir que sigue puesto. También se libera al cerrar la ventana con el campo aún enfocado, que si no
dejaría los atajos suspendidos el resto de la sesión.

**Verificación.** `--ui-hotkey --with-service` levanta el servicio real, le hace registrar
Ctrl+Alt+K, hace clic de verdad sobre el campo, teclea Ctrl+Alt+K y comprueba tres cosas: que el
campo tiene el foco, que la combinación cambió, y que al salir del campo el atajo vuelve a estar
registrado. Sin el arreglo, la misma prueba falla.

**Lección.** Un control que funciona aislado y falla integrado no tiene por qué tener el fallo
dentro. Aquí lo tenía el sistema operativo, cumpliendo exactamente lo que se le había pedido.

### H14 — Iconos muertos acumulados en la bandeja 🟠 medio (detectado en uso real)

**Síntoma.** "En la barra de tareas se colocan múltiples símbolos que cuando le paso por encima el
ratón se eliminan."

**Causa.** Un icono de la bandeja lo retira el proceso que lo puso, con `Shell_NotifyIcon(NIM_DELETE)`.
Un proceso **matado** nunca llega a hacerlo, y Windows deja el icono muerto ahí hasta que el puntero
pasa por encima: entonces el shell pregunta a la ventana dueña, no contesta nadie, y lo barre. Que
desaparezcan al pasar el ratón es la firma exacta de este problema.

AppLock ya retira el suyo al salir (`OnExit` → `TrayService.Dispose`), y una sola instancia puede
existir a la vez (mutex), así que no eran iconos vivos: eran cadáveres. Los produjo el propio banco
de pruebas de interfaz, que terminaba cada ejecución con `Kill(entireProcessTree: true)`.

**Corrección.** Un evento con nombre —`Local\AppLock.Quit.v1`— permite a otro proceso pedir a
AppLock que salga como si se hubiera usado "Salir" del menú de la bandeja, y esperar a que
efectivamente termine. El banco de pruebas lo usa ahora y sólo mata el proceso si ignora la
petición, avisando por consola de que eso dejará un icono muerto.

**Residual, y hay que decirlo:** matar AppLock desde el Administrador de tareas seguirá dejando un
icono fantasma hasta que se pase el ratón por encima. No hay API en Windows para retirar el icono de
un proceso que ya no existe; sólo el shell puede hacerlo y sólo cuando lo comprueba.

### H15 — El color de estado se quedaba en el tema anterior 🟡 leve

**Síntoma.** No llegó a verse porque los dos temas usaban el mismo color para los estados. Apareció
al introducir la paleta pastel, que sí los diferencia.

**Causa.** Los modelos de vista devolvían un `Brush` resuelto del diccionario de recursos. Cambiar
de tema **sustituye los objetos** pincel, así que un pincel ya entregado se quedaba con el color del
tema anterior hasta que algo volviera a notificar la propiedad.

**Corrección.** El modelo de vista ahora publica el estado (`"locked"`, `"safe"`, `"off"`) y la
vista elige el pincel con `DataTrigger` y `DynamicResource`. El color deja de ser un dato del modelo
y vuelve a ser una decisión de la capa que sabe de temas.

### H16 — Un atajo recién configurado dejaba de funcionar 🔴 grave (detectado en uso real)

**Síntoma.** Después de arreglar H13 el campo ya aceptaba la combinación, pero el atajo guardado no
hacía nada.

**Causa.** El arreglo de H13 suelta los atajos mientras el campo escucha. El modelo de vista, en
cambio, guarda el ajuste **en el momento en que se teclea**, y guardar dispara `Apply`, que
registraba la combinación al instante — en plena captura. Al salir del campo, `ResumeAll` intentaba
registrarla por segunda vez sobre el mismo identificador, Windows devolvía
`ERROR_HOTKEY_ALREADY_REGISTERED`, y el servicio la descartaba. El ajuste quedaba guardado y el
atajo no existía.

**Corrección.** `Apply` respeta la suspensión: mientras se está capturando anota la combinación y
aplaza el registro; `ResumeAll` la reclama al salir. Un solo registro, en el único momento correcto.

**Verificación.** El banco `--ui-hotkey --with-service` reproduce la secuencia completa —enfocar,
guardar, salir— y comprueba que después el atajo está registrado y sin error. Con el código
anterior, esa prueba falla.

### H17 — La hoja emergente se disolvía en lo que tuviera detrás 🟠 medio (detectado en uso real)

**Síntoma.** "El diseño es comido por los bordes de la ventana."

**Causa.** La hoja se pintaba con el color de **página**, que es exactamente el color de la ventana
principal sobre la que aparece. Las esquinas redondeadas y la sombra estaban ahí —se comprueba
ampliando la captura— pero no había ningún salto de tono entre la hoja y el fondo, así que el borde
no se leía y el contenido parecía llegar hasta el filo de la ventana.

**Corrección.** Una superficie que flota va un escalón por encima de la página: la hoja usa ahora el
color de **superficie**, más un filete de 1 px y una sombra más marcada. De paso desaparece la
tarjeta interior de la lista, que era una superficie sobre otra superficie.

**Lección.** "No se ve el borde" y "no hay borde" se parecen mucho en una captura. Medir antes de
tocar la geometría ahorró rehacer un radio que estaba bien.

### H18 — Las hojas no entraban ni salían 🟡 leve (detectado en uso real)

**Causa.** La animación estaba escrita en `Window.Triggers` con `SourceName="Card"`. `SourceName`
sólo elige **qué elemento dispara** el trigger; el destino por defecto del storyboard sigue siendo el
elemento dueño de la colección, es decir la ventana. La escala y el desplazamiento apuntaban a un
`RenderTransform` que la ventana no tiene y no hacían nada.

**Corrección.** El trigger vive ahora en `Border.Triggers` de la propia tarjeta, así que el destino
por defecto es la tarjeta. La salida también anima la tarjeta —encoge y se desvanece— en vez de
apagar la ventana de golpe.

### H19 — El overlay daba saltos al tocar cualquier ajuste 🟡 leve (detectado en uso real)

**Síntoma.** "El botón restablecer de ambos hace que el overlay haga cosas como moverse."

**Causa.** Dos, sumadas. El refresco reconstruía la colección de burbujas entera en cada cambio de
configuración, lo que destruye los contenedores y **vuelve a lanzar la animación de entrada**; y
además reclamaba el `Topmost` y reposicionaba la ventana cada vez. Pulsar "Restablecer" junto a un
atajo no tiene nada que ver con lo que está bloqueado, pero disparaba las dos cosas.

**Corrección.** El refresco compara el conjunto entrante con el que ya hay y, si es el mismo, no
toca nada. El `Topmost` y el reposicionamiento quedan reservados para cuando el contenido cambia de
verdad.

### H20 — Cerrar Configuración parecía minimizar el programa 🟡 leve

**Síntoma.** Informado por el usuario. **No se ha reproducido** con el sondeo automático, que abre
Configuración con clic y PIN reales, la cierra por su aspa y comprueba el estado de la ventana
principal: sale sin minimizar, visible y en primer plano.

**Causa probable.** H19: durante una sesión de ajustes cada cambio hacía al overlay reclamar el
`Topmost`, y una ventana ajena robando la cima del orden Z empuja la principal hacia atrás. Con H19
corregido, esa presión desaparece.

**Corrección adicional.** Al cerrarse la ventana de configuración, si la principal estaba en
pantalla se la restaura y se la activa explícitamente. Es una garantía barata para un camino que no
se ha podido reproducir; si la ventana se abrió desde la bandeja y no había ventana principal, no se
hace nada, porque entonces no hay nada a lo que volver.

### H21 — El ScrollViewer le robaba el foco al campo de atajos 🔴 grave (detectado en uso real)

**Síntoma.** Tercera vez que el usuario informa de que no puede configurar los atajos, después de dos
arreglos que en las pruebas pasaban.

**Por qué no lo cogieron las pruebas.** Las dos veces anteriores lo comprobé contra el control
aislado en una ventana de prueba, donde funcionaba. En Configuración el campo vive dentro de un
`ScrollViewer`, y eso lo cambia todo: WPF hace que un `ScrollViewer` se enfoque a sí mismo cuando un
clic le llega sin consumir. El clic enfocaba el campo y, un instante después, al seguir burbujeando,
el `ScrollViewer` se quedaba el foco. El campo parecía ignorar el clic.

Se comprobó preguntando al sistema —no al código— dónde acababa el foco:
`AutomationElement.FocusedElement` devolvía `ControlType.Pane, class ScrollViewer`.

**Corrección.** El control consume el evento cuando logra enfocarse, así que el `ScrollViewer` ya no
lo ve.

**Verificación.** El sondeo `--ui-settings` abre Configuración con clic y PIN reales, localiza el
campo por el árbol de accesibilidad, hace clic donde está de verdad y teclea una combinación:
`Ctrl + Alt + .` → *esperando una combinación* → `Ctrl + Alt + J`.

**Lección, y es la importante:** un control probado fuera de su contexto está probado a medias. El
banco aislado daba luz verde mientras el producto estaba roto, tres veces seguidas.

### H22 — Dos fallos que salieron al poder probarlo de verdad 🟡 leve

Al automatizar la ventana real aparecieron dos cosas que nadie había visto:

- **El campo no existía para la accesibilidad.** `HotKeyBox` hereda de `Control`, que no crea par de
  automatización, así que su `AutomationProperties.Name` no llegaba a ninguna parte: ni lector de
  pantalla ni automatización podían verlo. Ahora tiene par propio y **anuncia su valor**
  ("Combinación de teclas: Ctrl + Alt + ."), no sólo su existencia.
- **El campo se tragaba el tabulador.** Consumía todas las teclas, así que sólo se podía salir de él
  con el ratón, y respondía al Tab con "Añada Ctrl, Alt o Mayús" — que se lee como si rechazara la
  combinación recién grabada. El Tab pertenece al formulario, no al campo.

### H23 — La fila elegida del selector salía mordida por los lados 🟡 leve (detectado en uso real)

**Causa.** La fila seleccionada crecía un 1,5 % por la animación. Una fila más ancha que la lista que
la contiene se recorta en escuadra contra el borde del área visible, y lo que se recorta son
justamente sus esquinas redondeadas.

**Corrección.** La selección se marca con relleno y contorno, que no cambian el tamaño de nadie. La
animación pasa a ser una entrada de opacidad.

### H24 — Equivocarse de atajo dejaba al usuario atrapado 🟠 medio (detectado en uso real)

**Síntoma.** "Cuando me confundo de comando y quiero desbloquear en vez de bloquear, la ventana
emergente no me deja hacer la otra acción."

**Causa.** Dos, una por sentido:

- Con la pregunta "¿desea añadirla?" en pantalla, el selector no podía abrirse. La hoja es **modal**
  (`ShowDialog`), así que WPF deshabilita el resto de ventanas de la aplicación: aunque el atajo
  llegara, la ventana que abría no se podía usar.
- Con el selector abierto, `LockForegroundApplication` se rendía por su propia guarda
  (`if (_confirmOpen) return`), pensada para no apilar hojas.

En los dos casos el segundo atajo no hacía nada y la única salida era el ratón — que es justo lo que
se estaba evitando al usar un atajo.

**Corrección.** Un atajo distinto **sustituye** al popup en vez de chocar con él: el selector y la
hoja de confirmación se retiran sin animación y la acción nueva ocurre a continuación. Pulsar dos
veces el mismo atajo sigue sin hacer nada, porque la pregunta en pantalla ya es esa pregunta.

La pantalla de PIN y las de bloqueo quedan fuera a propósito: están a mitad de una transacción y una
tecla suelta no debe cancelarlas.

**El detalle que costó.** La primera versión lanzaba la acción de reemplazo con
`Dispatcher.BeginInvoke`, y **fallaba una de cada dos veces**: el atajo pulsado sobre una hoja modal
se entrega dentro del bucle de mensajes de esa hoja, y lo que se encola desde ahí —a cualquier
prioridad— puede ser recogido por ese mismo bucle antes de que se entere de que debe terminar. La
acción se ejecutaba con el diálogo todavía técnicamente modal y la ventana nueva nacía inutilizable.
Ahora la continuación se entrega al `finally` de `ShowSheet`, que corre cuando `ShowDialog` ya ha
retornado de verdad.

**Verificación.** `--ui-swap` pone delante una ventana que no está en la lista, pulsa el atajo
equivocado, comprueba que aparece la pregunta, pulsa el otro y comprueba que el selector la
sustituye — y luego lo mismo al revés. Tres ejecuciones seguidas, ambos sentidos.

### H25 — Los atajos globales no se registraban 🔴 grave

**Síntoma.** Ninguno. Los cuatro atajos simplemente no existían, y lo único que lo decía era una
línea en el registro que nadie miraba:

```
HotKey | UnlockPicker: could not register Ctrl + Alt + .: Windows rechazó la combinación (error 1408)
```

**Causa.** `RegisterHotKey` sólo acepta un identificador de ventana **del hilo que la creó**; desde
cualquier otro falla con `ERROR_WINDOW_OF_OTHER_THREAD` (1408). El servicio creaba su ventana
receptora perezosamente, en el primer hilo que pidiera registrar algo. Y guardar cualquier cosa en
la configuración lanza `Changed`, cuyo manejador vuelve a aplicar los atajos — desde el hilo que
guardó. Persistir una ventana oculta al arrancar bastaba para crear la ventana receptora en un hilo
de trabajo y dejar **todos** los atajos del producto sin registrar, en silencio.

**Corrección.** El servicio captura el `Dispatcher` de la interfaz al construirse y marshala hacia
él todo lo que toque `RegisterHotKey`, venga de donde venga la llamada.

**Lección, y va con la anterior:** esto llevaba ahí desde que los atajos existen, y sobrevivió a
tres rondas de correcciones sobre el campo de configuración porque yo estaba probando el campo, no
el registro. Apareció leyendo el registro de un banco de pruebas que investigaba **otra cosa**.
Merece la pena que un fallo silencioso deje rastro escrito.

### H26 — Una app bloqueada seguía pudiendo abrir ventanas 🟠 medio (detectado en uso real)

**Síntoma.** "Si Chrome está bloqueado y le doy a su icono, abre una pestaña nueva (bloqueada, claro)
pero eso no puede pasar."

**Causa.** Ocultar no es impedir. AppLock veía aparecer la ventana y la escondía en el acto —nadie
la veía— pero el lanzamiento había ocurrido: quedaba una ventana vacía esperando al desbloqueo.

**Corrección.** Con el ajuste **Impedir que una app bloqueada abra ventanas nuevas** (activado por
defecto), una ventana nacida bajo bloqueo se oculta primero —para que no parpadee— y se cierra a
continuación. Sólo esa ventana, nunca el proceso: lo que ya estuviera sonando sigue sonando. Si la
aplicación se niega a cerrarla, se queda oculta como antes, que es el fallo seguro.

**Lo que costó acertar.** Hay **dos** caminos por los que una ventana llega a ocultarse —el gancho
de eventos y el barrido periódico— y a menudo gana el barrido, de modo que cuando el gancho recibe
el aviso la ventana ya le consta. Enganchar sólo el gancho no servía de nada. El barrido, en cambio,
no puede distinguir por sí mismo una ventana nueva de una que ya estaba, así que hay dos reglas: la
tarea de relanzamiento sabe con certeza que su proceso nació después del bloqueo y cierra sin
preguntar; el barrido periódico espera a que el bloqueo lleve 2,5 s asentado, para no confundir con
intrusas las ventanas del propio usuario ni las que hay al arrancar con bloqueos restaurados.

**Verificación.** `--ui-relaunch` deja una aplicación corriendo, la bloquea, la vuelve a lanzar y
comprueba tres cosas: ninguna ventana visible, **ningún proceso de más** —la prueba discriminante,
porque "nada visible" ya era cierto antes de esto— y el proceso original intacto.

### H27 — Dejar el equipo no bloqueaba nada 🟠 medio

**Síntoma.** Cerrar sesión, apagar, reiniciar o suspender dejaba las aplicaciones tal como estaban.
Había ajustes para Win+L y para la reanudación, pero nada escuchaba el momento de **irse**.

**Corrección.** El monitor de sesión escucha ahora `SessionEnding` (cierre de sesión, apagado,
reinicio) y `PowerModes.Suspend` (suspender e hibernar, que Windows no distingue aquí). El cierre de
sesión llega además por `SessionSwitch`; se atienden los dos porque el orden entre ellos no está
garantizado y bloquear dos veces no cuesta nada, perderlo sí.

**Lo que hubo que pensar dos veces: esperar.** Estos manejadores corren con el tiempo prestado —
Windows concede unos segundos y luego deja de preguntar. Un bloqueo *lanzado* con `_ = LockAllAsync(...)`
cuando el proceso está a punto de congelarse deja el estado diciendo "desbloqueado", que es la
respuesta equivocada para encontrarse al volver. Así que se espera, con un límite de 4 s; si se
agota, queda anotado en el registro en vez de retrasar el apagado en silencio.

Esperar sólo es seguro porque `LockManager` no depende del hilo de interfaz. Sí lo dependía algo en
el camino: guardar dispara `Changed`, que reaplica los atajos, y **eso** sí necesita el hilo de
interfaz — que durante el cierre de sesión se está desmontando. Cuatro atajos por dos segundos de
espera se habrían comido el presupuesto entero. Mientras se abandona la máquina, la reaplicación de
ajustes se suprime.

**Verificación.** Apagar el equipo de un usuario para probarlo no es aceptable, así que `--ui-session`
envía a AppLock el `WM_QUERYENDSESSION` que envía Windows, directo a la ventana oculta que lo
escucha: mismo manejador, mismo camino, sin tocar la sesión. Antes: 1 ventana visible, sin bloquear.
Después: 0 visibles, marcado como bloqueado **en disco**, y la aplicación viva.

Apagado, reinicio, suspensión e hibernación reales siguen siendo pruebas manuales (bloque Q).

### H28 — El PIN no abría la aplicación 🔴 grave (detectado en uso real)

**Síntoma.** "Cuando le doy al acceso directo para abrir una aplicación bloqueada, perfecto, no crea
otra pestaña nueva; pero cuando introduzco el PIN esta aplicación no abre."

**Causa.** Consecuencia directa de H26, y previsible en retrospectiva. Rechazar el lanzamiento
funciona, pero si la aplicación **no estaba corriendo** no queda ninguna ventana oculta que
restaurar: el desbloqueo devolvía a la pantalla un conjunto vacío. El usuario pagaba un PIN por
nada.

**Corrección.** Rechazar el lanzamiento era media respuesta. AppLock anota ahora que alguien
intentaba abrir la aplicación y, si al desbloquear no hay nada que devolver, la abre. Sólo en ese
caso: si reaparecen ventanas, el usuario ya tiene lo que pidió, y un desbloqueo ordinario nunca
resucita algo que se cerró a propósito. La nota caduca a los 10 minutos.

La aplicación recién abierta recibe **25 s** de margen antes de que "bloquear al iniciarse" pueda
volver a esconderla. Los 3 s habituales no bastan: un navegador tarda más en pintar su primera
ventana, y se habría ocultado justo aquello por lo que se acababa de pagar un PIN.

### H29 — La pantalla del PIN no recibía el teclado 🟠 medio (detectado en uso real)

**Síntoma.** "La pantalla del PIN no está seleccionada automáticamente; tengo que hacer clic sobre
ella para poder escribir el código."

**Causa.** Windows **niega el primer plano** a un proceso que no está en primer plano, para que un
programa no pueda robar lo que alguien está tecleando. AppLock es siempre el proceso de fondo: vive
en la bandeja. `Activate()` devolvía false y no decía nada; la ventana aparecía y las teclas se iban
a otra parte.

**Corrección.** El mecanismo documentado para esto: `AttachThreadInput` durante el instante que dura
la llamada. Mientras dos hilos comparten cola de entrada comparten también derechos de primer plano,
así que la llamada se permite. Es lo que hace el propio shell de Windows, no un truco contra la
regla — y AppLock sólo lo hace en respuesta a que el usuario haya tocado una aplicación bloqueada.

**Verificación de los dos.** `--ui-launch` recorre el trayecto entero sin tocar el ratón: pulsa el
acceso directo de una aplicación bloqueada que no está corriendo, comprueba que no se abre nada, que
aparece la pantalla del PIN, que **el teclado ya está en ella**, teclea el PIN con pulsaciones
reales y comprueba que la aplicación aparece.

Comprobado además que la prueba discrimina: revirtiendo sólo el arreglo del foco, informa
literalmente de "el teclado está en otro sitio, el usuario tendría que hacer clic" — el síntoma que
describió el usuario.

### H30 — El vigilante moría en el mismo clic que AppLock 🔴 grave (detectado en uso real)

**Síntoma.** "Si cierras por el administrador de tareas, la app no sigue bloqueando el programa."

**Causa.** El vigilante se lanzaba como proceso **hijo**, y "Finalizar tarea" termina el árbol
entero. El guardia moría junto a lo que guardaba, de modo que protegía exactamente del único caso
para el que existe: ninguno. Con los dos procesos muertos, nada re-ocultaba nada y la ventana
protegida se podía traer de vuelta.

**Cómo se comprobó.** Un banco (`--ui-kill`) que bloquea una aplicación, mata AppLock como lo hace
el administrador de tareas, **intenta revelar la ventana** —que es lo que haría cualquiera a
continuación— y mide si vuelve a ocultarse.

Distinguir las dos formas de matarlo fue lo que destapó el fallo. Terminando sólo el proceso
principal, el vigilante sobrevivía y todo funcionaba; terminando el árbol, nada. La primera prueba
que escribí mataba el árbol *y* daba por bueno el resultado porque miraba lo que no era.

**Corrección.** El vigilante se crea fuera del árbol de AppLock, colgado del explorador, con el
atributo `PROC_THREAD_ATTRIBUTE_PARENT_PROCESS` de `CreateProcess` — el mecanismo documentado para
esto, no un truco. Quien recorra los descendientes de AppLock ya no lo encuentra. Si por lo que sea
no se puede crear así, se cae al comportamiento anterior y **queda anotado como aviso en el
registro**: peor es que la aplicación renuncie en silencio a protegerse.

**Resultado medido.** Con el árbol terminado: el vigilante sobrevive, AppLock vuelve, y la ventana
no llega a estar visible ni una décima de segundo. Y al revés, salir con orden desde la bandeja no
deja ningún proceso colgado.

**Lo que sigue siendo cierto.** El vigilante es un proceso normal y visible llamado `AppLock.exe`.
Quien sepa lo que hace puede terminarlo también, y entonces la protección se acaba. Eso no es un
descuido: es lo que dice `docs/05-seguridad-limitaciones.md`, y lo que cambia aquí es que ahora hace
falta *saberlo*, en vez de conseguirlo por accidente con un clic.

### H31 — Salir desde la bandeja reventaba 🔴 grave (detectado en uso real)

**Síntoma.** Un diálogo de Microsoft .NET: *"Value cannot be null. (Parameter 'window')"*, y AppLock
sin cerrarse.

**Causa.** `MessageBox.Show(propietaria, ...)` con la ventana principal como propietaria. Desde la
bandeja no hay ventana principal, `ResolveOwner()` devuelve null y
`Application.Current.MainWindow` también; `MessageBox` construye un `WindowInteropHelper` a partir
de ese null y ahí salta. Reproducido en aislado antes de tocar nada, y el mensaje coincide palabra
por palabra.

Lo que lo hacía inevitable: la confirmación de salida se pide **siempre** desde la bandeja. De todos
los diálogos del producto, el único garantizado a encontrarse sin propietaria era ése.

**Corrección.** Usar la hoja del propio producto, que no necesita propietaria — y que existe
precisamente porque un `MessageBox` ignora el tema. `Confirm` e `Inform` eran los dos últimos sitios
que seguían llamando al diálogo del sistema.

### H32 — El fallo anterior no dejó rastro en el registro 🟠 medio

Al buscar la excepción en el registro no había **nada**, y eso era una segunda avería.

El icono de bandeja es un `NotifyIcon` de WinForms y sus manejadores corren bajo el bucle de
mensajes de WinForms, no bajo el de WPF. `DispatcherUnhandledException` nunca los ve: WinForms
captura primero y muestra su propio diálogo crudo. Un fallo en cualquier opción del menú de la
bandeja era invisible para el registro.

Ahora `Application.ThreadException` se registra y se le cuenta al usuario con las palabras del
producto. Merece la pena separarlo del fallo que lo destapó: uno era un diálogo mal construido, el
otro un agujero en el diagnóstico, y el segundo habría escondido al siguiente.

**Verificación.** `--ui-tray-exit` muestra la hoja **sin propietaria**, la responde por
accesibilidad y comprueba que devuelve "sí". La prueba comprueba además que el camino antiguo
*sigue* fallando igual: si `MessageBox` dejara de lanzar, avisa en vez de dar un aprobado vacío.

Pulsar el elemento real del menú de la bandeja no está automatizado, y es una decisión: automatizar
el desplegable del área de notificación significa automatizar el shell de Windows, más frágil que lo
que se quiere probar. Queda como comprobación manual en el plan de pruebas.

## 8.2 Vectores revisados que ya estaban bien

| Vector | Verificación |
|---|---|
| "Cambiar a" del Administrador de tareas | Cubierto por `EVENT_SYSTEM_FOREGROUND`. **Probado contra una ventana real** en la suite de integración |
| Ventana nueva de una app bloqueada (diálogo, popup) | `EVENT_OBJECT_CREATE` la oculta al aparecer |
| Descloakear con otra herramienta | `EVENT_OBJECT_UNCLOAKED` la reimpone |
| Restaurar desde la barra de tareas | `EVENT_SYSTEM_MINIMIZEEND`, aunque el botón ya no existe |
| Tormenta de eventos | Limitador por handle de 80 ms, con purga de entradas antiguas |
| Segunda instancia de AppLock | Mutex nombrado; la segunda activa a la primera y sale |
| PID reciclado | `_pidToApp` se limpia en `ProcessStopped` y ante cualquier cambio de configuración |
| Excepción dentro del callback del hook | Capturada: una excepción escapando a código no gestionado tumbaría el proceso |
| Reinicio del bucle de respawn del guardián | Contador **en fichero**, no en memoria: cada guardián es un proceso nuevo, un contador en memoria nunca se dispararía |

---

## 8.3 Decisiones de hardening rechazadas a propósito

| Idea | Por qué NO |
|---|---|
| `RtlSetProcessIsCritical` | Matar AppLock provocaría un pantallazo azul. Convertir un bloqueador de aplicaciones en causa de BSOD es inaceptable |
| Deshabilitar el Administrador de tareas (`DisableTaskMgr`) | Afecta a todo el sistema, requiere administrador y deja el equipo en peor estado si AppLock falla |
| Hook global de teclado para capturar Alt+Tab / Ctrl+Esc | Un keylogger de facto. Enorme superficie de ataque, señalado por antivirus, y se salta con `SendInput` de todos modos |
| Inyección de DLL en las apps protegidas | Rompería el sandbox de Chromium, se detecta como malware, y multiplica los modos de fallo |
| Ocultar el proceso de AppLock de la lista de procesos | Técnica de rootkit. No |
| Cifrar el contenido de las apps protegidas | Fuera de alcance: AppLock oculta ventanas, no gestiona datos ajenos |
| `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` | Resuelve el anti-screenshot, no el bloqueo. Añadible como extra futuro, no como hardening del bloqueo |

El criterio en todos los casos: **una medida que degrade la estabilidad del sistema, o que exija
técnicas indistinguibles del malware, no es aceptable en un producto cuyo objetivo declarado es
"evitar que otra persona use temporalmente mi ordenador".**

---

## 8.4 Riesgos residuales aceptados

1. **Administrador local.** Puede terminar AppLock y el guardián, borrar la clave `Run` y restaurar
   las ventanas con cualquier utilidad de terceros. Documentado en
   [05-seguridad-limitaciones.md](05-seguridad-limitaciones.md).
2. **Sustitución del binario.** El guardián relanza `AppPaths.ExecutablePath`; quien pueda escribir
   ahí controla lo que se ejecuta. Instalar en `Program Files` lo mitiga (exige administrador).
3. **PIN de 4 dígitos.** Espacio de 10 000. La defensa real es DPAPI, no el PIN. Un PIN más largo
   sería más seguro, pero el encargo especifica cuatro dígitos y la usabilidad es parte del
   requisito.
4. **Sin cifrado en reposo del contenido de las apps.** Para eso está BitLocker.
5. **Ventana de exposición de ~1 frame** al forzar el foco de una ventana bloqueada. Reducirla más
   exigiría un hook en contexto, es decir, inyección — descartada arriba.

---

## 8.5 Mejoras futuras candidatas

Por orden de valor frente a coste:

1. **PIN de longitud configurable (4–8)** conservando 4 como valor por defecto. Barato y multiplica
   el espacio de búsqueda por 10 000 con 8 dígitos.
2. **Windows Hello como alternativa al PIN** (`UserConsentVerifier`). Elimina el problema del PIN
   corto por completo, a cambio de una dependencia de WinRT.
3. **`WDA_EXCLUDEFROMCAPTURE` opcional** sobre las ventanas protegidas incluso desbloqueadas, para
   quien comparte pantalla a menudo.
4. **Servicio de Windows para el vigilante**, con recuperación automática configurada en el SCM.
   Sube bastante el listón frente al actor A2, a cambio de exigir administrador en la instalación.
5. **Exportación firmada del registro de auditoría**, para escenarios donde importe demostrar
   cuándo se accedió a qué.
