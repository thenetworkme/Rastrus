# Rastro

Registra cuánto tiempo usas cada app y con qué ventana, sin grabar la pantalla ni el teclado. Para usarlo entras con GitHub, y tus sesiones, tareas y perfil se copian en tu cuenta; los títulos de ventana y el tiempo por app no salen de tu PC. La ventana usa una dirección local (127.0.0.1) con una clave que cambia cada vez y que se cierra con ella.

## Instalar
Necesitas Windows 11 o Windows 10 (1809 o posterior) de 64 bits. No hace falta instalar .NET ni ser administrador.

1. Entra en [la última versión](https://github.com/thenetworkme/Rastrus/releases/latest) y descarga `Rastro-<versión>-instalador.exe`.
2. Ábrelo. Como el instalador no está firmado, Windows puede mostrar «Windows protegió su PC»: pulsa **Más información > Ejecutar de todas formas**.
3. Elige si Rastro empieza con Windows y termina. Se abre la ventana, y desde entonces lo tienes en el menú Inicio y junto al reloj.

- **Actualizar:** Rastro busca versiones nuevas cada 6 h y las descarga solo. Cuando una está lista, aparece **Actualizar** en el Feed y en el menú del ícono; púlsalo y Rastro se cierra, se actualiza y vuelve a abrirse. Con una sesión en marcha espera a que la termines. También puedes descargar el instalador nuevo y abrirlo encima: cierra Rastro por ti (si hay una sesión en marcha, la termina y la guarda) y conserva tus datos.
- **Desinstalar:** Configuración > Aplicaciones > Rastro. Tus datos se quedan en `%LOCALAPPDATA%\Rastro`; borra esa carpeta si no los quieres.
- La versión instalada aparece al final de tu perfil.

### Linux (en pruebas)

Para Linux Mint, Ubuntu, Debian y parecidos, de 64 bits y con **X11**. Con Wayland solo ve las apps que usan X11.

- **`.deb`**: ábrelo con doble clic o usa `sudo apt install ./rastro_<versión>_amd64.deb`. Queda en el menú de aplicaciones. Al actualizar pide tu contraseña.
- **AppImage**: no se instala. Dale permiso de ejecución (`chmod +x Rastro-x86_64.AppImage`) y ábrela. Al actualizar se reemplaza a sí misma, sin contraseña. Si el equipo no tiene WebKitGTK 4.1, la ventana se abre en el navegador.

Los dos usan los mismos datos, en `~/.local/share/rastro`, que se conservan al quitar Rastro. Los navegadores basados en Chromium empiezan sin guardar títulos, porque sus ventanas privadas no se distinguen de las normales; se cambia en `config.json`.

## Uso
- Abre **Rastro** desde el menú Inicio. Aparece un ícono en blanco y negro junto al reloj (puede estar en la flecha `^`).
- **Clic izquierdo:** abre la ventana de Rastro. **Clic derecho:** iniciar o terminar sesión, reporte del mes, pausar el registro, iniciar con Windows, carpeta de datos y salir.
- **Reporte del mes:** el detalle por títulos y categorías, en un archivo por mes (`reporte-2026-12.html`) que se actualiza cada vez.

## Sesiones
Rastro registra todo el día. Una sesión marca además el rato en que trabajas a propósito, y es lo que cuenta para la meta, los récords y la racha.

- Se inicia desde la píldora, la ventana o el menú. La píldora, siempre visible arriba al centro, pasa a mostrar el reloj; la flecha abre un panel con sus pestañas: **Sesión** (tiempo en sesión y apps de hoy, siguiente tarea, proyecto, ganancias de hoy y pomodoro), **Tareas** y **Sonido**. Se arrastra a los lados y no aparece con apps a pantalla completa.
- Tras 6 s sin el mouse encima se esconde y deja una minibarra en el borde superior. Con sesión muestra el ícono de la app al frente y el tiempo en minutos, con un punto azul en marcha y gris en pausa; sin sesión es solo una línea oscura. Detén el mouse sobre ella y la píldora vuelve. La chincheta del panel lo deja fijo.
- Se pausa sola si te ausentas 3 min, bloqueas o suspendes la PC, descontando desde tu última actividad, y sigue al volver. Tras más de 1 h de ausencia se cierra donde quedó. Una pausa manual solo la quitas tú.
- Las de menos de 1 min no se guardan. Una sesión **larga** dura 90 min o más. La **racha** son días seguidos con al menos 10 min.
- Desde la ventana empieza con el proyecto elegido junto a **Iniciar sesión**; desde la píldora o el menú, en **Sin proyecto**. Se cambia cuando quieras.
- **Distracciones:** si en una sesión llevas 5 min seguidos en apps de distracción, la píldora y su minibarra se ponen rojas, sin avisos ni ventanas; si suena el **Sonido**, se oye de lejos. Vuelven a su color al cambiar de app. En pausa y en los descansos no cuenta. Qué apps lo son se elige en Análisis > **Apps**.
- **Carrera:** en cuanto tienes una semana anterior con al menos 1 h, la píldora muestra una pista: el fantasma es tu mejor semana y el punto azul eres tú, a la misma altura de la semana. Púlsala, o abre la pestaña **Carrera** del panel, para ver cuánto vas por delante o por detrás.
- **Pomodoro:** cuatro bloques de trabajo con descansos, y uno largo tras el cuarto. En el **Feed**, el botón **Pomodoro** elige los tiempos (25 / 5, 50 / 10 o los tuyos) y, si lo dejas encendido, todas las sesiones empiezan con él. Para una sola sesión, inícialo con el cronómetro de la píldora o, con una sesión en marcha, desde el panel. La píldora muestra lo que falta; el panel, además, los bloques completados y la hora del próximo descanso. Al empezar y al terminar cada descanso la píldora se agranda y cambia de color, sale una notificación del sistema y suena una campana distinta, hasta 3 veces si no la tocas. **Avisos en el teléfono**, en ese mismo botón, los envía también a tu móvil con la app gratuita [ntfy](https://ntfy.sh): suscríbete en ella al nombre que te da Rastro. El de volver queda programado al empezar el descanso, así que llega aunque el PC se suspenda, y se cancela si te saltas el descanso. En los descansos la sesión queda en pausa, así que no suman; pulsa reanudar para saltarte uno. Si pausas o te ausentas, el bloque también se detiene.
- **Sonido:** en la pestaña **Sonido** del panel, pulsa la forma para encenderlo o apagarlo y arrástrala arriba o abajo, o usa la rueda, para el volumen. Hay tres ambientes, **Lluvia**, **Lofi** y **Noche**, que ganan capas a los 10, 25 y 50 min de sesión, y tres formas que se mueven con lo que suena, también en la píldora cerrada y en la minibarra: hilo, aro y puntos. Suena solo con la sesión en marcha: se apaga en pausa y en los descansos. Rastro lo genera en tu PC, sin internet, y recuerda lo elegido. Viene apagado. En Linux usa `pacat` o `aplay`, que casi todos los sistemas traen.
- **Si la PC se apaga de golpe** o Rastro se cierra sin terminar la sesión, se guarda sola y se pierde como máximo el último minuto. Al volver a abrirlo, la píldora y el Feed ofrecen **seguirla** durante 12 h: continúa la misma sesión y el tiempo apagado no cuenta. Si no quieres, queda terminada como estaba. Al apagar Windows o salir de Rastro con normalidad no se pierde nada.

## Feed
Lo primero que ves al abrir la ventana, al estilo de una red social pero solo para ti: nadie más lo ve.
- **Sesiones:** cada una se publica sola al terminar, con su tiempo, XP, tareas y apps. En **···** le pones texto o foto, o la ocultas; sus horas se conservan.
- **Commits:** si eliges la carpeta de tus proyectos, cada sesión muestra los commits que hiciste en ella como bloques que caen, con un color por commit. Pasa el mouse por uno para resaltarlo. Las carpetas se cambian en tu perfil, pestaña **Proyectos**. Necesita Git; solo cuenta tus propios commits y no modifica nada.
- **Ver tu día:** repite el día en unos 15 s, con una burbuja por app que crece según la usas. En el Feed, el panel **HOY** tiene **Ver hoy** y **Ver ayer**; en Análisis, vista Día, está para cualquier fecha con actividad.
- **Aviso de tu día:** a las 9 de la noche, una notificación y la píldora avisan de que tu día está listo; al pulsarlas se abre la repetición (en Linux, desde la píldora). Si hay una sesión en marcha o no estás, espera, y no avisa sin sesiones y con menos de 30 min de uso. La campana del panel **HOY** cambia la hora, entre las 5 de la tarde y las 11 de la noche, o lo apaga. Si no llegaste a verlo, al día siguiente el Feed ofrece el de ayer.
- **Publicaciones:** escribe arriba, con hasta 10 fotos si quieres (también se pueden pegar), y guarda con Ctrl+Enter. Pulsa una foto para verla en grande, pasar a las demás con las flechas o quitarla; en **···** añades más. Se pueden editar, celebrar y comentar.
- **Hashtags:** escribe `#fitness` en una publicación o en un comentario y se vuelve un enlace; al pulsarlo ves todas las que lo llevan. Da igual con mayúsculas, tildes o ñ. Los más usados salen a la derecha.
- **Buscar:** arriba, o con Ctrl+F desde cualquier parte de la ventana. Busca palabras y hashtags en tus publicaciones, comentarios y nombres de proyecto; con varias, deben estar todas. Alcanza las sesiones del último año y todas las demás publicaciones.
- Las fotos se guardan reducidas. Lo que borres se puede deshacer al momento y se elimina del todo la próxima vez que abras la ventana.

## Tipos de app y metas semanales
- **Tipos:** cada app es de enfoque (verde), neutral (gris) o distracción (rojo). Rastro marca las evidentes; el resto se cambia en Análisis > **Apps**, pulsando su cuadro de color. No afectan al XP.
- **Metas semanales:** la fila **Horas y retos** de la vista Semana reúne tu meta de horas, la de cada proyecto y los retos. Las horas van «al día» repartidas de lunes a viernes; los retos, en los siete días.

## Proyectos
No tienen página propia: el proyecto es un dato de cada sesión.
- **En la píldora:** pulsa **Proyecto** en el panel. **+ Nuevo** crea uno y lo pone en la sesión en curso. Muestra los 8 más recientes.
- **En la ventana:** pulsa el nombre del proyecto junto al botón de la sesión, o en cualquier sesión de Análisis > **Sesiones** para corregir una pasada. El menú busca, crea, renombra y quita. Renombrar también cambia las sesiones pasadas, los hábitos y las submetas. Quitar solo lo saca de la lista: sus horas se conservan y puedes recuperarlo escribiendo su nombre.

## Tareas
- Lo que no completes sigue pendiente en la siguiente sesión. Cada tarea puede tener un proyecto, y los filtros de arriba muestran solo los de uno.
- Una tarea anotada en la píldora va al proyecto del filtro o, si ves todas, al de la sesión.
- **En la píldora:** con una sesión en marcha, abre la flecha y anótala en **Sesión** o en **Tareas**. Enter guarda y deja escribir otra; Esc termina. Solo mientras escribes la píldora toma el teclado; después lo devuelve a tu app. Muestra hasta 5, y aparte las hechas en la sesión.
- **En la ventana:** en **Tareas** están todas, más las completadas de los últimos 7 días. Solo se borran las pendientes, porque las completadas cuentan para retos y logros.

## Hábitos
Para lo que quieres repetir: leer, entrenar, estudiar. Cada hábito es una ola que sube cuando cumples y baja cuando fallas, y termina en el botón de hoy.
- **Crear:** pulsa **Nuevo hábito** y elige cuántas **veces por semana**, de lunes a domingo, o en qué **días fijos**. Los días que no tocan no cuentan como fallo.
- **Automáticos:** con **Cumplirlo solo** eliges un proyecto y unos minutos, y se marca al llegar a ellos en las sesiones de ese día. Mientras, el botón muestra lo que falta. También puedes marcarlo a mano.
- **Con cantidad:** pon una meta diaria, como 8 vasos. Cada pulsación del botón suma 1 y el aro se llena; con metas de más de 15 se abre un cuadro para escribir el número. Para corregirla, pulsa «3 de 8 vasos». Un día a medias corta los días seguidos, pero baja menos la ola que uno en blanco. Si cambias la meta, también se aplica a los días pasados.
- **Corregir:** hoy y los seis días anteriores; pulsa el día en la ola. Lo cumplido con tus sesiones no se desmarca.
- **Seguidos:** días, veces o semanas. Hoy y la semana en curso no los cortan hasta que terminan. Es aparte de la racha de tus sesiones, y no da XP.
- **Archivar:** pulsa el nombre del hábito. Conserva su historial y se puede recuperar; desde **Archivados** se borra del todo.
- En el Feed, el panel **HÁBITOS DE HOY** sirve para marcarlos sin cambiar de sección. Nunca salen en tu perfil, tus cards ni tus publicaciones.

## Metas
Para lo que quieres lograr: cada meta es un anillo con un trozo por submeta, que se llena a medida que avanzas.
- **Crear:** pulsa **Nueva meta** y responde cuatro preguntas: qué quieres lograr, cómo sabrás que lo lograste, qué pasos te llevan ahí y qué harás cuando algo te frene. Lleva fecha de inicio y, si quieres, fecha final; cada submeta también puede tener la suya. Si no sabes cómo medirla, el formulario da ideas.
- **Submetas:** hasta 8, en orden. La primera sin terminar es la de ahora, y **Anotarla en Tareas** la pone entre tus pendientes.
- **Cómo se miden:** a mano; con un número que anotas, que puede subir o bajar; con las horas o las tareas de un proyecto; con las semanas que cumples un hábito; o con lo que ganas al mes, durante los meses seguidos que elijas. Las horas, tareas, semanas y ganancias se cuentan solas desde que empieza la meta.
- **Hasta 6 activas:** las demás esperan en **Más adelante**. Puedes pausar una meta, darla por lograda o recuperarla; para borrarla, antes hay que sacarla de las activas.
- **Revisión semanal:** cada domingo Rastro pregunta, meta por meta, qué te frenó y si sigues, ajustas o pausas. El aviso llega a la hora del de tu día y no dice el nombre de ninguna meta.
- El ojo de **Ganancias** también oculta aquí los montos. Las metas nunca salen en tu perfil, tus cards ni tus publicaciones, y no dan XP.

## Ganancias
Para anotar lo que ganas o pierdes cada día, venga de donde venga: trabajo, inversiones, cripto, apuestas o lo que quieras.
- **Anotar:** pulsa un día del calendario, elige **Ganancia** o **Pérdida**, escribe el monto y de dónde viene. La nota es opcional. Con una sesión en marcha también puedes anotar lo de hoy desde la píldora, en **Sesión**.
- **El calendario:** cada día es una ola, verde si ganaste y coral si perdiste. **Año** junta los doce meses en una sola. Los orígenes de arriba muestran solo lo de uno.
- **Quitar:** pulsa el día y la × de la fila; el aviso permite deshacerlo.
- El ojo oculta los montos en la ventana y en la píldora. Nunca salen en tu perfil, tus cards ni tus publicaciones, ni con la píldora cerrada.

## Perfil
Reúne lo que antes estaba en Progreso y Mi año.
- **Editar perfil:** nombre, biografía y enlaces (Instagram, LinkedIn, GitHub y tu web), que se abren en tu navegador. La foto y el banner se cambian pulsándolos o en **···**, donde también está el tema claro u oscuro. El nombre inicial es el usuario de Windows.
- **Vitrina:** tus tres logros más recientes.
- **Pestañas:** Actividad (tus publicaciones), Enfoque (la ciudad de tus últimos 12 meses, totales, calendario del año y apps más usadas), Cards, Proyectos, Logros (con los retos de la semana) y Temporadas (las ligas y cada mes, con la más alta que alcanzaste).

- **Ciudad:** cada mes es un barrio y cada día con sesiones, un edificio: más alto con más horas y del color de su proyecto. Los días de descanso son árboles. De noche se encienden más ventanas en los días que trabajaste entre las 20:00 y las 6:00.

## Cards semanales
Cada semana con sesiones, de lunes a domingo, tiene su card en tu perfil, pestaña **Cards**, con su XP, horas y racha. Se dibuja con tus días y toma el color de la liga que alcanzaste con las horas de esa semana.
- **Diseño:** elige **Órbita** (un anillo por día, que se cierra con 8 h), **Relieve** (una cresta por día, según a qué horas trabajaste) o **Sello** (un pétalo por día). Se aplica a todas y puedes cambiarlo cuando quieras; la elección se queda en este PC.
- La de la semana actual va cambiando. Al terminar, el Feed avisa de que está lista.
- Se ven las del último año. Pulsa una para verla en grande.

## XP, ligas y logros
- **XP:** 1 por minuto en sesión, 20% más si la sesión dura 90 min o más, y 100 por cada reto cumplido. Cada sesión suma además hitos: 10 XP a los 25 min, 20 a los 50, 30 a los 90, 40 a las 2 h, 50 a las 3 h y 60 a las 4 h.
- **Ligas:** según tus horas en sesión de los últimos 7 días: Bronce, Plata (10), Oro (20), Platino (30), Diamante (40) y Leyenda (50).
- **Niveles:** pasar del nivel N al siguiente cuesta N × 100 XP.
- **Retos:** tres por semana, de lunes a domingo, que rotan cada tres semanas.
- **Logros:** hitos permanentes de duración, racha, horas y tareas.
- Nada de esto se guarda aparte: se calcula con tus sesiones y tareas. Las reglas están en `src/Progress.cs`; si las cambias, también cambia lo ya ganado.

## Tokens de Claude Code
La fila **Claude Code** de Análisis muestra los tokens del día, la semana o el mes por carpeta y por modelo. También salen al pasar el mouse por cada día de la gráfica.

- Salen de los registros que Claude Code guarda en `%USERPROFILE%\.claude\projects` (o en `CLAUDE_CONFIG_DIR`). Rastro solo guarda los números, el modelo, la carpeta y la fecha; nunca tus conversaciones.
- El total suma lo que Claude escribió y lo que leyó por primera vez. Lo releído de caché va aparte porque es casi todo el volumen y lo taparía.
- Se leen solo con la ventana abierta, y cada vez solo lo nuevo. Ábrela de vez en cuando: Claude Code borra sus registros antiguos, pero lo que Rastro ya leyó se conserva.
- Solo cuenta Claude Code en esta PC, no claude.ai. `claude-mem` es un complemento que trabaja por su cuenta.

## Tokens de IA en el Feed
El panel de la derecha suma los tokens de Claude Code y Codex de los últimos 7 días, con una onda por día. Pasa el mouse por un logo para ver solo ese programa y lo que te queda de su límite de 5 horas y del semanal. El aro del logo sigue al que esté más cerca de agotarse y se pone rojo por debajo del 20 %. El que tenga 0 no aparece, y sin ninguno se oculta el panel.

- Codex se lee de `%USERPROFILE%\.codex` (o de `CODEX_HOME`). Igual que con Claude Code, solo se guardan los números, el modelo, la carpeta y la fecha, lo releído de caché no se suma, y nada sale de tu PC.
- Los límites son porcentajes, porque ninguno guarda cuántos tokens quedan, y son de la última vez que usaste cada programa en esta PC. Los de Codex salen de sus registros. Claude Code solo se los da a su barra de estado: para verlos, tu script debe guardarlos en `%USERPROFILE%\.claude\statusline\.usage-cache.json` como `{"fiveHour":31,"fiveHourResets":<ms>,"sevenDay":35,"sevenDayResets":<ms>}` (usado en %, y la hora en milisegundos). Sin ese archivo, Claude sale sin aro.
- Solo cuenta lo usado en esta PC. Codex comprime sus sesiones de hace más de una semana y esas ya no se leen, pero lo leído antes se conserva.
- Los logos son marcas de sus dueños y solo identifican cada programa. Vienen de [Lobe Icons](https://github.com/lobehub/lobe-icons) (licencia MIT, en `src/logos`).

## Categorías del reporte mensual
Agrupan el tiempo del reporte por app o título y no dependen de los proyectos de tus sesiones. Se definen en `config.json`, en `categorias`. Gana la primera que coincide, así que pon las específicas antes que las generales:

    { "nombre": "Payroll", "titulos": ["payroll"] },
    { "nombre": "Comunicación", "apps": ["discord", "ms-teams"], "enfoque": false }

- `titulos` busca texto en el título de la ventana y `apps` usa el nombre del .exe. Si pones ambos, deben coincidir los dos.
- Se aplican al abrir el reporte, también a lo que ya estaba guardado y a los meses pasados.
- **Bloque de enfoque:** 25 min o más en la misma categoría, o en la misma app si no tiene categoría, con interrupciones de hasta 1 min. `"enfoque": false` excluye una categoría.
- **Comparación:** hoy se compara con ayer hasta la misma hora. Solo aparece si hay datos del periodo anterior completo.

## Qué cuenta
- **En uso:** solo la ventana al frente. Los tramos de menos de 1 s se descartan.
- **Abierta:** minutos con alguna ventana abierta mientras la PC está desbloqueada, aunque esté minimizada.
- **Ausencia:** tras 3 min sin teclado ni mouse se descuenta desde tu última actividad, salvo que algo mantenga la pantalla encendida (video, llamada). Esa señal es de todo el sistema: un video de fondo también evita la pausa.

## Cuenta y sincronización
La primera vez, Rastro te pide entrar con GitHub en tu navegador y elegir tu meta semanal. Sin cuenta no se puede usar la ventana ni iniciar sesiones; el registro de apps funciona igual y se queda en tu PC. Si la sesión caduca no pierdes el acceso: vuelve a entrar desde tu perfil, en **···** > **Cuenta y sincronización**. Rastro nunca ve tu contraseña, y de GitHub solo recibe tu perfil y tu correo. Tus datos se copian en la nube (Supabase) y aparecen en tus otros PC.
- **Se sube:** sesiones terminadas, tareas, proyectos, metas semanales, perfil, publicaciones, comentarios y sus fotos, tus ganancias con sus notas, y tus hábitos con los días marcados y sus cantidades, y tus metas con sus submetas.
- **Se queda en tu PC:** títulos de ventana, tiempo por app, tipos de app, tokens y límites de Claude Code y Codex, los commits y sus carpetas, y `config.json`.
- **Cuándo:** al terminar una sesión, cada 15 min, y al abrir la ventana y cada 5 min mientras siga abierta. Una vez dentro, sin internet todo funciona igual y se sube después.
- **Si cambias lo mismo en dos PC** antes de sincronizar, queda lo del último que sincronice.
- **Cerrar sesión** deja de sincronizar, conserva lo de ambos lados y te devuelve a la entrada. **Cerrar sesión en todos los PC** hace lo mismo en todos, útil si pierdes uno: los demás dejan de sincronizar en una hora como máximo, pero conservan lo que ya tenían guardado. **Borrar cuenta** elimina todo lo de la nube, no lo de tus PC.
- Cada copia de Rastro se une a una sola cuenta. Para usar otra, borra antes la primera.

## Datos y privacidad
Rastro no tiene telemetría. Sin cuenta no se conecta a internet; con ella, solo a su proyecto de Supabase y a GitHub, de donde descarga las versiones nuevas sin enviar ningún dato tuyo. Si activas los avisos en el teléfono, también a ntfy.sh, que solo recibe el nombre al azar de tu canal y textos como «Hora de descansar»; quien sepa ese nombre puede leerlos. Cada usuario de Windows tiene sus propios datos.
- **En la nube:** cada cuenta solo puede leer y cambiar lo suyo, y las fotos son privadas. Viaja cifrado, pero no de extremo a extremo: quien administra el proyecto de Supabase podría leerlo.
- **Tu sesión** se guarda cifrada con tu usuario de Windows; copiar los archivos a otro PC no sirve para entrar.
- **Carpeta cerrada:** solo entran tu usuario, Windows y los administradores del PC.
- **Ventana sin internet:** solo puede hablar con Rastro, en tu propio PC; con la nube habla el programa, no la página. Si pulsas un enlace de tu perfil, se abre en tu navegador.
- **Actualizaciones:** solo se instalan si llevan la firma de Rastro, así que no basta con entrar en la cuenta de GitHub que las publica para colar otra cosa.
- **Instalador:** no contiene datos de nadie; cada instalación empieza vacía.

Todo está en `%LOCALAPPDATA%\Rastro`, sin cifrar: `rastro.db`, `iconos`, `fotos` (las del feed), `reporte-AAAA-MM.html`, `config.json`, `ventana` (archivos internos de WebView2) y `errores.log` si hubo fallos. Para borrar todo, sal de la app y elimina la carpeta.

En `config.json` puedes excluir apps u ocultar títulos; se aplica en un minuto. Si el archivo tiene un error, no se guarda ningún título hasta que lo corrijas.

Brave viene sin títulos porque sus ventanas privadas no se distinguen de las normales. Para guardarlos, quita `"brave"` de `sinTitulo`. Las ventanas InPrivate de Edge sí se detectan.

## Desarrollo
### Empezar
Necesitas Windows, [Git](https://git-scm.com) y el [SDK de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Sirve cualquier editor. En PowerShell:

    git clone https://github.com/thenetworkme/Rastrus
    cd Rastrus
    dotnet run --project tests
    dotnet run --project src -- --data "$env:TEMP\rastro-dev" --open

Para ir más rápido, `dotnet run --project tests -- 1/4` pasa una de cada cuatro pruebas; las cuatro partes pueden ir a la vez.

Con `--data` trabajas en una carpeta de datos aparte: no toca tus datos reales y puede estar abierta a la vez que tu Rastro instalado. Para ver un cambio, sal de esa copia desde su ícono junto al reloj y vuelve a ejecutar el último comando.

La ventana usa WebView2, que ya viene en Windows 11; si falta, la página se abre en el navegador.

### Cómo está hecho
C# sin WinForms ni WPF: API de Windows directa, SQLite del propio sistema y una sola página web. Son dos procesos: el principal registra el tiempo y muestra la píldora; el de la ventana se abre solo cuando la usas y le envía las órdenes.

| Archivo | Qué hace |
| --- | --- |
| `src/Program.cs` | Arranque, opciones, ícono junto al reloj y órdenes |
| `src/Tracker.cs`, `src/WindowInfo.Windows.cs` | Qué app y ventana está al frente |
| `src/Session.cs`, `src/Pomodoro.cs`, `src/Distraction.cs`, `src/Race.cs` | Sesiones: pausa, ausencia y cierre; bloques y descansos; aviso de distracción; carrera contra tu mejor semana |
| `src/Pill.cs`, `src/Pill.Windows.cs`, `src/Canvas.Windows.cs` | La píldora y su panel, y cómo se dibujan |
| `src/Sound.cs`, `src/Synth.cs`, `src/Shape.cs`, `src/Speaker.Windows.cs`, `src/Chime.cs` | El sonido de las sesiones: cuándo suena, cómo se genera, la forma que se mueve con él y la salida de audio; y la campana del pomodoro |
| `src/Recap.cs` | Cuándo avisar de que tu día está listo |
| `src/Phone.cs` | Los avisos del pomodoro en el teléfono, con ntfy |
| `src/Money.cs` | Leer y escribir los montos de Ganancias |
| `src/Habits.cs` | Reglas de los hábitos: qué días tocan, cuáles se cumplieron, los seguidos y la ola |
| `src/Aims.cs` | Reglas de las metas: qué se acepta, cómo avanza cada submeta y cuándo toca revisarlas |
| `src/Store.cs` | Base de datos, y las columnas nuevas al actualizar |
| `src/Update.cs` | Buscar, comprobar y descargar versiones nuevas |
| `src/Cloud.cs` | Cuenta y conexión con Supabase |
| `src/CloudStore.cs` | Qué se sube, y cómo se une lo que llega |
| `src/ClaudeUsage.cs`, `src/AgentUsage.cs` | Tokens de Claude Code y de Codex, y sus límites |
| `src/Progress.cs` | Reglas de XP, niveles, ligas, retos y logros |
| `src/Summary.cs` | Los datos que recibe la ventana |
| `src/AppWindow.cs`, `src/Host.Windows.cs` | Servidor local de la ventana, y la ventana misma |
| `src/ventana.html` | Toda la interfaz de la ventana: estilos, marcado y código |
| `src/Report.cs`, `src/report.html` | Reporte del mes |
| `src/*.Windows.cs` | Lo que solo existe en Windows |
| `linux/` | Lo mismo para Linux, con GTK, Cairo y X11. El resto de `src/` es común |
| `tests/Program.cs` | Las pruebas, sin librerías: cada una es un `Test("nombre", …)` |

Un dato nuevo en la ventana suele pasar por `Store.cs` (guardarlo), `Summary.cs` (enviarlo), `ventana.html` (mostrarlo) y `AppWindow.cs` (recibir los cambios).

### Linux

Se compila desde Windows o Linux y no necesita .NET instalado donde se use:

```
dotnet publish linux -c Release --self-contained -o publish/linux
```

Copia la carpeta al equipo con Linux, y allí: `chmod +x rastro && ./rastro`. Necesita `libwebkit2gtk-4.1-0` y `libxss1`. Las opciones son las mismas que en Windows.

Las pruebas con las piezas de Linux: `dotnet publish tests -p:Linux=true --self-contained -o publish/pruebas` y ejecutar `Tests` en Linux.

### Opciones de `Rastro.exe`
| Opción | Efecto |
| --- | --- |
| `--data <carpeta>` | Usa otra carpeta de datos |
| `--open` | Abre también la ventana |
| `--report` | Crea el reporte del mes y termina; con `--no-open`, sin mostrarlo |
| `--sync` | Sincroniza una vez y termina; sin cuenta no hace nada |
| `--update` | Busca y descarga una versión nueva, sin instalarla, y termina |
| `--quit` | Cierra esta misma copia de Rastro (la usa el instalador) |

### Nube
La dirección y la clave de `src/Cloud.cs` son públicas por diseño: lo que protege los datos son las reglas RLS de la base, que no se publican en este repositorio. La clave secreta (`service_role` o `sb_secret_…`) no debe estar nunca en este repositorio ni en la app.

- **Cambiar la base:** añade una migración nueva; no edites las ya aplicadas. Una tabla nueva no es accesible hasta que le des permisos, y necesita RLS.
- **Subir un dato más:** añádelo a la tabla, a `CloudTables` y a `CloudRows` y `Apply`, en `src/CloudStore.cs`. Avisa también en el diálogo de la cuenta y arriba, en este archivo.
- **Entrar con GitHub:** necesita una OAuth App en GitHub con la dirección de vuelta `https://jprrimmvpiwxzupgkbur.supabase.co/auth/v1/callback`, sus claves en Authentication > Sign In / Providers > GitHub, y `http://127.0.0.1:*/**` en Authentication > URL Configuration > Redirect URLs. El secreto va solo en el panel de Supabase.

### Publicar una versión
Las versiones siguen `MAYOR.MENOR.PARCHE`: parche para arreglos y menor para funciones nuevas. Mientras empiece por 0, la app está en desarrollo.

1. Cambia `<Version>` en `src/Rastro.csproj` y haz commit.
2. Crea el instalador desde PowerShell. El script pasa las pruebas, publica la app con .NET incluido y deja `dist\Rastro-<versión>-instalador.exe` y `dist\version.json`, firmado con `%USERPROFILE%\.rastro\firma.key`. La primera vez descarga Inno Setup dentro de `obj`, sin instalarlo.

       .\instalador\crear.ps1

3. Crea el `.deb` y la AppImage, con WSL y sin instalar nada en él. También pasa las pruebas en Linux y firma cada uno. Con `-Distro` se elige otra distribución.

       .\instalador\crear-linux.ps1

4. Súbelos con la [CLI de GitHub](https://cli.github.com):

       git push
       gh release create v<versión> dist\Rastro-<versión>-instalador.exe dist\version.json dist\rastro_<versión>_amd64.deb dist\version-deb.json dist\Rastro-x86_64.AppImage dist\version-appimage.json --title "Rastro <versión>" --generate-notes

Sube siempre los seis archivos: sin su `version*.json`, los Rastro instalados con ese paquete no se enteran de la versión nueva.

Guarda una copia de `firma.key` en un lugar seguro y no la subas a ningún repositorio. Si se pierde, las copias instaladas dejan de aceptar actualizaciones y hay que instalar a mano una versión con otra clave.

### Ícono y letra
El ícono se genera con `maqueta/hacer-iconos.html`: `src/rastro.ico` llega a 256×256, el máximo de Windows, y `maqueta/rastro-1080.png` y `maqueta/rastro.svg` son las versiones grandes. La letra es DM Sans (licencia OFL, en `src/letra/OFL.txt`).
