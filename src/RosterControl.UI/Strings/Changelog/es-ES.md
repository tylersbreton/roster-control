# Novedades

Las notas de las versiones recientes en español. Las versiones que no están aquí se muestran en inglés (CHANGELOG.md).

## 1.17.0

- **Tus partidas** — añade tu Riot ID y tu región en *Configuración → Cuenta de Riot* (sin contraseña ni inicio de sesión de Riot) y la nueva página **Historial de partidas** muestra tus partidas recientes de clasificatoria solo/dúo, clasificatoria flexible, reclutamiento normal y ARAM: el resultado, tu campeón, KDA, CS, objetos, runas y rival de línea, con la tabla de resultados completa a un clic. Un resumen muestra tu historial, tu KDA promedio y tus campeones más jugados, y puedes filtrar por cola, rol y campeón. Las partidas se actualizan al abrir la app, al pulsar *Actualizar* y, en Windows, unos minutos después de terminar una partida si la integración con el cliente de League está activada.
- **Tu propio historial en todas partes** — la página de un campeón muestra tus partidas de la Grieta del Invocador y de ARAM por separado, las tarjetas del roster muestran cuántas partidas has jugado con cada campeón en ese rol, y Enfrentamientos, Counters y Draft muestran tu historial contra los enemigos. Rosters sugiere campeones que juegas o con los que tienes mucha maestría y que aún no están en el roster. Las partidas de ARAM nunca cuentan para tus estadísticas de la Grieta del Invocador.
- **Cronología de cada partida** — al abrir una partida en Historial de partidas se carga su cronología (solo entonces, y una vez): tu CS y tu oro frente a tu rival de línea a los 10 y 15 minutos, tu ventaja de oro minuto a minuto, tu orden de habilidades y tus objetos en el orden en que los compraste.
- **Rango** — una nueva página en *Mi historial* muestra tu rango actual y grafica tus PL a lo largo del tiempo. Riot solo da tu rango actual, así que el historial empieza cuando conectas tu cuenta; los ascensos y descensos también aparecen en Notificaciones. Un cambio de PL formado por varias partidas jugadas mientras la app no estaba abierta lo indica (“+48 PL · en 3 partidas”). Cada una de esas partidas recibe una parte estimada según tus ganancias y pérdidas típicas, marcada con *, para que la gráfica e Historial de partidas sigan mostrando los PL partida por partida. Tus ganancias y pérdidas típicas son la mediana de tus propios cambios de una sola partida, sin contar las victorias duplicadas ni las derrotas sin coste. Un cambio que no encaja se marca con lo que puede causarlo (protección por rol asignado automáticamente, un compañero que abandona, abandonar la selección de campeones, pérdida por inactividad), porque Riot no indica qué partidas estuvieron protegidas. Un descenso de nivel (Riot te coloca entonces con 25, 50 o 75 PL), la pérdida por inactividad y una nueva temporada se indican como tales.
- **Las copias de seguridad guardan tu historial** — con una cuenta de Riot vinculada, las copias de seguridad (archivos, las diarias y las enviadas con código) también incluyen la cuenta con su historial de PL y sus metas. Riot solo da tu rango actual, así que el historial no se podría volver a descargar en otro PC o en el iPhone. Restaurar una copia los reemplaza en el dispositivo.
- **Notificaciones** — la campana de la barra de título guarda en tu dispositivo los resúmenes de partidas (“Victoria con Ahri, 8/2/10, tu 4.ª victoria contra Zed. 3 victorias seguidas.”), los cambios de rango, un parche nuevo, una actualización de la app y las actualizaciones de Riot que fallaron. Después de un tiempo fuera, las partidas más recientes tienen un resumen cada una y el resto, una sola línea. Haz clic en una para abrirla.
- **La barra lateral en grupos** — *Preparación* (Rosters, Counters, Draft, Selección aleatoria), *Mi historial* (Historial de partidas, Rango) y *Biblioteca* (Campeones, Objetos, Runas, Estadísticas de campeones); el menú Más del iPhone sigue los mismos grupos.
- **Estadísticas** — una nueva página en *Mi historial*: tu forma (tasa de victorias en tus últimas 20 partidas y partidas por semana), tus campeones (historial, KDA, CS por minuto), cuándo juegas (por día de la semana, hora del día y partida de la sesión), y tus roles y rivales de línea, cada gráfica con una conclusión en una línea. Una lista Jugaste con muestra a quienes estuvieron en tu equipo en dos o más partidas y su historial juntos; haz clic en uno para ver esas partidas.
- **Metas** — ponte un rango que alcanzar (con las partidas que faltan según tu tasa de victorias reciente), una estadística o una tasa de victorias en tus últimas partidas (para un campeón, rol o cola si quieres), o un hábito de juego (como máximo tantas partidas al día, o parar después de tantas derrotas). El progreso y una gráfica en la página Rango, un resumen en Estadísticas y un aviso cuando un hábito se te escapa.
- **Calendario y tus propias builds** — Historial de partidas muestra un calendario de los días que jugaste, verde para los días ganados y rojo para los perdidos; haz clic en un día para ver sus partidas. La pestaña Builds de un campeón muestra lo que de verdad construiste en tus partidas, con tu historial, y *Guardar como build* conserva una.
- **Privacidad** — tus partidas vienen de Riot a través del servidor de Roster Control, que guarda cada partida que descarga (los Riot ID de los jugadores, los campeones y los resultados) para descargarla una sola vez, y nunca registra quién la pidió. Quitar la cuenta en Configuración borra las partidas guardadas en tu dispositivo. El sitio web ahora tiene Términos del servicio, y la política de privacidad incluye los Riot ID. Un jugador puede pedir que se quite su Riot ID de las partidas del servidor: se reemplaza por “Eliminado por el usuario”.
- Los campeones cuya ilustración ancha no publica Riot, como Fiddlesticks, ahora muestran su ilustración normal en la página del campeón y en Selección aleatoria en lugar de un espacio vacío.

## 1.16.0

- **El Draft sigue al cliente de League (Windows)** — activa *Configuración → Integración con el cliente de League* (está desactivada hasta que lo hagas; la app pregunta una vez) y la página de Draft se llena sola con tu selección de campeones: selecciones, vetos, los roles de tu equipo, los campeones que tus compañeros están mostrando (atenuados) y los cambios de orden, de rol y de campeón. Cuando empieza una selección de campeones, la página de Draft pregunta si seguirla; en otras páginas, un aviso ofrece abrirla. Haz clic en un compañero para ver las mejores opciones para su rol entre todos los campeones, y en ti para volver a tu pool. Solo cuentan los drafts de la Grieta del Invocador (clasificatorias, normal de draft, Clash); ARAM y los demás modos se ignoran. Solo lee: Roster Control nunca hace clic ni cambia nada en el cliente, y nada sale de tu ordenador.

## 1.15.1

- **Roster Control en iPhone y iPad** — la app ya está en el App Store, gratis (iOS 15 o posterior). Para pasar tu roster, envíalo con un código para compartir (*Compartir…* en el menú del roster) y escanea su código QR con la cámara del iPhone, o envía todos tus datos con *Configuración → Copia de seguridad y restauración → Enviar con un código…*. En iPhone y iPad, las propinas de *Configuración → Apoyar el desarrollo* ya están disponibles.

## 1.15.0

- **Propinas en iPhone y iPad** — *Configuración → Apoyar el desarrollo* ahora ofrece una propina pequeña, mediana o grande a través del App Store. Las propinas no desbloquean nada: todo sigue siendo gratis. En Windows sigue abriendo GitHub Sponsors.

## 1.14.1

- **Teléfonos y tabletas** — el texto que se salía por el borde derecho de la pantalla ahora pasa a la línea siguiente (el aviso de daño del Draft, las partidas y el cambio de la pestaña Meta, la nota de OP.GG en Counters y la línea de patrocinio en Configuración), y la prioridad de una tarjeta del roster se acorta en lugar de quedar debajo de su tasa de victoria. Quitar un ban o un enemigo ya no tapa al campeón con un botón × grande, las fechas de la gráfica Meta ya no se superponen en chino, japonés y coreano, y al abrir un campeón en su pestaña Meta las pestañas se desplazan hasta ella.
- **Idiomas** — los grupos por rol de un roster nuevo (Top, Jungla, etc.) se nombran en el idioma de la app, y las etiquetas *esperado* y *general* del Draft ahora están traducidas.

## 1.14.0

- **Idiomas** — Roster Control ahora habla inglés (EE. UU. y Reino Unido), español (España y Latinoamérica), portugués de Brasil, francés, coreano, chino simplificado y tradicional, y japonés. Empieza en el idioma de tu dispositivo (en inglés si no es uno de estos); cámbialo en *Configuración → Pantalla → Idioma*. Los nombres y descripciones de campeones, objetos, runas y habilidades llegan en el mismo idioma con las traducciones oficiales de Riot, y buscar por nombres y apodos en inglés sigue funcionando.
- **Enviar comentarios** — *Enviar comentarios…*, al final de la Configuración, reporta un error o sugiere una idea. Se convierte en un issue en la página de GitHub del proyecto que puedes seguir, con la versión de la app y el dispositivo adjuntos. Puedes añadir el registro reciente de la app (sin tu nombre ni tus carpetas) y un correo para recibir respuesta, que se mantiene privado y nunca aparece en GitHub.

## 1.13.0

- **Compartir con un código** — *Compartir…* en el menú del roster ahora tiene **Obtener un código**: un código como `K7QM-4XPA` (y un código QR) que un amigo, o tú en otro ordenador, introduce con *Introducir un código para compartir…* en el menú del roster para añadir el roster. Un código funciona una sola vez, durante 30 minutos. Lo que lleva se cifra en tu ordenador con el código como clave, así que el servidor nunca ve el código ni nada que pueda leer. Compartir un archivo sigue funcionando como antes.
- **Pasa todo a otro dispositivo** — *Configuración → Copia de seguridad y restauración → Enviar con un código…* envía todos tus datos de la misma forma. Al introducir el código en el otro dispositivo, pregunta antes de reemplazar sus datos y guarda primero una copia de seguridad.

## 1.12.2

- **Añadir campeones a un grupo** — hacer clic en un campeón que ya está en el grupo lo vuelve a quitar, así puedes corregir un clic equivocado en el selector. Los campeones que ya están en el grupo aparecen resaltados.
- El menú contextual de una tarjeta del roster muestra una marca junto a su prioridad actual.

## 1.12.1

- El cambio bajo el porcentaje de victoria de la pestaña Meta muestra centésimas de punto, como el gráfico: una subida de 0.03 puntos ya no dice "Sin cambios".

## 1.12.0

- **Ventanas estrechas** — la ventana ahora puede ser tan pequeña como 420 × 520, para ponerla junto al juego o en una esquina de la pantalla. Las páginas se reorganizan: por debajo de 1100 píxeles de ancho la barra lateral se vuelve una fila de íconos, y por debajo de 600 las pestañas pasan abajo, las columnas se apilan y los paneles laterales se abren desde la parte inferior.
- **El gráfico de la pestaña Meta se acerca** — los porcentajes de victoria suelen moverse por décimas de punto, así que el gráfico ahora se ajusta a cuánto cambiaron y el movimiento se ve. Un porcentaje que no se ha movido conserva la escala amplia con la línea del 50%.
- **Cambio en todo el gráfico** — el cambio bajo el porcentaje de victoria ahora es desde el primer día mostrado (hasta 30 días), no desde ayer. Dice "Sin cambios" cuando se redondea a cero, y las bajadas se muestran en rojo (antes aparecían en verde).
- La primera fecha del gráfico ya no se encima con el porcentaje inferior.
- **Selección aleatoria** elige entre todos los campeones cuando ninguno de tus grupos tiene campeones todavía, y vuelve a tus grupos en cuanto agregas algunos.
