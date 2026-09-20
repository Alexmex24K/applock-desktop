# FASE 3 — Diseño de interfaz (UI/UX)

## 3.1 Principios

1. **Una decisión por pantalla.** El usuario objetivo no es técnico.
2. **El botón importante es enorme.** "BLOQUEAR TODO" ocupa el ancho completo y es lo primero que se ve.
3. **Estado siempre visible.** Un indicador arriba responde a "¿estoy protegido?" sin leer nada.
4. **Nada destructivo sin PIN.** Desproteger, salir, cambiar ajustes sensibles → PIN.
5. **Minimalismo monocromo**, con el lenguaje visual de iOS.

## 3.1-bis Sistema de diseño

Un solo tono base —azul pizarra— en los dos temas, con pasteles haciendo el trabajo que antes hacía
solo el brillo:

| Token | Oscuro | Claro | Uso |
|---|---|---|---|
| Fondo | `#151A23` | `#F3F5F9` | La página |
| Superficie | `#1F2732` | `#FFFFFF` | Tarjetas, campos, hojas |
| Relleno | `#33404F` | `#E6EBF3` | Botones secundarios, fila seleccionada |
| Filete | `#3D4B5C` | `#D3DBE7` | Separadores de 1 px |
| Texto secundario | `#A3B4C7` | `#54617A` | Detalles, pistas, estados en calma |
| Texto primario | `#E9EEF5` | `#1D2733` | Texto |
| Acción | `#A8C6E8` | `#3C5B7D` | Botones rellenos, contorno de selección |
| Bloqueada | `#F0C08A` | `#8A5A2B` | El estado "está oculta ahora mismo" |
| Protegida | `#9ED8B8` | `#3F6B57` | El estado "vigilada, visible" |
| Error | `#F0A9A0` | `#9A4436` | PIN incorrecto, bloqueo por intentos |

**Por qué el pastel vive en sitios distintos según el tema.** En oscuro el pastel es el texto: un
ámbar suave sobre pizarra se lee de maravilla. En claro pasa lo contrario — un pastel sobre blanco
se lava y deja de leerse — así que en modo claro el pastel se va al **relleno** de la etiqueta
(`#FAEBD7` para bloqueada, `#E1F0E7` para protegida) y el texto usa el mismo tono llevado a fondo.
Mismo idioma cromático, distinta repartición.

**Serio, no soso.** El color entra por el estado y por la acción, no por la decoración: no hay
degradados, no hay más de un botón relleno por pantalla y los grises siguen siendo la mayoría de la
superficie. Lo que cambia respecto de la versión monocroma es que ahora "bloqueada" y "protegida"
se distinguen por **tono** y no solo por brillo, que es lo que se lee de reojo.

**El contraste está medido, no supuesto.** Una prueba automática recorre las doce combinaciones de
texto sobre fondo de cada tema —incluidas las etiquetas sobre su propio relleno— y falla la
compilación si alguna baja de 4,5:1 (AA). Otra comprueba que bloqueada y protegida no se hayan
convertido en el mismo tono con distinto brillo. Un color bonito que no se lee no llega a compilar.

La paleta clara anterior (`#F4F1EC` y compañía) queda sustituida: era cálida y correcta, pero no
tenía color, que es justo lo que se pidió añadir.

**La consecuencia importante:** al no haber verde/ámbar/rojo, el significado lo carga el **brillo**,
no el tono. Cuanto más claro es un elemento, más te reclama. `Bloqueada` se escribe en `#EDEDED`;
`Protegida` en `#9CA3AF`. Lo mismo en la bandeja: punto claro con algo bloqueado, punto apagado sin
nada bloqueado.

Es una decisión con coste: un semáforo verde/rojo se lee más rápido de reojo que dos grises. Si en
uso resulta insuficiente, basta reintroducir **un** color de acento en `Themes/Theme.xaml` — todo el
resto del sistema cuelga de esos cinco tokens.

**Cómo se cambia de tema en caliente.** El intento evidente —recorrer los pinceles y asignarles otro
`Color`— no funciona: WPF **congela** los `Freezable` declarados en un `ResourceDictionary`
compilado, así que la asignación se ignora en silencio. Por eso las 123 referencias a color del
producto usan `DynamicResource` y `ThemeService` **sustituye los objetos** pincel en
`Application.Resources`, conservando la opacidad original de cada uno (los rellenos translúcidos y
el velo de la pantalla de bloqueo dependen de ella). El resultado repinta todas las ventanas
abiertas sin reiniciar ni recargar. Los tres modos son Oscuro, Claro y Sistema; este último lee
`AppsUseLightTheme` del registro.

Detalles de estilo iOS aplicados:

- Radios amplios: 14 px en tarjetas, 10 px en botones y campos, círculo completo en burbujas.
- **Superficies rellenas sin borde**: una tarjeta se define por su relleno, no por un contorno.
- Filetes de 1 px al 45 % de opacidad en lugar de cajas.
- Pulsar **atenúa** en vez de recolorear (`Opacity` 0.85 / 0.6).
- Un único botón relleno por pantalla; el resto son grises o texto plano.
- Interruptores tipo iOS: pista `#4B5563` apagada, `#EDEDED` encendida con pomo oscuro.
- Tipografía Segoe UI Variable, escala 11,5 / 12 / 13,5 / 14,5 / 19 / 26.

## 3.1-ter Movimiento

Un solo vocabulario, tres duraciones, y una regla: **el movimiento es respuesta, no adorno**.

| Duración | Uso |
|---|---|
| 90 ms | La pulsación. Tiene que ir por delante del dedo |
| 150 ms | Hover, foco, cambio de estado |
| 220 ms | Ventanas y hojas al aparecer, burbujas que nacen |
| 190 ms | Hojas al desvanecerse, con entrada suave |

**Minimizar y maximizar los hace Windows, no nosotros.** La ventana lleva `WS_CAPTION` aunque su
barra de título sea propia, porque Windows sólo anima ventanas que tengan ese estilo y
`WindowStyle="None"` lo quita. Sin él la ventana desaparecía de golpe mientras el resto del
escritorio se deslizaba. No se dibuja ninguna caption: `WindowChrome` cubre el marco entero.

Aquí no hay animación escrita a mano a propósito. Reimplementar el minimizado en WPF significa
pelearse con el gestor de ventanas, ignorar la preferencia de movimiento reducido del sistema y no
parecerse a nada de lo que hay alrededor. Lo correcto era devolverle a Windows lo que necesitaba
para hacer su trabajo.

**Las hojas, en concreto.** La primera versión entraba con rebote (`BackEase`) y subiendo 12 px.
Tenía carácter y era demasiado para un panel que aparece cada vez que pulsas un atajo: se leía como
la hoja *actuando* en vez de la hoja *llegando*. Ahora escala de 98,5 % a 100 %, sube 5 px y sin
rebote; el fundido va por delante, así que el movimiento ocurre cuando la hoja aún es medio
invisible. Al salir se desvanece algo más despacio de lo que entró y casi sin encogerse: una hoja
que desaparece de golpe llama la atención justo en el único momento en que no hay nada que mirar.

| Elemento | Qué hace |
|---|---|
| Botones | Hover: sube al 102,5 % y se atenúa. Pulsado: baja al 96,5 %. Al soltar rebota |
| Interruptores | El pomo **se desliza** 18 px con un rebote corto; antes saltaba de lado |
| Filas de la lista | Se levantan un 0,6 % bajo el puntero. Más que eso y veinte aplicaciones son un trampolín |
| Ventanas | Entran con un fundido de 150 ms |
| Hojas (selector, confirmación) | Fundido + escala 94 %→100 % + subida de 12 px |
| Burbujas del overlay | Nacen al 50 % y rebotan hasta el 100 % |
| Punto de estado | Un golpe único al cambiar de estado |
| Foco de teclado | Contorno de 2 px en color de acción sobre cualquier botón enfocado |

**El latido que no está.** El punto de estado llevaba una respiración continua mientras hubiera algo
bloqueado. Se midió: **0,08 % → 0,96 %** de CPU, permanente, porque una animación que se repite
mantiene la ventana componiendo sin parar. Para un programa que vive todo el día en la bandeja no
compensa, así que el punto marca el cambio y luego se está quieto. El resto de animaciones sólo
existen mientras el usuario está tocando algo, y no cuestan nada en reposo: medido en 0,02–0,10 %.

## 3.2 Mapa de pantallas

```
Primer arranque ──> [Asistente] Crear PIN ──> Confirmar PIN ──> Elegir apps ──> Listo
                                                                                 │
Arranques siguientes ───────────────────────────────────────────────────────────┤
                                                                                 v
                                                                       [Ventana principal]
                                                                        ├─ + Agregar aplicación  ──> [Selector de apps]
                                                                        ├─ BLOQUEAR TODO / SELECCIONADAS
                                                                        ├─ Desbloquear ──> [PIN] ──> desbloquea
                                                                        └─ Configuración ──> [PIN] ──> [Ajustes]
        [Bandeja del sistema] ── menú ── Abrir / Bloquear todo / Desbloquear todo / Ajustes / Salir(PIN)

        Intento de acceso a app bloqueada ──> [Pantalla de bloqueo a pantalla completa]
```

## 3.3 Ventana principal (960 × 640, redimensionable)

```
┌──────────────────────────────────────────────────────────────────────────┐
│  🔒  AppLock Desktop                                        — □ ✕        │
├──────────────────────────────────────────────────────────────────────────┤
│                                                                          │
│   ●  Protección activa · 2 de 4 aplicaciones bloqueadas                  │
│                                                                          │
│   ┌─ Buscar ──────────────────────────────┐   [ + Agregar aplicación ]   │
│   │ 🔍  chrome                            │                              │
│   └───────────────────────────────────────┘                              │
│                                                                          │
│   ┌────────────────────────────────────────────────────────────────────┐ │
│   │ ☑  🌐  Google Chrome            2 ventanas   🔒 Bloqueada          │ │
│   │        C:\Program Files\Google\Chrome\...      [ Desbloquear ] [⋮] │ │
│   ├────────────────────────────────────────────────────────────────────┤ │
│   │ ☑  🎵  Spotify                  1 ventana    🔒 Bloqueada          │ │
│   │        C:\Users\...\Spotify.exe                [ Desbloquear ] [⋮] │ │
│   ├────────────────────────────────────────────────────────────────────┤ │
│   │ ☐  💬  Discord                  no ejecutándose  ○ Protegida       │ │
│   │        C:\Users\...\Discord.exe                [ Bloquear ]   [⋮] │ │
│   ├────────────────────────────────────────────────────────────────────┤ │
│   │ ☑  🎬  VLC media player         1 ventana    ○ Protegida           │ │
│   │        C:\Program Files\VideoLAN\...           [ Bloquear ]   [⋮] │ │
│   └────────────────────────────────────────────────────────────────────┘ │
│                                                                          │
│   ┌──────────────────────────────────────────────────────────────────┐   │
│   │                      🔒  BLOQUEAR TODO                           │   │
│   └──────────────────────────────────────────────────────────────────┘   │
│   [ Bloquear seleccionadas (3) ]                    [ ⚙ Configuración ]  │
└──────────────────────────────────────────────────────────────────────────┘
```

Detalles:
- La **casilla** de cada fila alimenta "Bloquear seleccionadas"; el botón por fila actúa sólo sobre esa app.
- El menú `⋮` contiene: *Desactivar protección* (pide PIN), *Quitar de la lista* (pide PIN), *Abrir ubicación del archivo*, *Estrategia de ocultación* (avanzado).
- Columna de estado con tres valores: `Bloqueada` (candado ámbar), `Protegida` (punto gris — activa pero visible), `No protegida`.
- Aviso en línea, en ámbar, si la app corre elevada y AppLock no: *"Requiere ejecutar AppLock como administrador"*.
- Cerrar con ✕ **minimiza a la bandeja**, no cierra (con aviso la primera vez).

### Bloquear algo que está cerrado

El botón *Bloquear* está disponible aunque la aplicación no esté en marcha, y ese es el caso más
útil: «que esto siga cerrado hasta que yo ponga el PIN».

Estuvo deshabilitado hasta la 1.0.6, y entonces tenía razón de ser — bloquear sólo ocultaba
ventanas, así que sobre una aplicación cerrada no habría hecho nada. Dejó de tenerla cuando una
aplicación bloqueada pasó a no poder abrirse: desde ese momento el bloqueo es una **decisión**, no
una operación sobre ventanas, y negarlo sobre algo cerrado era negar lo único que hacía falta.

La fila lo dice con esas palabras: **«Cerrada · no se puede abrir sin el PIN»**, no «No se está
ejecutando». Las dos frases son ciertas; la segunda invita a pensar que el bloqueo no está haciendo
nada, justo cuando es la razón de que no se abra.

## 3.4 Pantalla de bloqueo (pantalla completa, topmost, por monitor)

```
┌──────────────────────────────────────────────────────────────────────────┐
│                                                                          │
│                                                                          │
│                                  ┌───┐                                   │
│                                  │ 🔒 │                                  │
│                                  └───┘                                   │
│                                                                          │
│                           Aplicación bloqueada                           │
│                     Esta aplicación está protegida por AppLock           │
│                                                                          │
│                            🌐  Google Chrome                             │
│                                                                          │
│                             Ingrese su PIN                               │
│                                                                          │
│                          ●    ●    ○    ○                                │
│                                                                          │
│                        [      DESBLOQUEAR      ]                         │
│                                                                          │
│                    PIN incorrecto · quedan 3 intentos                    │
│                                                                          │
│                                                    Esc: volver           │
└──────────────────────────────────────────────────────────────────────────┘
```

- Fondo: negro al 92 % con desenfoque acrílico; entra con un *fade* de 150 ms (animación discreta).
- Los 4 puntos se rellenan al teclear; **al cuarto dígito valida sola**, sin pulsar nada.
- Error: *shake* horizontal de 300 ms + puntos en rojo, se vacía la entrada.
- Con `hideAppIdentityOnLockScreen` activo, no se muestran ni icono ni nombre: sólo "Aplicación protegida".
- Durante el bloqueo por intentos: contador en vivo *"Demasiados intentos. Espere 00:29"* y entrada deshabilitada.
- Se dibuja **una ventana por monitor** para que no se pueda mover el foco a otra pantalla.

## 3.4-bis Indicador de aplicaciones bloqueadas (overlay)

Una ventana oculta es indistinguible de una aplicación cerrada. Sin un indicador, el usuario cree
que la app se cerró, la relanza, y acaba con pestañas vacías y peticiones de PIN repetidas — pasó
en la práctica, ver `07-hardening.md` H6.

El overlay resuelve la ambigüedad en la esquina superior izquierda, con el lenguaje visual del
overlay de llamada de Discord:

```
 ┌────┐
 │ ◕  │  Chrome        ← icono real de la app, recortado en círculo
 └────┘                  anillo ámbar + insignia de candado
 ┌────┐
 │ ◕  │  Spotify
 └────┘
 ┌────┐
 │ ◕  │  VLC
 └────┘
 ┌────┐
 │ ◕  │  Discord
 └────┘
 ┌────┐
 │ ◕  │  Steam         ← quinto y último espacio primario
 └────┘
 ┌────┐
 │ +3 │                ← sexta burbuja: las que no caben
 └────┘                  el tooltip enumera cuáles son
```

Reglas:

| Regla | Comportamiento |
|---|---|
| Visibilidad | Aparece **sólo** mientras hay algo bloqueado; desaparece en cuanto no queda nada |
| Capacidad | **5 espacios primarios + una sexta burbuja** con el número que no cabe (5 apps = 5 burbujas; 6 apps = 5 iconos + `+1`) |
| Opacidad | 50 % por defecto: deja ver lo que hay detrás pero se distingue |
| Interacción | **Click-through**: `WS_EX_TRANSPARENT`, los clics atraviesan y llegan a lo que haya debajo |
| Foco | `WS_EX_NOACTIVATE`: nunca roba el foco |
| Alt+Tab | `WS_EX_TOOLWINDOW`: no aparece |
| Orden | Alfabético, para que las burbujas no salten de sitio al bloquear o desbloquear |
| Sin icono | Monograma de dos letras en su lugar: una burbuja nunca sale en blanco |
| Posición | Área de trabajo del monitor principal, con 16 px de margen (nunca bajo una barra de tareas superior) |

Ajustes: interruptor en **Configuración → Pantalla de bloqueo**. La opacidad
(`lockOverlayOpacity`, 0.15–1.0) y el número de espacios primarios (`lockOverlayMaxBubbles`) se
ajustan en el fichero de estado; no tienen control en la interfaz por ahora.

### Ajustes del indicador

Todo vive en Configuración → **Indicador en pantalla**, y todo se aplica en caliente.

| Ajuste | Rango | Por defecto |
|---|---|---|
| Mostrar el indicador | Sí / No | Sí |
| Posición | Las cuatro esquinas | Arriba a la izquierda |
| Tamaño de las burbujas | 28 – 72 px | 44 px |
| Burbujas antes de agrupar | 1 – 12 | 5 |
| Transparencia | 15 – 100 % | 50 % |

Con el indicador apagado, el resto de controles quedan deshabilitados en vez de desaparecer: así se
ve qué se está perdiendo antes de decidir.

**Por qué esquinas y no arrastrar, que es como lo hace Discord.** El indicador es *click-through* a
propósito —los clics lo atraviesan y llegan a lo que hay debajo— y una ventana que ignora el ratón
tampoco se puede mover con él. Elegir entre arrastrarlo o que no estorbe es elegir, y no estorbar
gana: es un indicador, no un panel. Las cuatro esquinas cubren la razón real por la que alguien lo
movería, que es que otra cosa ya vive donde cayó.

Se ancla al **área de trabajo**, no a la pantalla, así que ninguna esquina queda debajo de la barra
de tareas esté donde esté.

**Lo que deriva del tamaño.** Sólo se configura el diámetro; el icono, el monograma y el radio de la
píldora se calculan a partir de él. El recorte del icono era una geometría fija de 34 px y dejó de
encajar en cuanto el tamaño pasó a ser un ajuste — ahora es una elipse rellena con el icono, que
escala sola.

## 3.4-ter Selector de desbloqueo (atajo global)

El atajo abre una hoja de acción centrada, al estilo iOS, con las aplicaciones bloqueadas:

```
        ╭──────────────────────────────────────╮
        │        Desbloquear aplicación        │
        │  3 aplicaciones bloqueadas. Elija    │
        │      una para introducir su PIN.     │
        │  ╭────────────────────────────────╮  │
        │  │ ◕  Google Chrome            🔒 │  │
        │  │    2 ventanas ocultas          │  │
        │  │ ◕  Spotify                  🔒 │  │
        │  │    1 ventana oculta            │  │
        │  │ ◕  VLC                      🔒 │  │
        │  │    1 ventana oculta            │  │
        │  ╰────────────────────────────────╯  │
        │      [    Desbloquear todo    ]      │
        │               Cancelar               │
        ╰──────────────────────────────────────╯
```

| Regla | Comportamiento |
|---|---|
| Atajo por defecto | **Ctrl + AltGr + .** — Windows entrega AltGr como Ctrl+Alt, así que se registra como Ctrl+Alt+. |
| Configurable | Configuración → Atajo de teclado. Se pulsa la combinación deseada; Retroceso la borra |
| El campo enseña lo que pulsa | Al mantener Ctrl escribe "Ctrl + …", al añadir Alt "Ctrl + Alt + …", y al completar deja la combinación puesta. Sin eso, un campo que no responde hasta tener la combinación entera parece que ignora las teclas |
| Alcance | Global, con AppLock en la bandeja: vive en su propia ventana oculta, no en la ventana principal |
| No revela nada | Sólo nombra lo bloqueado y lleva al PIN. Elegir una entrada nunca desbloquea por sí mismo |
| Sin nada bloqueado | Dice "Nada bloqueado" en vez de aparecer vacío |
| Desbloquear todo | Sólo aparece con dos o más aplicaciones bloqueadas |
| Se aparta solo | Se cierra con Esc, con Cancelar, al perder el foco o **tras 3 s sin actividad**, siempre con un fundido de 160 ms |
| Se maneja sin ratón | ↑ ↓ recorren la lista (y dan la vuelta al llegar al final), Enter desbloquea la fila marcada, Esc cierra |
| La fila marcada se ve | Relleno sólido más contorno de 2 px en color de acción. Un tinte suave no bastaba sobre tarjeta blanca |
| Al abrirse ya hay una elegida | La primera. Una ventana que aparece por atajo de teclado tiene que poder terminarse con el teclado |
| El temporizador se reinicia | Cualquier movimiento de ratón, tecla o clic dentro de la hoja devuelve los 3 s a cero |

**Las esquinas.** La hoja se veía con la curva dibujada pero la ventana en punta. La causa no es el
`CornerRadius`: con `AllowsTransparency` la ventana recorta todo lo que pinta a su propio rectángulo,
y la sombra (`DropShadowEffect`) quedaba cortada en escuadra justo por fuera de la curva, de modo que
el ojo leía un cuadrado. La solución es dejarle sitio: `Margin="22"` en el borde raíz, para que la
sombra se difumine dentro de la ventana en vez de contra su canto. Va comentado en el XAML porque
parece decoración y no lo es — quitar ese margen devuelve las puntas.

El anterior **Ctrl+Alt+L** (bloquear todo) se ha eliminado. Además de no haberse pedido, estaba
registrado sobre la ventana principal, así que dejaba de funcionar en cuanto se cerraba a la
bandeja — que es su estado normal.

## 3.4-quinquies Bloquear todo (tercer atajo)

**Ctrl + AltGr + L** oculta de una vez todas las aplicaciones protegidas que estén abiertas, desde
cualquier parte de Windows y sin abrir la ventana principal.

Es deliberadamente asimétrico con el de desbloquear: **bloquear no pide PIN**. Ocultar nunca enseña
nada, y un gesto que hay que confirmar es un gesto que no se usa al levantarse de la mesa con prisa,
que es exactamente el momento para el que existe. Desbloquear, en cambio, siempre pregunta.

Configurable en Configuración → Atajo de teclado, como los otros dos.

## 3.4-quater Bloquear la aplicación actual (segundo atajo)

**Ctrl + AltGr + ,** —la tecla de al lado— bloquea la aplicación que se esté usando en ese momento,
sin abrir la ventana principal.

| Situación | Comportamiento |
|---|---|
| Está en la lista y protegida | Se bloquea al instante |
| **No está en la lista** | Hoja de confirmación: "¿Desea añadirla?" |
| — y se acepta | Se **añade a la lista pero no se bloquea**: dar de alta una aplicación y ocultarla son dos decisiones distintas, y la segunda no debería tomarse de rebote |
| — y se cancela o se pulsa Esc | La hoja se va y no queda rastro |
| La aplicación en primer plano es AppLock | Se rechaza: ocultarse a sí mismo dejaría al usuario sin manera de volver |
| No hay ventana en primer plano o no se resuelve su ruta | Aviso en la bandeja, sin efecto |

La confirmación es una hoja del propio producto (`ConfirmSheetWindow`), no un `MessageBox` de
Windows, que ignoraría el tema por completo.

## 3.5 Asistente de primer arranque

Tres pasos, sin posibilidad de saltarse el PIN:

1. **Bienvenida + crear PIN** — 4 puntos, rechaza `0000`, `1234`, `1111` y similares con un aviso suave (no bloqueante, pero recomendado).
2. **Confirmar PIN** — si no coincide, vuelve al paso 1.
3. **Elegir aplicaciones** — lista con las apps en ejecución con ventana visible arriba (lo más probable que quiera proteger) y el resto del Menú Inicio debajo; búsqueda incremental. Al final: *"Listo. AppLock vive en la bandeja."*

## 3.6 Diálogo de PIN (modal, 380 × 300)

Reutilizado para: desbloquear, desactivar protección, abrir ajustes, salir de AppLock. Muestra siempre **para qué** se pide el PIN ("Se necesita el PIN para desactivar la protección de Spotify").

## 3.7 Configuración

Cuatro secciones en pestañas verticales:

- **General**: iniciar con Windows · iniciar minimizado · idioma · tema.
- **Bloqueo automático**: bloquear todo al iniciar Windows · re-bloquear al reabrir una app protegida · bloquear cuando arranca una app protegida · bloquear tras N minutos de inactividad · bloquear al bloquear la sesión de Windows · bloquear al reanudar de suspensión.
- **Seguridad**: cambiar PIN · intentos antes del bloqueo temporal · comportamiento al salir (*Libre* / *Requiere PIN* / *Siempre activo*) · vigilante anti-cierre · ocultar identidad de la app en la pantalla de bloqueo.
- **Avanzado**: estrategia de ocultación (Auto/Cloak/Hide/OffScreen) · deshabilitar la entrada de la ventana bloqueada · intervalo de sondeo · abrir carpeta de logs · exportar diagnóstico.

## 3.8 Bandeja del sistema

Icono: candado. **Cerrado ámbar** si hay algo bloqueado, **abierto verde** si todo está desbloqueado pero protegido, **gris** si la protección está en pausa.

```
Abrir AppLock
─────────────────
Bloquear todo
Desbloquear todo…        (pide PIN)
─────────────────
Estado: 2 bloqueadas
Configuración…
─────────────────
Salir                    (según política de salida)
```

Doble clic = abrir la ventana principal. Globo de notificación al bloquear/desbloquear (desactivable).

## 3.9 Accesibilidad y detalles

- Todo navegable con teclado; `AutomationProperties.Name` en los controles no textuales.
- Atajo global configurable, por defecto **Ctrl + AltGr + .** → abre el selector de desbloqueo.
- Escalado por DPI correcto (`PerMonitorV2` en el manifiesto).
- Sin sonidos. Animaciones ≤ 300 ms, respetando la preferencia de "reducir movimiento" del sistema.
