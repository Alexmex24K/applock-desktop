# FASE 5 — Plan de pruebas

## 5.1 Cómo ejecutar las pruebas automáticas

```powershell
# Suite unitaria (rápida, sin ventanas)
dotnet run --project tests\AppLock.Tests

# Además, las pruebas contra ventanas reales (abre y cierra el Bloc de notas)
dotnet run --project tests\AppLock.Tests -- --integration

# TODO lo de abajo, de una vez, con una tabla al final
AppLock.Tests.exe --ui-all <ruta a AppLock.exe> [carpeta de salida]

# Uno solo, por nombre, y por el mismo camino protegido
AppLock.Tests.exe --ui-all <exe> [salida] --only finalizar

# Y cada banco por separado, cuando se está persiguiendo uno en concreto:
AppLock.Tests.exe --ui-demo <exe> <salida> [bloqueadas] [light|dark]
AppLock.Tests.exe --ui-hotkey <salida> [--with-service] [--with-global]
AppLock.Tests.exe --ui-settings <exe> <salida>
AppLock.Tests.exe --ui-swap <exe> <salida>
AppLock.Tests.exe --ui-relaunch <exe> [salida]
AppLock.Tests.exe --ui-launch <exe> [salida]
AppLock.Tests.exe --ui-session <exe> [salida]
AppLock.Tests.exe --ui-kill <exe> [--guardian] [--tree]
AppLock.Tests.exe --ui-animation <exe> [salida]

# Prueba de humo de extremo a extremo del ejecutable ya compilado
.\tests\AppLock.Tests\bin\Debug\net9.0-windows\win-x64\AppLock.Tests.exe --smoke `
    .\src\AppLock.App\bin\Debug\net9.0-windows\win-x64\AppLock.exe
```

El runner devuelve código de salida 0 si todo pasa, 1 si algo falla — utilizable en CI.
Hay además un modo de diagnóstico, `--inventory`, que ejecuta el descubrimiento de aplicaciones e
imprime el resultado o la excepción completa. Fue lo que localizó el fallo de la lista vacía.

> La prueba de humo escribe una configuración desechable en `%LOCALAPPDATA%\AppLock` y la borra al
> terminar. **Se niega a ejecutarse si ya existe una instalación real**, para no pisar su PIN.

### La configuración del usuario no se toca a mano. Nunca

`--ui-all` aparta `%LOCALAPPDATA%\AppLock` al empezar y la devuelve al terminar, pase lo que pase.
Los bancos crean PIN, añaden aplicaciones y borran el directorio al acabar, así que ejecutar uno
sobre la configuración real la destruye.

Por eso existe `--only`: para lanzar **un** banco sin la tentación de apartar los datos a mano
primero. Esa tentación tiene precio conocido — se perdió el PIN y la lista de aplicaciones de un
usuario real haciéndolo así.

Dos reglas que salieron de aquello, y que están escritas en el código:

- **Nada reutiliza una copia anterior.** La primera versión usaba un nombre fijo y, si ya existía
  —que es lo que deja una ejecución interrumpida—, devolvía esa carpeta vieja *sin apartar la
  configuración real*, que luego se borraba para poner la vieja en su sitio. Ahora cada ejecución
  crea una carpeta con marca de tiempo.
- **Nada borra un directorio que no haya creado.** Si al restaurar hay algo en medio, se aparta en
  lugar de borrarse, y el borrado sólo ocurre con una bandera que confirma que los datos del usuario
  están a salvo en otro sitio.

### Por qué no se usa Playwright, Selenium ni parecidos

Se preguntó, y la respuesta es que no pueden. Playwright, Selenium y Cypress automatizan
**navegadores**, hablando con ellos por su protocolo de depuración. AppLock es WPF: 77 archivos C#,
11 de XAML, cero de web. No hay navegador al que conectarse ni DOM que consultar.

Lo que hace su trabajo aquí es la combinación que ya usan los bancos:

| Para qué | Con qué |
|---|---|
| Encontrar un control y leer su estado | **UI Automation** (`System.Windows.Automation`), la API de accesibilidad de Windows — el equivalente al DOM |
| Pulsar y teclear de verdad | `SendInput` / `keybd_event` / `mouse_event`, al nivel del sistema |
| Ver qué se dibujó | Capturas de pantalla comparadas píxel a píxel |
| Ver si algo se **movió** | Ráfagas de fotogramas comparadas contra el estado final |

Es más trabajo que `page.click()`, y a cambio prueba la aplicación de verdad, no una simulación de
ella. Todo lo que ha aparecido en `docs/07-hardening.md` desde H21 lo encontró este montaje, no una
revisión de código.

**La regla que se ha ganado a base de fallos:** un banco que no distingue el antes del después no
vale. Varios de estos daban verde antes de arreglar el fallo que decían comprobar. Antes de creerse
uno nuevo, hay que revertir el arreglo y ver que se pone rojo.

## 5.2 Estado actual

```
77 passed, 0 failed
```

| Suite | Casos | Qué cubre |
|---|---|---|
| AppIdentity | 5 | Emparejamiento por ruta y por metadatos (requisito 15) |
| PinService | 11 | Hash, salt, lockout, cambio de PIN, PIN débiles |
| Configuration | 5 | Persistencia, duplicados, estado de bloqueo entre reinicios |
| LockManager | 24 | Orquestación, vigilante, multiproceso, fail-secure |
| HotKey | 7 | Atajo por defecto, validación, banderas, formato, persistencia |
| UnlockPicker | 5 | Sólo lo bloqueado, orden, contadores, estado vacío |
| LockOverlay | 7 | Reglas de las burbujas: capacidad, contador, orden, monograma |
| Guardian | 4 | Señal de salida limpia: persistencia, no-borrado al abrir, reset |
| SecureStorage | 3 | DPAPI: round-trip, no determinismo, detección de manipulación |
| Integration (ventanas reales) | 6 | El pipeline Win32 real contra una ventana de verdad |

### Los cinco casos que sostienen el producto

| Caso | Qué demuestra |
|---|---|
| *A real window is hidden while its process keeps running* | El requisito central: `IsWindowVisible == false` y `HasExited == false` simultáneamente |
| *The concealed window disappears from the enumerator's view* | Fuera de Alt+Tab, barra de tareas y hit-testing |
| *Restore puts back the exact original geometry and styles* | El memento restaura rect + exstyle + enabled sin residuos |
| *The watchdog re-hides a window that is forced back on screen* | `ShowWindow(SW_SHOW)` + `SetForegroundWindow` externos (lo que hace "Cambiar a" del Administrador de tareas) se revierten solos |
| *Disposing the manager leaves locked windows concealed* | Matar AppLock **no** revela nada |

---

## 5.3 Plan de pruebas manual

Los siguientes escenarios requieren un operador. Marque el resultado en cada ejecución.

### Bloque A — Ciclo básico

| # | Escenario | Pasos | Resultado esperado |
|---|---|---|---|
| A1 | Primer arranque | Ejecutar AppLock sin configuración previa | Asistente en 3 pasos; no se puede llegar a la lista sin crear PIN |
| A2 | PIN no coincide | Crear `1379`, confirmar `1380` | Vuelve al paso 1, mensaje en rojo, animación de sacudida |
| A3 | Aviso de PIN débil | Crear `1234` | Aviso ámbar, **pero permite continuar** |
| A4 | Bloqueo normal | Añadir Chrome, pulsar BLOQUEAR TODO | Chrome desaparece de pantalla, barra de tareas y Alt+Tab |
| A5 | Desbloqueo correcto | Bandeja → Desbloquear todo → PIN correcto | Chrome vuelve, visible y utilizable |
| A6 | PIN incorrecto | Introducir un PIN erróneo | Puntos en rojo, sacudida, contador "quedan N intentos" |
| A7 | Intentos consecutivos | Fallar 5 veces (valor por defecto) | Entrada deshabilitada, cuenta atrás `00:29` visible |
| A8 | El PIN correcto no salta el bloqueo | Durante el lockout, introducir el PIN bueno | Rechazado hasta que expire la cuenta atrás |

### Bloque B — Criterio de éxito del encargo (punto 27)

| # | Escenario | Pasos | Resultado esperado |
|---|---|---|---|
| B1 | **Audio sigue sonando** | Chrome reproduciendo YouTube → Bloquear | Ventana oculta, **el audio no se interrumpe** |
| B2 | Descarga en curso | Iniciar una descarga grande → Bloquear → esperar → Desbloquear | La descarga avanzó durante el bloqueo |
| B3 | Restauración inmediata | Introducir PIN | Chrome reaparece en su posición y tamaño originales, con las pestañas intactas |
| B4 | Cerrar y reabrir | Cerrar Chrome bloqueado → volver a abrirlo | AppLock lo re-oculta automáticamente (requisito 8) |

### Bloque C — Intentos de evasión (requisito 7)

| # | Vector | Resultado esperado | Notas |
|---|---|---|---|
| C1 | Alt+Tab | La app bloqueada no aparece en la lista | `WS_VISIBLE` retirado |
| C2 | Win+Tab / Vista de tareas | No aparece | Idem |
| C3 | Alt+F4 sobre la ventana | Inalcanzable: no tiene foco ni existe visualmente | — |
| C4 | Barra de tareas | Sin botón | — |
| C5 | Administrador de tareas → "Cambiar a" | Reaparece un frame como máximo y se vuelve a ocultar | Verificado en la suite automática |
| C6 | Administrador de tareas → Finalizar AppLock | Las apps bloqueadas **siguen ocultas**; el guardián relanza AppLock | Fail-secure |
| C7 | Finalizar AppLock **y** el guardián | Las apps siguen ocultas; se recuperan al reabrir AppLock con el PIN | Ver limitaciones |
| C8 | Ctrl+Shift+Esc | Se abre el Administrador de tareas; AppLock **no** lo impide | Documentado como fuera de alcance |
| C9 | Abrir otra instancia del exe protegido | Se oculta al aparecer + pantalla de PIN | Requiere `ReLockOnRelaunch` o `LockOnAppLaunch` |
| C10 | Cambiar de escritorio virtual | Sigue oculta en todos los escritorios | La ocultación no es por escritorio |
| C11 | Reiniciar Windows | Al iniciar sesión, AppLock re-aplica los bloqueos persistidos | Requiere "Iniciar con Windows" |
| C12 | Suspender / reanudar | Se reimpone la ocultación al despertar | `SystemResumed → EnforceNow()` |
| C13 | Win+L y desbloquear la sesión | Todo sigue bloqueado; además se bloquea al bloquear la sesión | Ajuste `LockOnSessionLock` |
| C14 | Segunda instancia de AppLock | No arranca; activa la ventana existente | Mutex `Local\AppLock.SingleInstance.v1` |

### Bloque D — Navegadores (requisito 23)

Repetir A4, A5, B1 y B4 con cada uno:

| # | Navegador | Puntos de atención |
|---|---|---|
| D1 | Google Chrome | Proceso *browser* + N *renderers*; sólo el primero tiene HWND. Comprobar que el contador de ventanas es correcto |
| D2 | Microsoft Edge | Idéntico a Chrome. Comprobar además las ventanas de perfil/IE mode si las hay |
| D3 | Mozilla Firefox | Más insistente re-mostrando su ventana; confirmar que el vigilante la reimpone y que no parpadea |
| D4 | Chrome con varias ventanas | Abrir 3 ventanas → bloquear → las 3 desaparecen → desbloquear → las 3 vuelven |
| D5 | Chrome con un diálogo modal abierto | El diálogo también se oculta (ventana con owner) |
| D6 | Chrome en modo aplicación (`--app=`) | Se oculta igual: se empareja por ruta del ejecutable |

### Bloque E — Múltiples ventanas y procesos (requisito 16)

| # | Escenario | Resultado esperado |
|---|---|---|
| E1 | App con una sola ventana (Bloc de notas) | Caso trivial, sirve de control |
| E2 | App con ventanas secundarias (VLC + lista de reproducción) | Ambas ocultas |
| E3 | App que abre una ventana *después* del bloqueo | Se oculta en cuanto aparece (`EVENT_OBJECT_CREATE`) |
| E4 | Dos apps protegidas simultáneamente | Bloqueo y desbloqueo independientes |
| E5 | Bloquear seleccionadas | Sólo las marcadas se ocultan |

### Bloque F — Privilegios y errores (requisito 20)

| # | Escenario | Resultado esperado |
|---|---|---|
| F1 | App elevada, AppLock sin elevar | Aviso ámbar en la fila: *"Se ejecuta con privilegios elevados..."*. **No** falla en silencio |
| F2 | AppLock elevado, app elevada | Se gestiona normalmente |
| F3 | Ejecutable borrado tras añadirlo | Aviso *"No se encuentra el ejecutable configurado"*; la app no desaparece de la lista |
| F4 | Ejecutable movido por una actualización | Se re-empareja por metadatos; aviso informativo |
| F5 | El proceso protegido muere mientras está bloqueado | Los registros de ventanas huérfanas se limpian; la fila pasa a "no se está ejecutando" |
| F6 | Fichero `state.dat` corrupto | Se recupera del `.bak`; si tampoco, se pone en cuarentena y se registra el error |
| F7 | Disco lleno al guardar | La app sigue funcionando en memoria y lo registra; **no** se pierden los bloqueos activos |
| F8 | App que se resiste a `SW_HIDE` | Repliegue a fuera de pantalla + aviso "se aplicó el método alternativo" |

### Bloque I — Atajo global y selector de desbloqueo

| # | Escenario | Resultado esperado |
|---|---|---|
| I1 | Pulsar Ctrl+AltGr+. con la ventana principal cerrada | Aparece el selector |
| I2 | Pulsarlo sin nada bloqueado | Dice "Nada bloqueado", no una lista vacía |
| I3 | Elegir una app | Pide el PIN; sólo entonces se desbloquea |
| I4 | Cancelar en el PIN | La app sigue bloqueada |
| I5 | Pulsar el atajo dos veces seguidas | Una sola ventana, no dos |
| I6 | Hacer clic fuera del selector | Se cierra solo |
| I7 | Cambiar la combinación en Configuración | La nueva funciona de inmediato, sin reiniciar |
| I8 | Asignar una combinación ya usada por otra app | Aviso claro; la anterior sigue vigente |
| I9 | Borrar la combinación con Retroceso | "Sin asignar"; no hay atajo |

| I10 | Abrir el selector y no tocar nada | Se desvanece solo a los 3 s |
| I11 | Mover el ratón por encima antes de los 3 s | El temporizador se reinicia; no se cierra debajo del cursor |
| I12 | Mirar las esquinas de la hoja | Redondeadas de verdad, sin punta cuadrada de sombra |

### Bloque L — El selector con el teclado

| # | Escenario | Resultado esperado |
|---|---|---|
| L1 | Abrir el selector | La primera fila ya está marcada |
| L2 | Pulsar ↓ | Baja una fila y se ve cuál |
| L3 | Pulsar ↓ en la última | Vuelve a la primera |
| L4 | Pulsar Enter | Pide el PIN de la fila marcada |
| L5 | Tabular hasta "Cancelar" y pulsar Enter | Cierra, sin desbloquear nada |
| L6 | Navegar con las flechas | El cierre por inactividad se reinicia en cada tecla |

Automatizado en `--ui-demo`, que pulsa ↓ ↓ ↑ y Enter de verdad y comprueba que aparece el diálogo
del PIN.

### Bloque M — Campo de atajos

| # | Escenario | Resultado esperado |
|---|---|---|
| M1 | Hacer clic en el recuadro | Dice "Pulse la combinación..." |
| M2 | Pulsar **la combinación que AppLock ya tiene registrada** | La graba; no dispara el atajo |
| M3 | Pulsar una combinación de otra aplicación | La graba (el atajo ajeno no se dispara mientras se graba) |
| M4 | Salir del campo | Los atajos vuelven a estar registrados |
| M5 | Cerrar Configuración con el campo enfocado | Los atajos vuelven igualmente |
| M6 | Pulsar una tecla sin modificador | "Añada Ctrl, Alt o Mayús"; no la acepta |
| M7 | Retroceso | "Sin asignar" |

Automatizado en `--ui-hotkey --with-service`, que hace clic real sobre el control y teclea una
combinación que el servicio tiene tomada.

### Bloque J — Bloquear la aplicación actual

| # | Escenario | Resultado esperado |
|---|---|---|
| J1 | Ctrl+AltGr+, sobre una app protegida | Se bloquea al instante |
| J2 | Sobre una app que no está en la lista | Pregunta si desea añadirla |
| J3 | Aceptar en esa pregunta | Aparece en la lista **desbloqueada** |
| J4 | Cancelar o Esc en esa pregunta | No se añade nada |
| J5 | Con AppLock en primer plano | No se bloquea a sí mismo |
| J6 | Sobre el escritorio, sin ventana activa | Aviso, sin efecto |

### Bloque N — Bloquear todo con el teclado

| # | Escenario | Resultado esperado |
|---|---|---|
| N1 | Ctrl+AltGr+L con varias protegidas abiertas | Se ocultan todas, sin pedir PIN |
| N2 | Sin nada protegido abierto | No pasa nada visible; queda anotado en el registro |
| N3 | Cambiar la combinación en Configuración | La nueva funciona sin reiniciar |
| N4 | Asignarle la misma que otro atajo de AppLock | Aviso; no se pisan |

### Bloque O — La barra de búsqueda

| # | Escenario | Resultado esperado |
|---|---|---|
| O1 | Mirar la barra vacía | El texto de ayuda cabe con holgura, alineado a la izquierda |
| O2 | Hacer clic en ella | El texto de ayuda desaparece **antes** de teclear |
| O3 | Escribir | El texto entra desde la izquierda |
| O4 | Hacer clic fuera, en zona vacía | Pierde el foco y el contorno |
| O5 | Borrar lo escrito y salir | Vuelve el texto de ayuda |

### Bloque P — Equivocarse de atajo

| # | Escenario | Resultado esperado |
|---|---|---|
| P1 | Con la pregunta "¿desea añadirla?" abierta, pulsar el atajo de desbloquear | La pregunta se retira y aparece el selector |
| P2 | Con el selector abierto, pulsar el atajo de bloquear la actual | El selector se retira y se ejecuta el bloqueo |
| P3 | Con cualquiera de los dos abierto, pulsar "bloquear todo" | Se retira y se bloquea todo |
| P4 | Pulsar dos veces el mismo atajo | Nada cambia; no se apilan ventanas |
| P5 | Con la pantalla de PIN abierta, pulsar cualquier atajo | La pantalla de PIN **no** se cancela |

Automatizado en `--ui-swap` para P1 y P2.

### Bloque Q — Dejar el equipo

| # | Escenario | Resultado esperado |
|---|---|---|
| Q1 | Cerrar sesión con aplicaciones protegidas abiertas | Al volver a entrar, todas figuran bloqueadas |
| Q2 | Apagar y encender | Igual |
| Q3 | Reiniciar | Igual |
| Q4 | Suspender y reanudar | Al reanudar las ventanas siguen ocultas, sin parpadeo |
| Q5 | Hibernar y reanudar | Igual |
| Q6 | Suspender con música sonando y reanudar | Sigue sonando; la ventana sigue oculta |
| Q7 | Con el ajuste desactivado | Nada se bloquea al salir |
| Q8 | Mirar el registro tras suspender | Aparece "system suspending: everything is locked" |

Q1 está automatizado en `--ui-session`, que envía a AppLock el `WM_QUERYENDSESSION` que manda
Windows al cerrar sesión, sin tocar la sesión real. Del Q2 al Q6 hay que hacerlos a mano: no se
puede apagar un equipo desde una prueba automática sin apagarlo de verdad.

### Bloque K — Temas

| # | Escenario | Resultado esperado |
|---|---|---|
| K1 | Cambiar a Claro en Configuración | Todas las ventanas abiertas repintan sin reiniciar |
| K2 | Con el selector abierto, cambiar de tema | El selector también repinta |
| K3 | Cerrar y reabrir AppLock | Recuerda el tema elegido |
| K4 | Modo Sistema con Windows en claro | Arranca en claro |
| K5 | Leer texto secundario en claro | Legible; automatizado como contraste ≥ 4,5:1 |
| K6 | Overlay y pantalla de bloqueo en claro | Coherentes, sin restos oscuros |

### Bloque H — Indicador de aplicaciones bloqueadas

| # | Escenario | Resultado esperado |
|---|---|---|
| H1 | Nada bloqueado | No hay overlay en pantalla |
| H2 | Bloquear una app | Aparece una burbuja con su icono, arriba a la izquierda |
| H3 | Bloquear 6 apps | 5 burbujas con icono + una sexta con `+1` |
| H4 | Pasar el ratón por la sexta burbuja | El tooltip enumera las apps ocultas tras el contador |
| H5 | Clic sobre una burbuja | El clic atraviesa y llega a la ventana de debajo |
| H6 | Alt+Tab | El overlay no aparece en la lista |
| H7 | Desbloquear la última app | El overlay desaparece por completo |
| H8 | Desactivar el interruptor en Configuración | El overlay desaparece de inmediato |
| H9 | App sin icono extraíble | La burbuja muestra un monograma de dos letras |
| H10 | Cambiar la posición a cada una de las cuatro esquinas | Se mueve al instante y nunca queda bajo la barra de tareas |
| H11 | Subir el tamaño a 72 px | Burbujas, iconos y monogramas crecen a la vez, sin recortes |
| H12 | Bajar "burbujas antes de agrupar" a 1 con 4 bloqueadas | Un icono y un contador `+3` |
| H13 | Mover la transparencia al mínimo | Sigue viéndose sobre un escritorio con contenido |
| H14 | Apagar el indicador | Los demás controles se deshabilitan; el overlay desaparece |
| H15 | "Restablecer el indicador" | Vuelve a 44 px, 5 burbujas, 50 %, arriba a la izquierda |

### Bloque G — Bandeja, arranque y salida

| # | Escenario | Resultado esperado |
|---|---|---|
| G1 | Cerrar la ventana principal con ✕ | Se minimiza a la bandeja; la protección sigue activa |
| G2 | Doble clic en el icono de bandeja | Se abre la ventana principal |
| G3 | Icono de estado | Punto verde sin bloqueos, ámbar con al menos uno |
| G4 | Salir con política *Requiere PIN* | Pide PIN y avisa de que quedarán apps ocultas |
| G5 | Salir con política *Siempre activo* | La opción Salir no aparece en el menú |
| G6 | Iniciar con Windows | Tras reiniciar, AppLock aparece en la bandeja sin ventana |
| G7 | Atajo global (Ctrl+AltGr+.) con AppLock sólo en la bandeja | Abre el selector de desbloqueo |
| G8 | Bloqueo por inactividad | Con 1 minuto configurado, dejar el equipo quieto | Se bloquea todo al minuto |

---

## 5.4 Qué NO cubren las pruebas

- **Rendimiento a largo plazo.** No hay prueba de fuga de memoria en 72 h de ejecución continua.
- **Cobertura de aplicaciones.** Sólo se ha verificado con el Bloc de notas de forma automatizada;
  los navegadores requieren el bloque D manual.
- **Multi-monitor con DPI mixto.** La pantalla de bloqueo se posiciona por monitor, pero no hay
  prueba automatizada de una configuración 4K + 1080p.
- **Modo seguro, otra cuenta, arranque desde USB.** Están fuera del modelo de amenazas
  (ver `05-seguridad-limitaciones.md`), no fuera de las pruebas por descuido.
