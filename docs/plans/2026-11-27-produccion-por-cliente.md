# Producción por cliente: una instalación por empresa

Estado: **T1 a T8 hechas.** T1 a T5 el 2026-11-27, con la primera instalación de producción publicada; T6 y T7 (el consumo en el backend) el mismo día, y T8, la pantalla, el 2026-12-02 ([AB-19](https://ezequielellena0003.atlassian.net/browse/AB-19)), con los precios del modelo cargados y el cambio de mes mirado en dev y en producción. Lo que falta está en [lo que sigue](#lo-que-sigue-2026-12-06). La receta para usarlo está en [producción por cliente](../deploy/produccion-por-cliente.md). El titular ya tiene clientes y decidió que, mientras el multitenant
no esté terminado, cada empresa que lo contrata tenga su propia instalación en Azure. Cuando el multitenant esté listo, los
clientes pasan a él con un plan aparte. [Azure dev](../deploy/azure-dev.md) sigue siendo el ambiente para probar y romper,
con el número de prueba de WhatsApp.

## Cómo queda

```mermaid
flowchart LR
    P[Push a main] --> D[deploy.yml: pruebas, imagen y bundle]
    D --> DEV[Azure dev]
    D -.misma imagen ya probada.-> A{Aprobación del titular}
    A --> C1[Cliente 1]
    A --> C2[Cliente 2]
    R[(Registry compartido)] --> DEV & C1 & C2
```

Cada cliente es una instalación completa y aislada, igual a la de dev: su grupo de recursos, su entorno de Container Apps
con la Api y Redis, su PostgreSQL, su Storage, sus anillos de claves con `InstallationId` propio, su origen público y su
número de WhatsApp. No comparten base, caché, archivos ni claves. Borrar el grupo de un cliente lo da de baja entero.

## Decisiones

Lo que el plan fija, con la opción más simple que cumple las reglas del proyecto:

| # | Decisión | Por qué |
|---|---|---|
| PR1 | Un grupo `rg-arquitecturabase-<cliente>` por empresa, con su entorno, su Api, su Redis, su PostgreSQL B1ms y su Storage. `<cliente>` es un nombre corto en minúsculas | Aislamiento completo; el costo y la baja quedan por cliente |
| PR2 | Un solo registry, el de dev, para todos | Es la misma imagen; cada instalación la lee con su identidad (AcrPull sobre ese registry) |
| PR3 | Producción recibe **la imagen y el bundle que ya pasaron por dev**, sin volver a compilar | Lo que se publica en un cliente es exactamente lo que se probó |
| PR4 | Promoción manual: `deploy-production.yml` se corre a mano, eligiendo el cliente y la corrida verde de dev, y espera la aprobación del titular en el environment `prod-<cliente>` | Un push publica sólo en dev; un cliente cambia cuando el titular decide |
| PR5 | El paquete de dev se guarda 30 días, no 3 | Para poder promover una versión probada unos días antes |
| PR6 | Un subdominio por cliente (`<cliente>.<dominio-del-titular>`) con certificado administrado de Container Apps, gratis. Hasta tener el dominio, el FQDN de Azure | Una sola compra de dominio; el cliente puede apuntar después su propio dominio |
| PR7 | Una réplica por instalación | La limpieza de archivos todavía no tiene lease para varias réplicas (N28) |
| PR8 | Respaldos de PostgreSQL de 14 días en producción (7 en dev) | Más margen para restaurar un error de un cliente |
| PR9 | Una alerta de presupuesto y una de errores 5xx por grupo, al correo del titular | Una alerta avisa, no corta el consumo; cada cliente se ve por separado |

**Resueltas por el titular el 2026-11-27, con lo recomendado:**
- **PR10. De quién es la cuenta de WhatsApp de cada cliente.** Para los primeros, el número del cliente queda en el
  portfolio del titular: misma app de Meta y un webhook propio por número hacia su instalación, como el de
  prueba hacia la PC; `publish-azure.yml` se lo pone al publicar. Para cuando sean más, es registrarse como proveedor de tecnología (Embedded Signup):
  cada empresa conecta su propia cuenta, con su verificación y su medio de pago.
- **PR11. Con qué cuenta salen los correos.** Por defecto, la de Gmail del titular, con su cupo de unos 500 por día
  repartido con `EMAIL_DAILY_LIMIT` entre las instalaciones que la usan. Una cuenta por cliente o un proveedor
  transaccional, cuando el cupo no alcance.

**Aclarada por el titular el 2026-11-30:**
- **PR17. El nombre de cada instalación.** Cada instalación usa el nombre corto de su cliente, en minúsculas
  (`INSTALLATION=acme`). Así se llaman sus recursos de Azure y su environment `prod-<cliente>`, que se ve en el repo
  público, y así se reconoce cada una. La primera conserva el suyo y dev es la del titular. No se usa un código neutro
  (`inst01`) ni se renombra la primera, porque habría que recrearla
  ([AB-144](https://ezequielellena0003.atlassian.net/browse/AB-144)).

**Consumo por instalación (2026-11-27).** Para calcular el costo mensual de cada cliente, el titular pidió ver en su
instalación el consumo de IA y de WhatsApp. Eligió el tablero **CO1-B** del lienzo
[Consumo de IA y WhatsApp](https://claude.ai/artifact/JgHE2i54i9wFsGtcenGH1o): Configuración › Consumo, con el mes en la
dirección, un resumen arriba (IA, WhatsApp y el total si las dos van en dólares) y una zona por módulo.

| # | Decisión | Por qué |
|---|---|---|
| PR12 | La IA suma por mes y modelo los turnos que llegaron al proveedor (`ProviderSteps > 0`): pedidos, tokens de entrada y de salida, segundos de audio y los de uso desconocido. Antes de que la retención borre una conversación, sus turnos se suman a `AiUsageMonths` en la misma unidad | La retención borra los turnos a los 30 días como mucho; sin el resumen, los meses anteriores quedarían en cero |
| PR13 | El costo de la IA es una estimación con precios por modelo que carga el administrador (USD por millón de tokens de entrada y de salida, y por minuto de audio), con revisión y 409. Sin precio, el modelo no suma y la pantalla lo dice | No hay precios en el código ([reglas en Configuración](2026-11-22-reglas-a-configuracion.md)); la API de costos de OpenAI pide una clave de administrador de la organización |
| PR14 | WhatsApp muestra lo que informa Meta (`pricing_analytics` de la WABA filtrado por el número de la instalación): mensajes entregados y costo por categoría, en la moneda de la cuenta. Se lee al abrir la pantalla, sin caché ni estado guardado; si Meta no responde, la zona lo dice y ofrece reintentar | Es la fuente del cobro; leer un dato externo para mostrarlo no necesita recuperación durable ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)) |
| PR15 | Sin permisos nuevos: la zona de IA pide `ai.read` y sus precios `ai.manage`; la de WhatsApp, `settings.manage`, como su configuración | Son datos de la configuración de cada módulo, para quien ya la administra |
| PR16 | El mes es el del negocio, en la zona horaria de la Configuración general (`BusinessMonth`), como los cupos diarios | Un mes que empieza a la medianoche del negocio, no a la de UTC |

## Tareas

| # | Qué | Dónde |
|---|---|---|
| T1 | El script acepta `ACR_RESOURCE_GROUP` (registry compartido), `CUSTOM_DOMAIN` (origen público y certificado), `GITHUB_ENVIRONMENT` (`dev` por defecto; `prod-<cliente>` con el titular como revisor obligatorio), los días de respaldo, y crea las dos alertas | `docs/deploy/provision-azure.sh` |
| T2 | El job que publica pasa a un workflow reutilizable (`workflow_call`), con el environment y la corrida del paquete como entradas. `deploy.yml` lo llama para dev; `deploy-production.yml` (`workflow_dispatch`) lo llama para un cliente con el paquete de una corrida verde de dev | `.github/workflows/` |
| T3 | El paquete de dev se guarda 30 días | `deploy.yml` |
| T4 | Guía de alta, actualización y baja de un cliente, con los registros DNS, el número de WhatsApp y la primera promoción | `docs/deploy/produccion-por-cliente.md`, y las referencias en `azure-dev.md`, `azure-setup.md` y el `AGENTS.md` de workflows |
| T5 | El primer cliente: script, DNS, WhatsApp, promoción, `/health` e ingreso del administrador | Azure y GitHub |
| T6 | Consumo de IA: `AiUsageMonth` y su suma en la retención, `AiModelPrice`, `GET api/ai/usage?month=` y `PUT api/ai/usage/prices` | Módulo de IA (Domain, Application, Infrastructure, Api) y sus pruebas |
| T7 | Consumo de WhatsApp: lectura de `pricing_analytics` y `GET api/whatsapp/usage?month=` | Módulo de WhatsApp y sus pruebas |
| T8 | Pantalla Consumo igual al tablero CO1-B: resumen, zona de IA con el diálogo de precios, zona de WhatsApp y los estados del tablero «Estados» | `ArquitecturaBaseFront`, registrado en `docs/design` |

T1 a T4 se programan juntas: sin T2 no hay cómo publicar en un cliente, y sin T1 no hay cliente. T5 va cuando el titular
tenga los datos del primero. T6 a T8 van en paralelo, con los contratos fijados en este plan.

## Lo que hace el titular por cada cliente

1. El nombre corto, el subdominio y los dos registros DNS (CNAME y el TXT `asuid`) en el proveedor del dominio.
2. El correo del administrador del cliente, que va en `SEED_ADMIN_EMAIL`.
3. El número de WhatsApp: registrarlo con el código que llega por SMS o llamada, el nombre visible, las plantillas
   aprobadas y el medio de pago (según PR10).
4. Aprobar el gasto (unos USD 35 a 60 por mes por cliente, más los mensajes de WhatsApp) y cada promoción en GitHub.

## Lo que sigue (2026-12-06)

El circuito anduvo de punta a punta con la primera instalación de producción: el alta con el script, las promociones con
aprobación, el número de WhatsApp con su webhook propio (PR10), la marca y el consumo. Revisado ese día contra GitHub y
Azure, falta:

1. **Poner al día cada cliente** con «Publicar en un cliente», cuando el titular lo decida: dev cambia con cada push y un
   cliente queda en su última promoción. Antes de llevarle la fase 3 de Soporte a una instalación que ya existía, se
   vuelve a correr el script en ella, que le da el rol y el CORS de los videos
   ([despliegue](../guides/despliegue.md#soporte-las-variables-de-jira)). Soporte llega apagado hasta que el script
   reciba las variables `HELPDESK_JIRA_*`. Las dos instalaciones de producción lo tienen prendido desde el 2026-12-06
   ([AB-274](https://ezequielellena0003.atlassian.net/browse/AB-274)); falta un pedido real desde cada una.
2. **El cliente siguiente**, con la [receta](../deploy/produccion-por-cliente.md#alta-de-un-cliente), cuando el titular
   tenga [sus datos](#lo-que-hace-el-titular-por-cada-cliente). La segunda instalación de producción se creó y publicó
   el 2026-12-06 ([AB-273](https://ezequielellena0003.atlassian.net/browse/AB-273)). Le faltan su clave de IA, la
   información del negocio y, cuando el cliente lo tenga, su número de WhatsApp.
3. **El dominio propio** (PR6), cuando el titular compre el dominio; hasta entonces cada instalación usa el nombre de
   Azure.
4. **De la marca**, el logo en el PDF de una respuesta
   ([AB-269](https://ezequielellena0003.atlassian.net/browse/AB-269)) y borrar `EmailLogoUrl`
   ([AB-270](https://ezequielellena0003.atlassian.net/browse/AB-270)).
5. **Las pruebas a mano del despliegue:** que dos instalaciones no comparten nada
   ([AB-21](https://ezequielellena0003.atlassian.net/browse/AB-21)) y restaurar a un momento dado
   ([AB-14](https://ezequielellena0003.atlassian.net/browse/AB-14)).
6. **El log del sondeo vacío** ([AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271)). Los sondeos de
   WhatsApp y Formularios escriben dos líneas en cada vuelta aunque no tengan trabajo, y suman unos 340 MB de log por día
   en cada instalación. Pasados los 5 GB gratis del mes de la cuenta, Log Analytics cobra por eso unos USD 28 por mes por
   instalación, y el costo queda por encima del de la [receta](../deploy/produccion-por-cliente.md). La regla que lo
   evita ya está en [backend.md](../architecture/backend.md#validación-guardado-y-errores). El 2026-12-06 se bajó el
   log por configuración en las tres instalaciones y el titular decidió que los workers dejen de preguntar:
   [los workers esperan un aviso](#los-workers-esperan-un-aviso-av-2026-12-06).

## Fuera de este plan

- Pasar los clientes al multitenant, con sus datos: plan aparte cuando el multitenant esté listo.
- Compartir un servidor de PostgreSQL entre clientes para bajar el costo: se decide si el costo lo pide.
- Red privada para la base y Key Vault: siguen en [verificación y producción](verificacion-y-produccion.md#despliegue-y-operación).

## Marca por empresa (ME)

Estado: **el titular eligió ME1-A y ME3-B el 2026-11-27. T9 a T15 están en `main` (back y front) con sus tests en verde,
publicadas en dev y en producción, con la marca cargada a mano en producción el 2026-11-28.** Faltan:
- el logo en el encabezado del PDF de una respuesta (módulo de Formularios,
  [AB-269](https://ezequielellena0003.atlassian.net/browse/AB-269));
- borrar la columna `EmailLogoUrl` con una migración escrita a mano
  ([AB-270](https://ezequielellena0003.atlassian.net/browse/AB-270)). La de T9 la dejó porque la imagen anterior la leía
  mientras corría el bundle; hoy ninguna instalación corre una imagen que la lea.

Las escenas visuales de siempre no traen marca (la banda queda vacía, como antes) para no rehacer las ~500 capturas; las
escenas `brand-…` muestran un logo, un acento y una letra genéricos.
Lienzo:
[Marca por empresa](https://claude.ai/artifact/YKWuNW5xwL4EfSgstiMWrn).

El titular quiere que cada empresa vea el producto con su logo, sus colores y su letra. Preguntó si convenía una rama
por empresa y eligió un solo código: lo de todos va a `main` y lo de cada empresa son datos de su instalación, que
carga su administrador en Configuración › Apariencia. Así se sigue publicando la misma imagen probada en dev (PR3) y los
clientes pueden pasar al multitenant. Lo que sólo sirve a una empresa se convierte primero en una capacidad genérica
([procesos cargados a mano](2026-11-19-procesos-cargados-a-mano.md)); si no se puede, va en un repo aparte que usa la API de su
instalación, nunca en una copia de este.

Hoy cada instalación ya guarda cuatro colores, el nombre de la aplicación, el remitente y la dirección de un logo para
los correos ([Apariencia](../features/administracion.md#apariencia-global-2026-10-01)). Faltan el logo dentro de la
app, subirlo como archivo, el ícono de la pestaña y la letra. La prueba es una marca real: su logo y su paleta (azul
pizarra `#2B4150`, crema `#F6F2E9`) cargados en producción, sin código propio.

**Elegidas por el titular el 2026-11-27:**

| # | Decisión | Tablero |
|---|---|---|
| ME1-A | El logo va en la banda de arriba del menú, que hoy está vacía, y lleva al inicio. Con el menú contraído va el ícono | ME1-A · El logo arriba del menú |
| ME3-B | Un quinto color, «Acento del menú», reemplaza al acento que hoy el front deriva del color del menú (`--color-nav-accent`: la barra del ítem activo, el foco y el avatar del menú principal) y además pinta el texto del ítem activo, también contraído. Tiene que dar 4,5:1 contra el color del menú, porque pinta texto: el dominio lo valida y el `PATCH` responde 400 en `appearance.menuAccentColor`. La columna admite vacío, que significa «el derivado del menú», como hoy: así ninguna instalación cambia con la migración, y la API siempre responde el color efectivo. «Restaurar los iniciales» lo vuelve a `#D3D7D5` (el de Campo) y la comparación de un conflicto lo incluye | ME3 · ¿Alcanzan los cuatro colores? (columna B) |

Se descartaron ME1-B (el logo en la barra superior) y ME3-A (sólo los cuatro colores).

**Fijadas por el plan**, con la opción más simple que cumple las reglas:

| # | Decisión | Por qué |
|---|---|---|
| ME2 | Logo e ícono son archivos subidos en Apariencia (zona «Marca»), igual al tablero ME2. Logo: PNG o JPG apaisado, hasta 1 MB. Ícono: PNG cuadrado, desde 64 px. Se validan por su contenido, su tamaño y sus medidas en el navegador y en el servidor | Los correos necesitan PNG o JPG (Gmail no muestra SVG); un archivo propio no depende de una dirección ajena |
| ME2b | Se guardan al subirlos y al quitarlos: `POST` (como las demás subidas) y `DELETE` en `api/settings/brand/logo` y `api/settings/brand/icon`, con la revisión leída, lock, transacción y 409, como el `PATCH`. La respuesta trae la revisión nueva y la pantalla conserva el borrador del resto. Quitar pide confirmación | Un archivo no es borrador; mandar el archivo dentro del `PATCH` cambiaría su contrato JSON |
| ME2c | Los bytes van al almacén privado de la instalación (`IPrivateFileStore`) con clave nueva por subida; `SystemSettings` guarda la clave, el tipo y una versión. Una fuente de retención (`IPrivateFileRetentionSource`) los declara usados, y la limpieza de siempre borra los reemplazados | Las mismas reglas que los demás archivos ([almacenamiento](2026-10-02-almacenamiento-de-archivos.md)); sin limpieza nueva |
| ME2d | `GET api/settings/brand/logo` y `…/icon` son anónimos y responden la imagen con `ETag`; pedidos con `?v=<versión>`, se guardan en caché un año | El ingreso, los correos y la pestaña los muestran sin sesión |
| ME2e | El logo subido reemplaza a «Logo de los correos» (`EmailLogoUrl` sale del dominio, del contrato, de la base y de los textos). Los correos lo toman del origen público de la instalación y el PDF lo dibuja donde hoy va el nombre | Un solo logo para todo. El contrato sólo lo usa el front ([ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md) no aplica); antes de la migración se mira que dev y producción no tengan uno cargado |
| ME4 | Una sola letra para toda la app, de una lista cerrada: Public Sans (la inicial), Inter, IBM Plex Sans, Source Sans 3, Hanken Grotesk y Nunito Sans. El front las trae con `@fontsource-variable` y carga sólo la elegida. Los correos y el PDF siguen con la suya | Mismo origen y sin Google Fonts; cinco niveles tipográficos con una familia, como hoy |
| ME5 | La pestaña dice «pantalla · nombre de la aplicación» y usa el ícono; sin ícono, el de siempre | Distinguir la instalación entre pestañas |
| ME6 | Sin logo, la banda del menú dice el nombre de la aplicación en texto; el ingreso, los correos y el PDF, también el nombre. Sin ícono, el menú contraído deja la banda vacía | La marca es el nombre, como dice hoy el fundamento visual |
| ME7 | `GET api/settings/presentation` (anónimo) suma `brand`: nombre, versión del logo y del ícono (o nada) y letra | El ingreso y el caparazón se pintan antes de la sesión, como los colores |
| ME8 | Sin permisos nuevos: todo pide `settings.manage`, como Apariencia | Es la configuración de la instalación |

**Tareas** (cada una cierra con sus tests, el build sin advertencias y la integración de lo que cambió):

| # | Qué | Dónde |
|---|---|---|
| T9 | Logo e ícono: dominio, almacén, fuente de retención, `POST`, `DELETE` y `GET` anónimos, `brand` en la presentación, correos y PDF con el logo, migración que quita `EmailLogoUrl`; con sus pruebas de ruta, de 409 y de archivo inválido | Back (Domain, Application, Infrastructure, Api) y `ExplicitRouteInventoryTests` |
| T10 | La letra y el acento del menú (ME3-B) en `SystemSettings`, el `PATCH` y la presentación | Back |
| T11 | Apariencia igual al tablero ME2, con el acento como quinto color y los estados del tablero «Estados y recorrido» | Front, registrado en `docs/design` |
| T12 | Caparazón igual al tablero ME1-A, con el acento de la columna B de ME3, el ingreso, la pestaña y la letra aplicada, según «Dónde más aparece»; escenas visuales con logo y sin logo | Front (`layouts`, `AuthLayout`, `shared/lib/appearance`) |
| T13 | El fundamento visual cambia «Quitados: cuadrado de logo» por la regla de ME1 y ME6; Apariencia en `administracion.md`; publicar en producción y cargar su marca desde la pantalla | Docs de los dos repos, Azure |

T9 y T10 van primero porque fijan el contrato; T11 y T12 después, en paralelo. Nada de esto entra en código propio de
una empresa.

**Para elegir (2026-11-28)**, con la marca de producción ya cargada, en las filas «Tonos suaves» y «Contraer el menú» del lienzo:

| # | Opción | Tablero |
|---|---|---|
| ME9-A (recomendada) | El panel del menú, su renglón elegido, la barra de filtros, la fila bajo el mouse y las líneas salen del color de los encabezados, como las bandas, en vez del menú y de los botones. Sin campos nuevos; la paleta inicial no cambia | ME9-A · Los tonos suaves salen del color de los encabezados |
| ME9-B | Dos colores más en Apariencia: «Panel del menú» y «Barra de filtros» | ME9-B · Dos colores más en Apariencia |
| MC1-A (recomendada) | El menú tiene su propio botón, abajo, arriba de la cuenta («Contraer el menú» / «Expandir el menú»), que sirve con un panel abierto; la flecha del panel sigue cerrando sólo el panel | MC1-A · Cada uno con su botón |
| MC1-B | Al abrir un panel, el menú pasa solo a íconos y vuelve al cerrarlo | MC1-B · Al abrir un panel, el menú se contrae solo |

Hoy, con esa marca, el panel y los filtros quedan en grises fríos (salen del azul) al lado de los encabezados crema, y
con un panel abierto el menú no se contrae: hay que cerrar el panel, contraer y volver a abrirlo.

**Respuesta del titular (2026-11-28) y lo que falta, en orden.** No eligió ninguna de las cuatro: quiere revisar más
piezas (también los botones secundarios y «muchas más cosas») y que la apariencia sea lo más personalizable posible; del
menú le sirve poder contraerlo con un panel abierto, pero no necesariamente abajo ni con texto: unas flechitas en algún
lugar o la hamburguesa, que es lo típico. Se frenó acá con el cupo semanal al 94 %.
1. **Inventario de colores:** listar cada rol de color que dibuja la app (`index.css` y `appearanceVariables`): menú, panel,
   barra superior, encabezados, botones primarios, secundarios y de contorno, enlaces, foco, campos (fondo y borde),
   filtros, pestañas, lo elegido (OE1-A), tablas (encabezado, filas alternadas, fila bajo el mouse), líneas y avisos.
2. **Tablero ME10 · Personalización completa:** Apariencia con los colores básicos de hoy y, debajo, «Colores por pieza»
   agrupados como el inventario; cada pieza en «Automático» (el derivado de hoy) o con su color, con la regla de contraste
   de cada una y una vista previa más completa. Comparar con ME9-A (sólo derivar mejor) para que el titular elija.
3. **Tablero MC2 · Dónde va el control del menú:** la hamburguesa ☰ en la barra superior (la misma del teléfono) contra
   unas flechas en la banda de arriba del menú, las dos con un panel abierto; la flecha del panel sigue cerrando sólo el panel.
4. Elegidos, programarlos como T14 (colores) y T15 (menú), con su diseño en `docs/design` del front.

**Hecho el 2026-11-28 (pasos 1 a 3), para elegir:** el inventario da unos 60 colores: 38 salen hoy de los cinco básicos
(`appearanceVariables`) y el resto (avisos, gráficos, chat de WhatsApp y página pública) son fijos del CSS. En la fila
«Colores por pieza y control del menú» del lienzo:

| # | Opción | Tablero |
|---|---|---|
| ME10 | «Colores básicos y letra» como hoy y, debajo, «Colores por pieza» en nueve grupos plegables (menú y panel, botones y enlaces, campos y filtros, tablas y lo elegido, líneas y superficies, avisos, gráficos, chat, página pública). Cada pieza dice su color y su origen: al cambiarla pasa a «Propio» y ↺ la vuelve a «Automático»; las que llevan texto revisan su contraste. Vista previa más completa | ME10 · Colores por pieza: automáticos o propios |
| MC2-A | La hamburguesa ☰ en la barra superior, a la izquierda de las migas (la misma del teléfono) | MC2 · Contraer el menú con la hamburguesa o con flechas |
| MC2-B | Flechas en la banda de arriba del menú; contraído, la flecha ocupa el lugar del ícono | MC2 · Contraer el menú con la hamburguesa o con flechas |

En las dos del menú, la flecha del panel sigue cerrando sólo el panel y el botón reemplaza a la flecha del borde del menú.

**Elegido el 2026-11-28: ME10** (se programa como T14). **MC2 sigue abierto:** al titular no lo convencen ni la
hamburguesa en la barra superior ni las flechas en la banda del menú. Próximo tablero (MC3, después del reinicio del cupo
el 2/12), con otros lugares: la hamburguesa a la izquierda del logo, en la banda del menú (contraído, queda sólo ella);
la flecha redonda del borde del menú, visible también con un panel abierto y a otra altura que la del panel; y la flecha
que aparece al pasar el mouse por el borde del menú.

**MC3 dibujado el 2026-11-28** (tablero «MC3 · Tres lugares más»), para elegir: MC3-A, la hamburguesa a la izquierda del
logo en la banda del menú (contraído, queda sola); MC3-B, la flecha redonda del borde del menú también con un panel
abierto, pero abajo, a la altura de Administración; MC3-C, la flecha que aparece al pasar el mouse por el borde del menú
(con Tab también; en pantallas táctiles, siempre).

**Elegido por el titular el 2026-11-28: MC3-D** (su idea, tablero «MC3-D · Las flechas al lado de Inicio»): tres
flechitas «⋘» en el renglón de Inicio, contra el borde derecho del menú («Contraer el menú»); contraído, «⋙» debajo del
ícono de Inicio («Expandir el menú»). Se ven con o sin panel y reemplazan a la flecha redonda del borde del menú; la del
panel sigue cerrando sólo el panel. Se programa como T15, con ME10 (T14), y su diseño va a `docs/design` del front.

**Programación (el titular dijo «programalas» el 2026-11-28), en este orden:**
- T15 (front): en `Sidebar.tsx`, un `IconButton` con un ícono de tres chevrones en el renglón de Inicio (expandido, a la
  derecha; contraído, debajo del ícono), con las etiquetas de hoy `layout.sidebar.collapse` y `layout.sidebar.expand`, que
  llama a `onToggleCollapsed`; se quita la flecha redonda del borde del menú (`sidebarEdgeToggleClassName` queda sólo para la
  del panel). Tests de `Sidebar` y escenas visuales que muestran el menú.
- T14 (back): `SystemSettings.AppearanceOverrides` (jsonb, rol → `#RRGGBB`) con una lista cerrada de roles en Domain
  (`AppearanceRole`), validación de formato y de contraste por rol, `appearance.overrides` en el PATCH y en la presentación;
  migración. (front): `appearanceVariables` aplica cada override sobre el derivado; Apariencia suma «Colores por pieza» como
  el tablero ME10 (grupos plegables, «Automático»/«Propio», ↺), con la vista previa ampliada.

**Hecho el 2026-11-28, sin subir:** T15 en el front (`26bae55b`) y T14 en el back (`ab8646b1`, migración
`AddAppearanceOverrides`) y en el front (`1676fde7`). Pasaron Domain, Application y ArchitectureTests enteros, la integración
de configuración y OpenAPI, los tests de `src/shared`, `src/layouts`, `src/features/settings` y arquitectura del front, y las
escenas de Apariencia (nuevas: `appearance-pieces*`). Publicado en dev el mismo día (corrida 46172429980, back
`37ecc019`, que arregla un test de plan de consulta que dependía de los datos de los otros tests) y probado a mano ahí:
piezas propias del panel, el bloqueo por contraste, ↺, «Todos en automático» y las flechas con y sin panel; dev quedó sin
piezas propias (AB-118, cerrado). Publicado en producción el mismo día, con piezas propias de la marca cargadas a mano.

## Los workers esperan un aviso (AV, 2026-12-06)

Estado: **decidido el 2026-12-06 ([ADR 0038](../decisions/0038-los-workers-esperan-un-aviso.md),
[AB-288](https://ezequielellena0003.atlassian.net/browse/AB-288)) y completado el 2026-12-07 con la enmienda del ADR; AV1
en programación.** Sale de [AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271).

Decisiones del titular del 2026-12-07:
1. **Una pieza propia,** ni MassTransit ni RabbitMQ: quedan para más adelante y para otros procesos.
2. **Ningún control periódico de respaldo,** tampoco uno cada 15 minutos: un mensaje que llega tarde, de la nada, es peor
   que el problema que tapa.
3. **Lo que no sale a tiempo no sale tarde:** cada tipo de envío tiene su vigencia; pasada, no se manda, queda fallido y
   se ve.

El plan sale de leer el código el 2026-12-07 en cuatro partes, con archivo y línea en cada afirmación: WhatsApp y el
asistente; correo, formularios y Flows; Soporte, ARCA y las limpiezas; el multitenant. Dos informes independientes llegan
a lo mismo, seguir en PostgreSQL con avisos y con la hora exacta del próximo vencimiento: el de Claude
(`docs/reviews/2026-12-06-mensajeria-alternativas.md`) y el de Antigravity
(`docs/reviews/2026-12-06-antigravity-mensajeria.md`, [AB-289](https://ezequielellena0003.atlassian.net/browse/AB-289)).

**Por qué.** Unos diez workers preguntan a la base cada 1 o 2 segundos si hay trabajo. Lo medido el 2026-12-06 en Azure:
- **Log:** unos 0,33 GB por día en cada instalación con WhatsApp.
- **Procesador:** la Api, sin gente, usa unos 0,05 núcleos y recibe unos 20 KB/s, así que se cobra como activa las 24
  horas: unos USD 27 por mes más que quieta, por instalación.
- **Demora:** cada respuesta espera vueltas de workers. El 2026-10-21, con la IA simulada, un texto recibido tardaba 6,56 s
  en salir.

**Mientras tanto.** Las tres instalaciones llevan `Logging__LogLevel__<categoría>=Warning` para cuatro servicios:
`WhatsAppChatDispatchService`, `WhatsAppFlowDispatchService`, `FormPublicationDispatchService` y
`FormActionDispatchService`.
- Las líneas del sondeo pasaron a cero.
- Esos servicios no registran su «Handling/Handled», pero sí sus fallas.
- Publicar no lo borra, porque sólo cambia la imagen; se saca en AV6.

### Las seis piezas

El aviso de PostgreSQL resuelve una parte: enterarse al instante del trabajo nuevo. Para que ningún worker pregunte por las
dudas hacen falta seis piezas:

1. **El aviso** (`LISTEN`/`NOTIFY`), para el trabajo nuevo.
2. **La alarma a la hora exacta,** para el trabajo que vence más tarde: un reintento en 30 s, los 6 s entre mensajes a un
   mismo contacto, la ráfaga del agente, una reserva que vence. A esa hora nadie avisa, así que el worker pone una alarma.
3. **Avisos entre módulos.** Muchos trabajos esperan que termine otro: la respuesta de WhatsApp espera a la IA, y la
   publicación de un formulario espera al Flow. El que termina avisa.
4. **Una regla común de errores:** cómo se reintenta, qué es «falló para siempre», quién lo ve y quién lo borra.
5. **Lo que despierta la app sin ser un worker:** el chequeo de salud de Azure cada 10 s, las métricas cada 30 y 60 s, la
   cancelación de la IA cada 500 ms y la espera de 250 ms contra Redis.
6. **Tests que rompen el build** si alguien vuelve a meter una espera fija o se olvida de avisar.

### Cómo funciona

**El aviso.**
- Una conexión dice `LISTEN` y queda esperando, sin gastar nada. Una transacción dice `NOTIFY` con el nombre de un trabajo,
  por ejemplo `whatsapp.outgoing`.
- El aviso llega sólo si la transacción confirma. Dos avisos iguales en la misma transacción llegan una sola vez, y los de
  transacciones distintas llegan en el orden en que confirmaron.
- Cada copia de la app abre una sola conexión que escucha, directa a PostgreSQL, y despierta a los workers del trabajo
  avisado. El aviso lleva sólo el nombre del trabajo, nunca datos.
- El aviso no queda guardado: si nadie escuchaba, se pierde. Por eso cada worker revisa la base una vez al arrancar, y
  cuando la conexión que escucha se reconecta, todos revisan una vez. No es preguntar por las dudas: es una revisión por
  cada evento.

**Quién avisa.**
- La configuración de EF de cada tabla de trabajo declara qué trabajos avisa y qué propiedades mira su worker, en general
  el estado y las horas (`NotifiesWork`).
- Un interceptor de EF, en la misma transacción que guarda, emite el aviso cuando una fila se agrega o cambia algo de eso.
- No avisa en las escrituras que no le cambian nada al worker, como el latido de una reserva o la marca de «enviando». Si
  avisara, cada copia daría una vuelta de más por cada cambio. El aviso mira columnas, no valores: si el estado también marca
  «enviando», el worker mira la hora del próximo intento.
- Cada módulo declara sus tablas y sus trabajos; el núcleo no nombra módulos.
- Cubre todos los caminos de hoy: todo el trabajo se guarda por EF. Lo único que escribe por fuera son dos limpiezas de
  WhatsApp que vacían el contenido de mensajes ya procesados, y eso no deja trabajo.
- Antigravity propuso triggers en la base. Quedó el interceptor por tres razones:
  - con el test que prohíbe escribir trabajo por fuera de EF cubre lo mismo;
  - lo revisa el compilador, y un trigger que quedó viejo por una columna renombrada haría fallar el guardado del
    negocio, no sólo el aviso;
  - los tests arman la base sin migraciones (`EnsureCreatedAsync`), y ahí el interceptor funciona igual.

**El despertador y el bucle común.**
- Cada worker duerme hasta lo primero de tres cosas: llega un aviso de su trabajo, suena su alarma o la app se apaga.
- El despertador recuerda un aviso que llegó mientras el worker trabajaba: al terminar, el worker da otra vuelta enseguida.
- Mientras haya trabajo vencido, el worker sigue sin pausa. Hoy varios toman uno por vuelta y después esperan 2 s.
- Cuando no queda nada, lee de la base la hora de lo próximo que vence y pone la alarma. Si no hay nada programado, duerme
  hasta el próximo aviso.

**Lo único periódico que queda:**
- las limpiezas por privacidad, con su reloj de 15 minutos a 1 día: borran lo vencido, no buscan trabajo;
- el latido de la conexión que escucha, cada 60 s, por debajo de los 4 minutos en que Azure corta una conexión quieta. No
  consulta nada.

### Un mensaje de WhatsApp, paso a paso

Hoy, con la IA simulada, un texto tarda 6,56 s en salir, y casi todo es espera entre workers. Después, esa espera queda en
casi cero y queda sólo lo que tardan la IA y Meta.

| # | Paso | Hoy | Después |
|---|---|---|---|
| 1 | Meta llama al webhook | Valida la firma y guarda el mensaje y el contacto en una transacción. | Igual. |
| 2 | Se entera la entrada | Aviso en memoria después del commit, sólo en la copia que recibió el webhook. Las otras copias, o la misma si se reinició justo, se enteran a los 30 s. | El guardado avisa `whatsapp.inbound` y llega a todas las copias con el commit. |
| 3 | La entrada procesa el contacto | Toma el contacto con `SKIP LOCKED`, marca los mensajes y resuelve toques, archivos y la respuesta pública. | Igual. |
| 4 | Ráfaga del agente | Si el agente espera que la persona termine de escribir (4 s sin mensajes, como mucho 15 s), la entrada vuelve a mirar cada 2 s. | La entrada guarda en el contacto la hora en que termina la ráfaga y pone la alarma. |
| 5 | Pide el turno a la IA | Guarda la solicitud y el turno en `AiAssistantTurns`. | Igual. El guardado avisa `ai.turns`. |
| 6 | Un carril toma el turno | Cuatro carriles preguntan cada 1 s, aun después de trabajar. | Los carriles duermen hasta `ai.turns` y toman el turno al instante. |
| 7 | Mientras la IA piensa | La entrada mira cada 2 s si el turno terminó, y el carril lee cada 500 ms si alguien lo canceló. | La entrada duerme. Cancelar avisa `ai.cancellations`. |
| 8 | Termina el turno | Avisa en memoria, sólo en la copia del carril. Si el turno vence, lo descubre el repaso de 2 s. | El cierre del turno avisa `ai.turn-finished`, también cuando vence o falla. |
| 9 | La entrada deja la respuesta | Revalida y la guarda en `WhatsAppOutgoingMessages`. | Igual. El guardado avisa `whatsapp.outgoing`. |
| 10 | La salida la toma | Pregunta cada 2 s. | Duerme hasta `whatsapp.outgoing`. |
| 11 | Los 6 s entre mensajes a un contacto | Si al contacto se le escribió hace menos de 6 s, atiende otros chats y vuelve a los 2 s. Además intenta tomar el turno del contacto en Redis cada 250 ms, hasta 30 s. | Alarma a `último envío + 6 s`. Si el turno en Redis está tomado, devuelve la fila con la hora en que se libera. |
| 12 | Meta responde | Aceptado, rechazado o incierto. | Igual. |
| 13 | Llega «entregado», «leído» o «falló» | El webhook lo guarda y no despierta a nadie. | Igual. |

**Las demás ramas de WhatsApp:**
- **Botones de acciones de formulario, ubicaciones que pidió un Flow y toques de autoría, documento o soporte:** hoy
  dependen del aviso en memoria o de los 30 s. Después llegan como mensajes y avisan `whatsapp.inbound`.
- **Respuesta de un Flow:** después se entera con `whatsapp.flow-replies`. Si la captura terminó, avisa a la entrada para
  que el asistente siga.
- **Flow que Meta no pudo entregar (131052):** se reenvía en la transacción del webhook, y ese guardado avisa
  `whatsapp.outgoing`.
- **Audios, planillas y documentos:** se descargan con reintentos a los 30, 90, 210, 450, 930, 1.890 y 3.810 s, y después
  cada hora. Esa hora pasa de calcularse en cada consulta a una columna, con su alarma.
- **Un documento que espera su pedido:** alarma a la hora en que deja de esperar; un texto posterior avisa al guardarse.
- **Fuera de la ventana de 24 h, número sin WhatsApp o problema con el token:** no se reintenta y queda «No se pudo
  enviar», como hoy.
- **Falla pasajera de Meta:** se reintenta a los 30 s, hasta 2 veces; la fila modificada avisa y la alarma queda a los
  30 s.
- **Salida trabada en «Enviando» más de 2 min:** alarma a `inicio + 2 min` de la más vieja.
- **Un tipo de salida que esta versión no conoce:** espera hasta 10 min a que la tome otra versión, con alarma a
  `pedido + 10 min`.
- **Turno de la IA vencido** (120 s esperando carril, o 15 s pasado su límite): hoy lo cierra un repaso cada 1 s que no
  avisa a nadie; después, alarma al próximo vencimiento, y el cierre avisa `ai.turn-finished`.
- **Varias copias de la app:** hoy el aviso en memoria despierta a una sola. Después escuchan todas, y la reserva decide
  quién toma cada cosa, como hoy.

### Los demás casos

**Correo y acceso por WhatsApp** (la misma tabla, `QueuedDeliveries`, cada uno con su canal):
- Hoy preguntan cada 500 ms, con una espera que no usa el reloj inyectado. Cada reserva borra además las filas vencidas de
  todos los canales. El acceso por WhatsApp reintenta en memoria hasta 3 veces cada 6 s, con la fila reservada.
- Después, el alta y las devoluciones avisan `email` o `whatsapp.access`, la alarma queda a la próxima `AvailableAtUtc`,
  el reintento del acceso se guarda en la fila con su hora y el borrado de las vencidas pasa a una limpieza con reloj.

**Acciones de formularios:**
- Hoy preguntan cada 2 s. Una acción puede esperar a otra, y cuando la primera termina la segunda no cambia: sólo el
  sondeo la encuentra. Nadie borra las terminadas y no están en `/health`.
- Después, cualquier cambio de estado de una acción avisa `forms.actions`, la alarma queda a la próxima `NextCheckAtUtc`
  o al vencimiento de una reserva, y lo que espera a una persona se ve en `/health`.

**Publicación de formularios, publicación de Flows y retiro de Flows:**
- Hoy preguntan cada 2 s y toman uno por vuelta. La publicación de formularios mira su propia hora, hasta 30 min, para
  saber si el Flow terminó. Lo incierto se reverifica sin fin, y el retiro vuelve a mirar cada 5 min mientras el formulario
  use la versión.
- Después siguen sin pausa hasta que no queda nada vencido. Cuando un Flow cambia avisa `whatsapp.flows`, que también
  escucha la publicación de formularios. El retiro escucha los cambios de los formularios y de las sesiones de Flow, con
  alarma al vencimiento de la próxima sesión abierta. Las reverificaciones siguen con su alarma y, pasado un tope, se ven
  en `/health`.

**Relectura de documentos y catálogos externos:**
- La relectura pregunta cada 5 s y cuenta sus fallas en memoria. Después escucha `ai.turn-finished` y la activación de
  versiones, con alarma a `RereadAfterUtc`, y el contador pasa a la fila.
- Los catálogos preguntan cada 5 min. Después, alarma al próximo refresco o reintento; sin conexión con ARCA, duermen
  hasta que la conexión cambie.

**Soporte:**
- Hoy, aviso en memoria sólo en la copia que lo emite, más un repaso cada 30 s; mientras espera la clasificación de la IA
  mira cada 3 s; el alta de un pedido lee la fila cada 500 ms hasta 5 s.
- Después, el alta, las respuestas, los reintentos y las devoluciones avisan `helpdesk.dispatch`, con alarma a la próxima
  `NextAttemptAtUtc` o al vencimiento de una reserva. La clasificación escucha `ai.turn-finished`, con su tope de 1 min.
  El alta espera el aviso de que el pedido llegó a Jira, con el mismo tope de 5 s. Lo decidido en
  [AB-285](https://ezequielellena0003.atlassian.net/browse/AB-285) sigue: desde el intento 5 queda «Falló» y sigue cada
  hora. La cola de fallas de la app sigue en memoria.

**ARCA:**
- **Comprobantes:** avisan `arca.vouchers` al darse de alta, al autorizarse y al volver a la cola. La alarma queda al
  próximo intento de una secuencia libre: la consulta deja afuera las bloqueadas por otro comprobante, que hoy figuran
  como vencidas y harían girar una alarma ingenua. Las métricas se leen aparte. No se borran: tienen valor legal.
- **Robot de la plataforma:** avisa cuando termina el lado de la empresa o el admin lo rearma, con alarma a
  `NextAttemptAtUtc` o al vencimiento de la reserva.
- **Robot de la empresa:** queda en memoria, a propósito: lleva la clave fiscal, que nunca toca la base.
- **Certificado:** alarma a `vencimiento − días de aviso`. Cambiar los días o el certificado avisa `arca.certificates`.

**El asistente fuera de WhatsApp.** Inicio, Soporte y Formularios usan los mismos carriles. Cada módulo que espera un turno
escucha `ai.turn-finished`. La retención cierra los turnos vencidos con alarma, purga con su reloj y mide la carga sólo
cuando hubo actividad.

**Limpiezas, que siguen con su reloj:**

| Limpieza | Reloj |
|---|---|
| Texto de mensajes de WhatsApp de más de 90 días | 1 vez por día |
| Purga del asistente | 60 min |
| Borradores de formularios | 15 min |
| Documentos recibidos | 1 h |
| Pedidos cerrados de Soporte | 1 vez por día |
| Datos del ingreso | 24 h |
| Archivos privados sin uso | 1 h |
| Entregas vencidas de correo y acceso (nueva; hoy va colgada de cada reserva) | 1 h |

**Lo que despierta la app sin ser un worker:**

| Qué | Hoy | Después |
|---|---|---|
| Chequeo de salud de Azure | Pide `/health` cada 10 s, que consulta PostgreSQL, Redis y Soporte con un caché de 2 s. | Cada 60 s, y los chequeos leen el estado que dejan los workers en memoria. Se mide antes y después. |
| Métricas | La salida de WhatsApp cada 60 s, ARCA en cada vuelta y la carga del asistente cada 30 s. | Sólo cuando hubo actividad, más una vez al arrancar. |
| Cancelación de la IA | Mientras corre un turno, lee la base cada 500 ms. | Cancelar avisa `ai.cancellations`. |
| Turno de Redis por contacto | Hasta 120 intentos, uno cada 250 ms. | Devuelve la fila con la hora en que se libera. |
| Alta de un pedido de Soporte | Lee la fila cada 500 ms, hasta 5 s. | Espera el aviso, con el mismo tope. |
| Ticket de acceso de ARCA | Si otra copia lo está pidiendo, lee cada 500 ms hasta su plazo. | Espera el aviso de que el ticket se guardó, con el mismo plazo. |

Quedan como están las esperas que corren sólo mientras hay una operación en curso y no buscan trabajo: el latido de una
reserva mientras se envía un WhatsApp o corre el robot de ARCA, el reintento de guardar el cierre de un turno de la IA, la
espera de Redis cuando otro pedido llena el mismo dato del caché y el plazo para abrir un PDF.

### Inventario

Son 25 workers que corren todo el tiempo, contados uno por uno el 2026-12-07 (`AddHostedService`). Además hay cuatro
chequeos que corren una sola vez al arrancar y no cambian.

| # | Worker | Hoy | Después se despierta con | Su alarma | Corte |
|---|---|---|---|---|---|
| 1 | Entrada de WhatsApp | Aviso en memoria o 30 s; 2 s con pendientes | `whatsapp.inbound`, `ai.turn-finished` | Fin de la ráfaga, reintento de archivos, documento que espera, sesión de ubicación | AV2 |
| 2 | Asistente (4 carriles) | Cada 1 s | `ai.turns` | — | AV2 |
| 3 | Retención del asistente | 1 s, 30 s y 60 min | Alarma | Próximo turno que vence; la purga, con reloj | AV2 |
| 4 | Salida de WhatsApp | 2 s; Redis cada 250 ms | `whatsapp.outgoing` | Último envío + 6 s, reintento, «Enviando» + 2 min, tipo desconocido + 10 min | AV2 |
| 5 | Respuestas de Flows | Aviso en memoria o 30 s | `whatsapp.flow-replies` | Próximo reintento (columna nueva) | AV2 |
| 6 | Correo | 0,5 s | `email` | `AvailableAtUtc` | AV3 |
| 7 | Acceso por WhatsApp | 0,5 s; reintento en memoria cada 6 s | `whatsapp.access` | `AvailableAtUtc` | AV3 |
| 8 | Acciones de formularios | 2 s | `forms.actions` | `NextCheckAtUtc`, reserva | AV4 |
| 9 | Publicación de formularios | 2 s, una por vuelta | `forms.publications`, `whatsapp.flows` | `NextCheckAtUtc`, reserva | AV4 |
| 10 | Relectura de documentos | 5 s | `forms.reread`, `ai.turn-finished`, `forms.versions` | `RereadAfterUtc` | AV4 |
| 11 | Catálogos externos | 5 min | Cambios de la conexión con ARCA | Próximo refresco o reintento | AV4 |
| 12 | Publicación de Flows | 2 s, una por vuelta | `whatsapp.flows` | `NextCheckAtUtc`, reserva | AV4 |
| 13 | Retiro de Flows | 2 s, uno por vuelta | `whatsapp.flow-deprecations`, `forms.versions`, `whatsapp.flow-sessions` | Próxima revisión, vencimiento de sesión | AV4 |
| 14 | Soporte | Aviso en memoria o 30 s; 3 s esperando la IA | `helpdesk.dispatch`, `ai.turn-finished` | `NextAttemptAtUtc`, reserva, tope de la clasificación | AV5 |
| 15 | Fallas de la app | Cola en memoria | Igual, a propósito | — | — |
| 16 | Comprobantes de ARCA | 2 s sin trabajo | `arca.vouchers` | Próximo intento de una secuencia libre | AV5 |
| 17 | Robot de ARCA, lado de la plataforma | 30 s | `arca.robot` | `NextAttemptAtUtc`, reserva | AV5 |
| 18 | Robot de ARCA, lado de la empresa | Cola en memoria | Igual, a propósito: lleva la clave fiscal | — | — |
| 19 | Aviso del certificado de ARCA | 1 h | `arca.certificates` | Vencimiento − días de aviso | AV5 |
| 20 a 25 | Limpiezas: mensajes de WhatsApp, borradores, documentos recibidos, pedidos cerrados, datos del ingreso y archivos privados | Su reloj | Igual | — | — |

**Horas que hoy se calculan y no están guardadas.** La alarma tiene que poder preguntarle a la base «¿cuándo vence lo
próximo?» con una sola consulta:

| Qué | Hoy | Después |
|---|---|---|
| Reintentos de audio, planilla, documento y respuesta de Flow | `primera falla + escala` en cada consulta | Columna con la hora del próximo intento, en el mensaje |
| Ráfaga del agente | Se calcula desde el último mensaje | Columna en el contacto con la hora en que termina |
| Contador de fallas de la relectura | En memoria | Columna en el documento |
| Turno de la IA vencido | `enviado + 120 s` o `límite + 15 s` | En la consulta de la alarma: las columnas ya existen |
| 6 s por contacto, «Enviando» trabado, tipo desconocido | `último envío + 6 s`, `inicio + 2 min`, `pedido + 10 min` | Igual, en la consulta de la alarma |
| Catálogos y certificado | `refresco + 1 día`, `falla + 15 min`, `vencimiento − días` | Igual, en la consulta de la alarma |

### La regla común de errores

Hoy cada worker resolvió los errores a su manera:

| Worker | Reintenta | Final |
|---|---|---|
| Correo | De 2 s a 15 min, duplicando, hasta que vence | Invitación fallida o sin confirmar |
| Acceso por WhatsApp | 3 veces cada 6 s, en memoria | Fallido o incierto |
| Salida de WhatsApp | 2 veces a los 30 s | Fallido o incierto |
| Archivos y respuestas de Flow | De 30 s a 1 h; se rinde con 5 fallas y 1 día | Rechazado |
| Soporte | De 1 min a 1 h; desde el intento 5 queda «Falló» y sigue cada hora | Decidido en AB-285 |
| Acciones de formularios | Consulta de 15 s a 15 min, 8 veces | Manual o para una persona |
| Publicación de formularios y Flows | Reverifica lo incierto sin fin | Una persona lo descarta |
| Retiro de Flows | 5, 15, 30 y 60 min, sin fin | «Necesita atención» |
| Relectura | 3 errores, contados en memoria | Lectura no disponible |
| Comprobantes de ARCA | De 30 s a 1 h, hasta que cierra la ventana de fecha | Revisión de una persona |
| Robot de ARCA | 5 veces, de 2 min a 1 h | Fallido |

La regla:
1. **Todo reintento guarda en la fila la hora del próximo intento.** Nada de reintentos en memoria que retienen la fila,
   como hoy el acceso por WhatsApp y la relectura.
2. **Una sola escala en Domain** (`RetrySchedule`): espera creciente con tope. Cada trabajo fija su primera espera, su
   tope y su límite de intentos o de tiempo.
3. **Tres resultados, como hoy:** pasajero, se reintenta; definitivo, falla en el acto; incierto, nunca se repite a
   ciegas y va a verificación o a una persona ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
4. **Todo trabajo tiene un final explícito:** una falla terminal, o «sigue intentando» sólo donde está decidido: en
   Soporte (AB-285), en ARCA hasta que cierra la ventana de fecha y en las verificaciones contra Meta.
5. **Lo que termina mal o espera a una persona se ve:** queda «Degraded» en el `/health` de su módulo y aparece en su
   pantalla. Hoy sólo tienen `/health` el correo, el token de WhatsApp y Soporte.
6. **Cada tabla de cola dice quién la purga.** Hoy nadie borra las filas terminadas de acciones de formularios,
   publicaciones, operaciones de Flow ni la salida de WhatsApp, de la que sólo se vacía el contenido. Los comprobantes de
   ARCA se guardan por ley. Los plazos van a Configuración.
7. **Lo que ya no sirve no sale tarde.** Cada tipo de envío tiene su vigencia; por ejemplo, un código de ingreso vence a
   los 10 minutos. Pasada, no se manda: queda fallido y se ve. La vigencia de cada tipo se fija en su corte.

### Cómo nos aseguramos de que no quede ninguno a medias

**Tests que rompen el build:**
1. **Arquitectura:** ningún worker con una espera fija (`Task.Delay`, `PeriodicTimer` o `Timer` con un plazo constante).
   Las únicas excepciones son las limpiezas, con su nombre. Entra en AV6, cuando ya no quede ninguna.
2. **Arquitectura:** ninguna escritura de trabajo por fuera de EF. `ExecuteUpdate` y `ExecuteDelete` ya tenían sus
   excepciones con nombre, las limpiezas que vacían contenido; el SQL crudo sólo lee, toma locks o avisa
   (`TransactionBoundaryTests`).
3. **Arquitectura:** cada worker declara qué avisos escucha y qué tablas procesa, y cada aviso que escucha lo da alguna
   tabla del modelo; cada tabla que procesa avisa alguno de sus trabajos (`WorkListenerTests`).
4. **Por worker, con PostgreSQL de verdad:** guardar trabajo lo despierta; deshacer la transacción no lo despierta; lo que
   vence después lo despierta a su hora, con reloj falso; lo pendiente al arrancar se procesa; si la conexión que escucha
   se corta y vuelve, revisa una vez.
5. **La demora de WhatsApp,** medida con `WhatsAppAssistantLatencyIntegrationTests` antes y después.

**En producción:** la medición en Azure del log, el procesador, si la Api pasa a la tarifa quieta y la demora.

Un worker está terminado sólo cuando su fila del inventario tiene los cinco tests del punto 4 en verde y su manejo de
errores sigue la regla común. El plan se actualiza al cerrar cada corte.

### Sin controles periódicos

Decidido el 2026-12-07: no hay ningún control que revise cada tanto «por si se perdió un aviso». Un aviso sólo se puede
perder de dos maneras, y las dos se resuelven en el momento:
- **Se cortó la conexión que escucha.** Se reconecta en el acto y todos los workers revisan una vez. Un corte silencioso,
  sin error de red, lo descubre el latido en hasta unos 2 minutos: es la demora más larga que admite el diseño.
- **Un camino guarda trabajo sin avisar.** No puede pasar: el aviso no se escribe en cada servicio, lo emite el guardado de
  la tabla, y los tests impiden escribir trabajo por fuera de EF y dejar una tabla de trabajo sin aviso.

### Cortes

Cada corte entra a `main` apenas anda, con sus tests: el build sin advertencias, los unitarios y `ArchitectureTests`
enteros y la integración de lo que cambió. Publicar en dev va con el sí del titular.

1. **AV1, la pieza.** Todavía no cambia ningún worker:
   - la conexión que escucha, con su latido de 60 s y su reconexión;
   - el despertador de cada worker y los avisos del interceptor, declarados en el modelo con `NotifiesWork`;
   - el bucle común (`WorkLoop`) con la alarma;
   - la escala común de reintentos (`RetrySchedule`), con su límite de intentos y su vigencia;
   - los tests de arquitectura 2 y 3;
   - la enmienda del ADR 0038.
2. **AV2, la respuesta de WhatsApp:** la entrada; el asistente con sus carriles, su retención y la cancelación; la salida;
   las respuestas de Flows. Se mide la demora.
3. **AV3, el correo y el acceso por WhatsApp,** con la limpieza nueva de entregas vencidas.
4. **AV4, formularios y Flows:** las acciones, la publicación, la relectura, los catálogos, la publicación de Flows y su
   retiro.
5. **AV5, Soporte y ARCA:** el despacho, la espera del alta, los comprobantes, el robot de la plataforma, el aviso del
   certificado y la espera del ticket de acceso.
6. **AV6, el cierre:**
   - el test contra las esperas fijas;
   - `/health` y las métricas;
   - sacar el parche del log (AB-271);
   - la documentación: el ADR, [backend.md](../architecture/backend.md) y las reglas de cada área;
   - la medición en Azure.
7. **AV7, el multitenant.**

### El multitenant

Tiene 17 workers, todos con período fijo: un test de arquitectura obliga a que hereden de `PeriodicWorker`. Además tiene dos
esperas que no son workers. Lo más grave:
- **El asistente** busca turnos cada 100 ms, lo controla cada 200 ms mientras corre y el stream hacia el navegador lee cada
  100 ms.
- **El outbox de correo y WhatsApp** despierta cada 10 s y manda hasta 25 por vuelta, así que una respuesta espera hasta
  10 s.
- **La entrada de WhatsApp** se entera por un aviso en memoria de una sola copia, o a los 30 s.
- **Workers que preguntan aunque no haya nada:** los avisos de presupuesto cada 1 min, la recuperación de cuentas cada
  30 s, las difusiones y los chats esperando cada 1 min, el número de Plataforma cada 30 s.
- **Le faltan tres cosas que la base sí tiene:** el orden por chat, los 6 s por contacto y el reparto entre empresas: una
  difusión grande de una empresa atrasa a todas las demás.

El plan para el multitenant:
- La misma pieza: el aviso, la alarma, la regla común y los tests. El test que obliga a usar `PeriodicWorker` se cambia
  por el que prohíbe las esperas fijas.
- El outbox suma la empresa, la prioridad (códigos, conversaciones o envíos masivos) y la clave de orden por chat, con los
  6 s por contacto y el reparto justo entre empresas.
- Los trabajos por empresa dejan de recorrer las empresas de a una.
- Siguen con reloj las limpiezas y la sincronización de plantillas con Meta. Meta también avisa esos cambios por webhook:
  se evalúa en el corte.
- Antigravity propuso avisos por Redis con un sondeo de respaldo cada 5 a 10 s; se descartó por la regla de no preguntar
  por las dudas. La conexión que escucha va directa a PostgreSQL, así que convive con PgBouncer. Si con miles de empresas
  el aviso de PostgreSQL llegara a frenar los commits, se cambia el aviso por Redis sin tocar el resto.

### Lo que no cambia

- La cola en la base, cifrada y dentro de la transacción del caso de uso
  ([ADR 0015](../decisions/0015-colas-transaccionales-cifradas.md)).
- El orden de cada envío: reservar, llamar afuera sin transacción y confirmar en otra. Lo incierto no se repite
  (ADR 0015 y ADR 0018).
- El orden por chat, los 6 s por contacto y la prioridad de las respuestas sobre los avisos.
- Las reglas de negocio, las pantallas y los servicios.

### MassTransit y RabbitMQ

Dan hecho el aviso, los mensajes programados, los eventos entre módulos, los reintentos y la cola de errores. No resuelven:
- **La cola en la base sigue:** ninguna transacción abarca PostgreSQL y RabbitMQ a la vez, así que lo que se guarda para
  mandar sigue pasando por una tabla.
- **El outbox de MassTransit también pregunta en reposo:** su servicio de entrega consulta la base cada `QueryDelay`
  cuando no hay mensajes.
- **Las reglas propias siguen siendo nuestras:** los 6 s por contacto que exige Meta, la ráfaga del agente, que lo
  incierto no se repita y las secuencias de ARCA.

Cuestan la licencia de MassTransit 9 (el objetivo publicado es de USD 400 por mes para una pyme, sin precio final; la 8,
gratis, recibe arreglos sólo hasta fin de 2026), un RabbitMQ por empresa (de USD 10 a 40 por mes en un contenedor propio,
o desde unos 19 en CloudAMQP) y reescribir los 25 workers de la base y los 17 del multitenant.

### Lo que queda por decidir, al llegar a su corte

- Los plazos de purga de las tablas que hoy no borra nadie.
- La vigencia de cada tipo de envío.
- Cuándo empieza el multitenant.

**Hecho cuando:**
- ningún worker tiene un bucle con espera fija;
- sin trabajo, la app no consulta la base;
- lo que se guarda para mandar sale sin esperar una vuelta;
- está publicado en dev y en cada cliente y medido.
