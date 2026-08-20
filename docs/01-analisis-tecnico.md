# FASE 1 — Análisis técnico

## 1.1 El problema real

> "Ocultar/bloquear la **presentación e interacción** de una aplicación sin tocar su **ejecución**."

En Windows, "aplicación" no es una entidad única. Hay que separar tres planos:

| Plano | Entidad Win32 | ¿Qué pasa si lo tocamos? |
|---|---|---|
| Ejecución | Proceso / hilos | Si lo suspendemos o matamos, la música se corta. **Prohibido.** |
| Presentación | `HWND` (ventana top-level) | Se puede ocultar sin que el proceso lo note demasiado. **Aquí actuamos.** |
| Entrada | Cola de mensajes del hilo de UI | Se puede desviar/deshabilitar. **Refuerzo secundario.** |

Conclusión temprana: **todo el bloqueo debe hacerse a nivel de ventana (HWND), nunca a nivel de proceso.**

Dato clave: en Windows el audio (WASAPI), las descargas y los timers de red **no dependen de la visibilidad de la ventana**. Chrome/Edge/Firefox siguen reproduciendo audio y descargando con la ventana oculta. Sí se ve afectado el *rendering* (DWM deja de componer) y, en Chromium, el *occlusion tracking* puede bajar la prioridad de renderizado de pestañas en segundo plano — no la del audio.

---

## 1.2 Estrategias evaluadas

### E1 — Terminar / suspender el proceso
`TerminateProcess`, `NtSuspendProcess`, `Debug*Process`.
- Descartada por definición: viola el requisito 6. Suspender el proceso corta el audio en menos de un segundo (se vacía el búfer WASAPI).

### E2 — Overlay: ventana propia topmost encima de la ventana protegida
Una ventana WPF `Topmost`, sin borde, siguiendo el rect de la ventana objetivo.
- A favor: muy visual, permite mostrar el PIN encima.
- En contra: **frágil**. Guerra de Z-order con otras apps `Topmost`, parpadeo, multi-monitor, la app protegida puede llamar `SetForegroundWindow` y colarse un frame. No cubre las miniaturas de Alt+Tab / Win+Tab / vista de tareas ni la previsualización de la barra de tareas.
- Mover la ventana o cambiar de escritorio virtual la deja al descubierto.
- **Veredicto: no sirve como mecanismo *primario* de ocultación. Sí sirve como superficie de PIN.**

### E3 — `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)`
Excluye la ventana de las capturas de pantalla.
- No la oculta a quien está delante: resuelve otro problema (anti-screenshot). Añadible como extra, nunca como bloqueo.

### E4 — `ShowWindow(hwnd, SW_HIDE)`
Quita el bit `WS_VISIBLE`. La ventana desaparece de pantalla, barra de tareas, Alt+Tab, Win+Tab, vista de tareas y del *hit-testing* del ratón.
- El proceso sigue vivo al 100 %. Audio y descargas continúan.
- Funciona entre procesos sin privilegios especiales (misma sesión, mismo o menor nivel de integridad).
- Reversible y barato (`SW_SHOW`).
- Riesgo: la app recibe `WM_SHOWWINDOW`. Algunas apps (Electron, Qt con "minimizar a bandeja") reaccionan; otras se re-muestran solas. **Necesita vigilante.**
- Riesgo: Chromium marca la ventana como oculta y puede aplicar throttling de renderizado (no de audio).
- **Veredicto: mejor candidato primario.**

### E5 — DWM Cloaking (`DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, 1)`)
Es el mecanismo que usa el propio shell para las ventanas de otros escritorios virtuales y las apps UWP suspendidas. DWM deja de componer la ventana, pero **`WS_VISIBLE` sigue puesto**.
- A favor: la app **no se entera** (no hay `WM_SHOWWINDOW`), así que no se dispara ninguna lógica de "minimizar a bandeja". Menos efectos secundarios que `SW_HIDE`. Windows 10+ excluye las ventanas *cloaked* de Alt+Tab.
- **Problema crítico**: al conservar `WS_VISIBLE`, la ventana **sigue recibiendo clics** en su rectángulo. El usuario vería el escritorio pero sus clics caerían en una ventana invisible. Inaceptable en solitario.
- El *cloaking* de ventanas ajenas no está formalmente documentado; funciona en Win10/11 pero conviene **verificar el resultado**.
- **Veredicto: excelente como *refuerzo*, insuficiente por sí solo.**

### E6 — Mover la ventana fuera de pantalla (`SetWindowPos` a -32000,-32000)
- Simple, no toca la visibilidad.
- La app se relayoutea, sigue apareciendo en Alt+Tab y en la barra de tareas, y la miniatura la delata.
- **Veredicto: sólo como último recurso, combinado con `WS_EX_TOOLWINDOW`.**

### E7 — Escritorios virtuales (`IVirtualDesktopManager` / COM interno)
- Conceptualmente elegante.
- `MoveWindowToDesktop` público **sólo funciona con ventanas del propio proceso**. Mover ventanas ajenas exige las interfaces COM internas `IVirtualDesktopManagerInternal`, **cuyo IID cambia en cada build de Windows**: mantenimiento inviable.
- Además, Ctrl+Win+flecha lo revierte trivialmente.
- **Veredicto: descartada.**

### E8 — Escritorio alterno (`CreateDesktop` + `SwitchDesktop`)
Como el escritorio seguro de UAC.
- Aislamiento fuerte, pero **no se pueden mover ventanas existentes entre escritorios**. Habría que arrancar la app allí desde el principio, lo que rompe el caso de uso ("Chrome ya está abierto").
- El shell no está presente en ese escritorio.
- **Veredicto: descartada.**

### E9 — Sesión de Windows separada / bloqueo de sesión
- Windows ya lo hace: Win+L es lo más seguro que existe sin kernel.
- Bloquea **todo**, no aplicaciones concretas: no cumple el requisito.
- Nota honesta: **si el objetivo fuese sólo "que nadie use mi PC", Win+L es superior a este producto.** El valor diferencial de AppLock es bloquear *unas* apps y dejar el resto usable.

### E10 — Driver / minifiltro de kernel
- Fuera del alcance declarado. Requiere firma EV + WHQL y compromete la estabilidad del sistema.

---

## 1.3 Estrategia seleccionada: ocultación en capas con verificación y vigilante

No existe una sola llamada que resuelva el problema de forma robusta. La solución elegida es un **pipeline de ocultación por ventana, con verificación del efecto y degradación controlada**, más un **vigilante basado en eventos** que reimpone el estado.

### Pipeline por cada `HWND` protegido (`WindowConcealer`)

```
1. Guardar estado original   (rect, exstyle, visible, cloaked, enabled)
2. DWM Cloak                 -> desaparece de la composición y de Alt+Tab
3. ITaskbarList::DeleteTab   -> quita el botón de la barra de tareas
4. ShowWindowAsync(SW_HIDE)  -> quita WS_VISIBLE: sin render, sin hit-test, sin Alt+Tab
5. VERIFICAR (poll ~300 ms): !IsWindowVisible(hwnd) || cloaked != 0
6. Si falla -> plan B: WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT
                       + SetWindowPos fuera de pantalla
                       + EnableWindow(false)
7. Registrar el resultado real para poder restaurar exactamente
```

Por qué ese orden:
- Se *cloakea* **antes** de ocultar para que no exista ni un frame visible durante la transición.
- `ShowWindowAsync` en vez de `ShowWindow`: la versión síncrona sobre otro proceso hace `SendMessage` y puede quedarse bloqueada si la app está colgada.
- La **verificación** es lo que convierte esto de "esperemos que funcione" en ingeniería: si la app se resiste, degradamos y lo dejamos escrito en el log.

### Vigilante (`WindowTracker`) — `SetWinEventHook` fuera de contexto

Enganchado en un hilo dedicado con su propia bomba de mensajes:

| Evento | Por qué |
|---|---|
| `EVENT_OBJECT_CREATE` (0x8000) | ventana nueva de una app bloqueada (popup, diálogo) |
| `EVENT_OBJECT_SHOW` (0x8002) | la app intenta re-mostrarse |
| `EVENT_OBJECT_UNCLOAKED` (0x8018) | alguien la descloakeó |
| `EVENT_SYSTEM_FOREGROUND` (0x0003) | "Cambiar a" del Administrador de tareas, `SwitchToThisWindow` |
| `EVENT_SYSTEM_MINIMIZEEND` (0x0017) | restaurada desde la barra de tareas |

Latencia típica de reimposición: **20–60 ms**. Un `SwitchToThisWindow` desde el Administrador de tareas produce, como mucho, un parpadeo de un frame.

Se usa `WINEVENT_OUTOFCONTEXT`: **sin inyección de DLL**. No inyectamos código en Chrome ni en ningún proceso ajeno, lo que evita ser clasificados como malware y no rompe el sandbox de Chromium.

### Vigilante secundario — sondeo de procesos (2 s)

`SetWinEventHook` no notifica arranques de proceso. Un sondeo diferencial de PIDs cada 2 s (2–4 ms de CPU) cubre:
- La app protegida se cerró y se volvió a abrir → re-bloqueo automático (requisito 8 y criterios 11–12).
- La app murió → limpieza de registros de ventanas huérfanas.

### Bloqueo de entrada (opcional, activo por defecto)
`EnableWindow(hwnd, false)` sobre la ventana oculta. Es redundante mientras la ocultación funcione, pero cubre la ventana temporal entre "la app se re-muestra" y "el vigilante reacciona". Se restaura al desbloquear.

### Superficie de PIN
La ventana de bloqueo (`LockScreenWindow`) **no es el mecanismo de ocultación**: es sólo la interfaz para introducir el PIN. Se muestra al pulsar "Desbloquear" desde la app o la bandeja, y cuando alguien intenta **relanzar** una app bloqueada (sus ventanas se ocultan antes de pintarse y se ofrece el PIN).

---

## 1.4 Comportamiento esperado con navegadores (requisito 23)

| Navegador | Modelo de procesos | Con la ventana oculta |
|---|---|---|
| Chrome | 1 proceso *browser* (dueño de los HWND) + N *renderers* sin ventanas visibles | Audio OK, descargas OK, pestañas vivas OK. Los timers de pestañas en segundo plano se ralentizan por política de Chromium, no por AppLock. |
| Edge | Idéntico (Chromium) | Igual que Chrome. |
| Firefox | 1 proceso padre con los HWND + procesos de contenido | Audio OK, descargas OK. Firefox es algo más insistente re-mostrando su ventana principal tras `SW_HIDE`; el vigilante lo reimpone. |

Como el emparejamiento se hace por **ruta del ejecutable**, todos los procesos hijos quedan cubiertos automáticamente sin configuración extra.

---

## 1.5 Lo que esta técnica NO puede garantizar (honestidad técnica)

1. **Procesos elevados.** Si Chrome corre como administrador y AppLock no, `SetWinEventHook`, `ShowWindow` y `SetWindowPos` sobre sus ventanas **fallan** por UIPI (aislamiento de privilegios de la UI). Solución: ejecutar AppLock elevado, o aceptar que esas apps no son gestionables. AppLock lo detecta y lo señala en la UI.
2. **Otra cuenta de usuario / otra sesión.** AppLock sólo ve su propia sesión interactiva.
3. **Modo seguro o arranque desde otro sistema.** El bloqueo no existe fuera de la sesión de Windows.
4. **Administrador local.** Puede matar AppLock, borrar la clave `Run` o restaurar las ventanas con cualquier utilidad de terceros. El *guardian* es un obstáculo, no una barrera.
5. **Captura remota** (RDP ya conectado, software de grabación). Fuera de alcance.
6. Este producto es una **barrera de conveniencia frente a alguien que se sienta un momento en tu silla**, no un control de acceso criptográfico.

Ver `docs/05-seguridad-limitaciones.md` para el modelo de amenazas completo.
