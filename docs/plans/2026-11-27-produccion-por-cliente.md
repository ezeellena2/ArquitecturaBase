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
  cada empresa conecta su propia cuenta, con su verificación y su medio de pago. **Revisada el 2026-12-14 (A3, AB-370):**
  el número sigue en el portfolio del titular, pero en una app propia de la instalación, con su System User, su App
  Secret y su palabra de verificación ([credenciales propias](../deploy/produccion-por-cliente.md#credenciales-propias-de-cada-instalación)).
- **PR11. Con qué cuenta salen los correos.** Por defecto, la de Gmail del titular, con su cupo de unos 500 por día
  repartido con `EMAIL_DAILY_LIMIT` entre las instalaciones que la usan. Una cuenta por cliente o un proveedor
  transaccional, cuando el cupo no alcance. **Revisada el 2026-12-14 (A3, AB-370):** una casilla por instalación, la del
  dominio del cliente cuando la tiene; dev sigue con la Gmail del titular.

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
| PR13 | La tabla estima con precios por modelo que carga el administrador (USD por millón de tokens de entrada y de salida, y por minuto de audio), con revisión y 409. Sin precio, el modelo no suma y la pantalla lo dice. El resumen puede mostrar por separado el gasto del proyecto OpenAI en UTC | Sin precios en el código. La credencial de lectura queda en el [servicio de costos](../deploy/costos.md) |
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
   ([AB-269](https://ezequielellena0003.atlassian.net/browse/AB-269)).
5. **La prueba a mano del despliegue:** restaurar a un momento dado
   ([AB-14](https://ezequielellena0003.atlassian.net/browse/AB-14)). Que dos instalaciones no comparten nada se comprobó
   en Azure el 2026-12-25 y se cerró al día siguiente
   ([AB-21](https://ezequielellena0003.atlassian.net/browse/AB-21)).
6. **El log del sondeo vacío**, terminado y cerrado el 2026-12-26
   ([AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271)). Con
   [RabbitMQ y Hangfire](#mensajería-con-wolverine-y-jobs-con-hangfire-mw-2026-12-07) nadie pregunta si hay trabajo: de unas 1.800
   líneas por hora de cada texto se pasó a 4 en todo un día, y lo cuida `RabbitHealthTests`. El gasto de CPU en reposo sigue en
   [AB-373](https://ezequielellena0003.atlassian.net/browse/AB-373): falta sacar los relojes que
   [se despiertan sin gente](../architecture/backend.md#trabajo-en-reposo).

## Fuera de este plan

- Pasar los clientes al multitenant, con sus datos: plan aparte cuando el multitenant esté listo.
- Compartir un servidor de PostgreSQL entre clientes para bajar el costo: se decide si el costo lo pide.
- Red privada para la base y Key Vault: siguen en [verificación y producción](verificacion-y-produccion.md#despliegue-y-operación).

## Marca por empresa (ME)

Estado: **el titular eligió ME1-A y ME3-B el 2026-11-27. T9 a T15 están en `main` (back y front) con sus tests en verde,
publicadas en dev y en producción, con la marca cargada a mano en producción el 2026-11-28.** Falta:
- el logo en el encabezado del PDF de una respuesta (módulo de Formularios,
  [AB-269](https://ezequielellena0003.atlassian.net/browse/AB-269)).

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

**Enmienda del 15/12/2026, AB-291.** La marca continúa como dato de instalación y PR3 sigue vigente. El [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md) reemplaza la salida a una aplicación aparte para necesidades exclusivas por [módulos privados dentro de la misma app](#extensiones-privadas-por-empresa). La composición privada sigue pendiente.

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

## Extensiones privadas por empresa

**15/12/2026 · AB-283 y AB-291 · Diseño aprobado. Desde el 23/12/2026 están hechas CE-P1 y CE-P2; faltan CE-P4 y CE-P5. CE-P3 se cerró sin hacer el 28/12/2026.** El [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md) resuelve la [comparación de opciones](../reviews/2026-12-07-antigravity-codigo-por-empresa-comparacion.md). El primer ensayo termina cuando una instalación aislada puede usar un módulo vacío y otra no puede verlo. Las reglas de negocio y la migración de datos de cada empresa tienen su propio plan privado.

### Límites y armado

- **CE1 y CE8.** Llevar a la base toda capacidad general desde el primer uso. Resolver valores, marca y opciones con configuración. Reservar el repositorio privado para comportamiento exclusivo. Un directorio por empresa con `backend/`, `frontend/`, `tests/` y `docs/` según se necesiten. El nombre del directorio es interno. Sólo identificadores opacos y estables en las rutas técnicas. Sin dependencias entre carpetas.
- **CE2.** El núcleo ofrece puntos de composición explícitos vacíos que funcionan sin el repositorio privado. En el espacio privado se agregan las capas bajo `Modules/<id>`, las pruebas y las funciones de `src/features/<id>`. El manifiesto del armado fija el catálogo permitido. Ningún escaneo automático de ensamblados o carpetas en producción.
- **CE6.** En la PC, clonar el repositorio privado al lado de los públicos. Un comando privado arma en una carpeta temporal externa a los árboles públicos y arranca Aspire y el SPA allí. Sólo se copian fuentes permitidas. Excluir documentación, datos operativos, archivos de entorno y credenciales. Cerrar con `aspire stop`. El CI público, los bots y la aplicación sin extensiones siguen funcionando de manera independiente.
- **CE7.** Un cambio de cualquiera de los tres repositorios se prueba fijando los dos commits públicos de una misma ejecución verde y el commit privado. Volver a verificar ese conjunto ante cada actualización. Registrar las tres revisiones, versiones de herramientas, módulos, migraciones y huellas del paquete para poder reproducirlo. No mantener ramas por cliente.

### Activación y datos

1. **CE3.** Cada instalación recibe una asignación administrada por el operador. Cruzarla con los módulos presentes en el manifiesto y `Modules:<id>:Enabled`, apagado de origen. Una instalación sin asignación sigue sólo con la base. Si intenta activar un módulo ajeno o desconocido, rechazar el despliegue. Un administrador funcional no puede modificar la asignación. En dev trabajar con datos sintéticos y probar cada asignación por separado.
2. Aplicar el [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md) también en la composición privada. Sin activación quedan afuera servicios, rutas, OpenAPI, permisos efectivos, recursos, avisos, jobs y consumidores. Al desactivar, detener y conciliar trabajos pendientes antes del cambio. Registrar permisos vía `IPermissionCatalogSource` y recursos localizados dentro de cada módulo. El cierre alcanza incluso a administradores.
3. En la misma base de la instalación, asignar `DbContext`, esquema, historial, snapshot y bundle de EF propios por módulo. Aplicar primero el bundle común y luego únicamente los asignados y habilitados, en orden estable. Apagar conserva las tablas. No tocar el snapshot común. Una operación mixta usa una única llamada a `IUnitOfWork.ExecuteInTransactionAsync`. El contexto privado comparte conexión y transacción con el principal, se alista antes de escribir y guarda antes del único commit. Una falla revierte ambos y sus eventos. Probar con PostgreSQL real de ensayo.
4. **CE4.** Compartir identidad, sesión, permisos y biblioteca visual. El servidor entrega sólo el manifiesto autorizado. Servir paquetes por identificador y verificar el acceso antes de estáticos y del fallback del SPA. Un módulo ausente devuelve 404 incluso por URL directa. Separar traducciones, fragmentos, mapas, cachés y precargas. Revisar `ModuleBoundaryTests`, `featureDependencies.test.ts`, `ErrorCodeTests` y `ResourceParityTests` en el armado privado.

### Publicación y operación

**CE5.** Mantener PR3. El flujo público sólo valida la base. El flujo privado descarga los insumos públicos fijados, compila y prueba las extensiones, y publica en un registro privado bajo control del operador. Una sola imagen probada en dev y un conjunto de bundles identificados por huella. Producción promueve ese mismo conjunto sin recompilar. Cada instalación ejecuta únicamente los bundles que le corresponden. Si falla una migración, detener la promoción y recuperar el estado probado antes de reintentar.

Conservar la aprobación obligatoria para cada destino. En una promoción integrada, el control actual de producción sólo puede autorizar una referencia opaca a una corrida aprobada. El ejecutor privado debe verificar aprobación, destino y huella antes de usar una identidad acotada. Ningún secreto, fuente, nombre de empresa, vínculo de descarga o artefacto privado pasa por el flujo público. La identidad pública no debe poder leer la imagen compuesta. **Bloquear la salida** hasta demostrar esas garantías en ensayo, incluidos rechazo, repetición y pérdida de permisos. No asumir que trasladar el workflow a un repositorio privado preserva los revisores obligatorios de GitHub.

La separación lógica no protege frente a quien pueda extraer la imagen completa. Si una instalación necesita acceso al registro o administración por un tercero, revisar el modelo antes de entregarle esa imagen. Para volver atrás verificar compatibilidad de esquema y huella anterior. Si hay cambios incompatibles, detener escrituras y ensayar restauración o avance correctivo. Medir minutos de CI y tiempos de promoción durante el piloto.

**Documentación.** Un proyecto de documentación por empresa apunta sólo a su carpeta `docs/` con `docs.json` propio. Mantener nombre, colores, dominio, navegación y control de lectura independientes. El acceso al repositorio compartido queda reservado a mantenedores autorizados para todas las empresas. Separar el manual destinado al cliente de revisiones internas, consultas sensibles y operación de infraestructura. Antes de habilitar lectores probar acceso permitido y denegado de dos perfiles diferentes, búsqueda, enlaces, descargas y vistas previas. Un nombre o color diferente no garantiza aislamiento.

**CE9.** El paso a multitenant queda para su plan. Antes de compartir proceso o base habrá que revisar resolución de empresa por solicitud, conexiones, migraciones, colas, cachés, identidad, archivos y trabajos programados.

### Etapas de implementación

Cada etapa se verifica con datos sintéticos, conserva la base pública operativa y registra evidencia antes de habilitar la siguiente. Los caminos de las guías son relativos a la raíz de cada repositorio.

#### CE-P1 · Armado privado y desarrollo local reproducible (AB-377)

**Hecho el 23/12/2026.** Cómo se usa: [armado privado](../../harnesses/private-build/README.md). Un comando arma la aplicación en una copia
aparte, sin remoto, desde un commit de cada repositorio: los dos públicos de una misma corrida verde de `main`, o los que haya en la PC con
`--draft`. Sólo viajan las fuentes de cada módulo. Queda un registro con las revisiones, las versiones, los módulos, las migraciones y la
huella.

- **Probado** con dos empresas inventadas: alta, cambio y baja de un módulo, la aplicación sin ninguno, las reglas de arquitectura sobre el
  paquete completo, y el ingreso a la aplicación levantada desde la copia. Los tres repositorios quedan como estaban.
- **Falta probarlo en la PC del titular**, con Windows: `--pin`, que baja un archivo de la corrida de GitHub, y `--start`, con sus claves.
- **Pasó a otra etapa.** Las fuentes del front, a CE-P4. Comprobar que nada privado llega a un paquete o a un registro público, a CE-P5,
  porque en ésta no se publica.

#### CE-P2 · Composición por instalación y permisos del módulo privado (AB-378)

**Hecho el 23/12/2026.** Cómo se escribe y se prende un módulo: [código propio de una empresa](../guides/codigo-propio-de-una-empresa.md).
`Program` tiene un punto vacío que completa el armado. La asignación a cada instalación va dentro del paquete, cada módulo viene apagado y
prender uno ajeno, o que el paquete no trae, corta el arranque.

- **Probado** con una instalación vacía y dos distintas: rutas, OpenAPI, permisos, reportes, textos, un trabajo por reloj y un aviso están
  sólo en la suya. Lo ajeno da 404 también con una sesión de administrador.
- **Queda para el primer módulo que los use:** del trabajo y del aviso se comprueba que estén donde corresponde, no una corrida suya.
- **Para leer datos de un sistema de la empresa** se sumó la [lectura fija](../features/bases-externas.md#lecturas-de-un-módulo) (AB-442).

#### CE-P3 · Transacción y migraciones por módulo privado (AB-379)

- **Cerrada sin hacer el 28/12/2026.** Ningún módulo guarda datos propios: los previstos sólo leen la base de su empresa. Se retoma, con lo que
  sigue, con el primero que lo necesite.
- **Épica AB-2.** CE-P2. Requiere una base efímera de integración.
- **Leer.** Back: AGENTS.md, src/ArquitecturaBase.Application/AGENTS.md, src/ArquitecturaBase.Infrastructure/AGENTS.md, src/ArquitecturaBase.Infrastructure/Persistence/AGENTS.md, src/ArquitecturaBase.Infrastructure/Persistence/Migrations/AGENTS.md, tests/AGENTS.md y tests/ArquitecturaBase.Api.IntegrationTests/AGENTS.md.
- **Prueba inicial.** Primero forzar un fallo tras una escritura en cada contexto. Probar que no persisten filas ni eventos y que la instalación ajena no recibe esquema.
- **Implementar.** Registrar el contexto exclusivo en la conexión y transacción de la unidad de trabajo. Crear esquema, historial y bundle separados. Aplicar primero la base y después sólo los módulos autorizados. Conservar datos al desactivar.
- **Verificar.** Ensayar alta, actualización, repetición, fallo intermedio y recuperación. Comprobar que el snapshot público no contiene entidades particulares y que los avisos sólo salen tras confirmar.

#### CE-P4 · Navegación y archivos privados del SPA por instalación (AB-380)

- **Épica AB-7.** CE-P2. Dibujar estados y validar la experiencia antes de implementar.
- **Leer.** Front: AGENTS.md, src/AGENTS.md, src/app/AGENTS.md, src/features/AGENTS.md, src/locales/AGENTS.md, src/test/AGENTS.md. Back: AGENTS.md, src/ArquitecturaBase.Api/AGENTS.md, src/ArquitecturaBase.Api/Hosting/AGENTS.md, tests/AGENTS.md y tests/ArquitecturaBase.Api.IntegrationTests/AGENTS.md.
- **El menú se separa por área, no por tipo de pantalla** (pedido del titular, 24/12/2026). Una pantalla propia dice su área, igual que un
  reporte ([AB-455](../features/reportes.md#en-el-menú)), y comparte el menú con los reportes y los formularios de esa área. Falta que un
  área admita grupos, como «Despachos» adentro de «Depósito», y que cada módulo diga el orden y el dibujo de sus pantallas. El área de un
  reporte ya es obligatoria desde AB-456, así ninguno queda en «Reportes».
- **Prueba inicial.** Primero cubrir featureDependencies, URL profunda y descarga directa de archivos de un módulo apagado, incluidos mapas y caché.
- **Implementar.** Integrar rutas y navegación mediante el punto explícito del SPA. Separar paquetes, recursos e idiomas por identificador opaco. Servirlos con control del servidor antes de estáticos y fallback. Reutilizar diseño, sesión y región de la instalación.
- **Verificar.** Probar dos instalaciones y una vacía con el mismo paquete. Verificar menú, permisos y rutas con Playwright y Vitest. Inspeccionar precargas, traducciones y errores para descartar filtraciones.

#### CE-P4a · Portada pública por instalación

**Aprobada por el titular el 02/01/2027. Ese día quedaron programados y publicados los seis cortes, con el aislamiento comprobado en las instalaciones.** Es el primer corte de CE-P4: una sola pantalla, `/` sin sesión. El menú y las
pantallas con permiso siguen en CE-P4. Los diseños ya elegidos están en el repositorio privado, en `portada/` de cada empresa.

**Cómo queda.** La portada es un componente de React del módulo privado. Reemplaza la pantalla entera, con su propio encabezado y pie, y su
botón va a `/login`, que no cambia. Una instalación sin portada propia sigue con la genérica.

- **Un paquete lleva las portadas de todas**, así que esconderla en el navegador no alcanza. Lo que compila cada módulo va a
  `/assets/modules/<Id>/` (código, estilos, letras, imágenes y textos) y el servidor responde 404 si ese módulo no está prendido. En el
  código común sólo quedan el Id opaco y los nombres de archivo.
- **Quién la tiene** lo dice la presentación pública (`/api/settings/presentation`): `installedFeatures` suma
  `private-landing:<Id>`.
- **Mientras llega la presentación** se ve la carga, no la genérica. Si la presentación o la portada no cargan, aparece la genérica, para
  que siempre se pueda ingresar.
- **Idioma.** Cada portada trae sus textos en español e inglés y conserva el selector.
- **Letras e imágenes** van adentro del paquete: la política de seguridad no deja pedir letras a otro sitio.
- **Una portada por instalación.** El armado rechaza dos. Un módulo puede ser sólo una portada, sin código del back.

Descartado: una página HTML suelta servida por el servidor. En `/` también vive el tablero de quien ya ingresó, y habría que decidir en dos
lugares cuál de los dos se muestra.

| Corte | Repositorio | Qué | Prueba inicial |
|---|---|---|---|
| 1 | Front | El pie de la portada genérica usa el nombre de la instalación en lugar de «Tu organización» | Con marca cargada, el pie dice su nombre |
| 2 | Front | Registro de módulos privados, vacío en público; `/` elige portada propia, carga o genérica; archivos de cada módulo en su carpeta | Las tres situaciones y la falla de carga |
| 3 | Back | Id de la portada en la presentación; 404 de `/assets/modules/<Id>/` ajeno o apagado, antes de los archivos estáticos | Dos instalaciones y una vacía con el mismo paquete |
| 4 | Back, armado | `frontend/` de cada módulo viaja a la copia; módulo sólo con portada; `--test` corre también las pruebas del front; dos empresas inventadas con portada | Una portada ajena no aparece en el código común |
| 5 | Privado | Una portada por empresa, cada una en su cambio, comparada con su diseño en 1440, 1280, 390 y 320 | Botón a `/login` y textos en los dos idiomas |
| 6 | Publicación | Corrida verde de la base, `--pin`, paquete y publicación en cada instalación con aprobación | La portada propia se ve y la dirección de la ajena da 404 |

Una instalación que recibe su primer módulo privado deja de publicarse desde el flujo público y pasa al privado. Necesita antes su archivo en
`instalaciones/` y sus permisos en Azure, que se crean una vez con el sí del titular.

#### CE-P5 · Promoción privada por huella y ensayo de recuperación (AB-381)

- **Épica AB-1.** No espera a CE-P3, cerrada sin hacer, y a CE-P4 sólo si el módulo trae pantallas que no sean reportes. Antes de modificar producción, demostrar en ensayo la aprobación efectiva y el aislamiento del paquete.
- **Leer.** Back: AGENTS.md, .github/workflows/AGENTS.md, docs/AGENTS.md, tests/AGENTS.md y tests/ArquitecturaBase.Api.IntegrationTests/AGENTS.md. Front: AGENTS.md.
- **Prueba inicial.** Primero rechazar una huella cambiada, una corrida no probada, un destino incorrecto y una promoción sin aprobación. Probar que un reintento no duplica migraciones.
- **Implementar.** Validar en dev el paquete privado completo y su manifiesto. Promover por digest sin recompilar bajo PR3. Mantener el control de producción existente y comprobar que el flujo público jamás obtiene el paquete privado. Ensayar el primer módulo vacío y su retirada en un entorno aislado.
- **Verificar.** Comparar huellas, migraciones, identidad y salud. Ensayar vuelta al paquete previo compatible y bloqueo ante esquema incompatible. Documentar costos medidos y operación. La publicación real requiere una aprobación independiente.

Para cerrar cada etapa, registrar revisión, pruebas, riesgos y recuperación en el plan. Actualizar las fuentes canónicas que correspondan y conservar fuera de la base pública toda evidencia particular de una instalación.

## Los workers esperan un aviso (AV, 2026-12-06)

Reemplazado el 2026-12-07 por [mensajería con Wolverine y jobs con Hangfire](#mensajería-con-wolverine-y-jobs-con-hangfire-mw-2026-12-07)
([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md)). El corte AV1, la pieza del aviso
propio, quedó commiteado (`6e05bbdf`) y se saca en MW1. El análisis completo sigue en el historial de Git de este archivo
(`10acdc95`).

## Mensajería con Wolverine y jobs con Hangfire (MW, 2026-12-07)

**Actualización del 2026-12-15 ([ADR 0049](../decisions/0049-cero-consultas-de-descubrimiento-en-reposo.md) y [ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md)).** El punto 3 de la decisión original queda reemplazado. El AppHost usa RabbitMQ y calendario pasivo. La prueba local mide reposo con una y dos réplicas y otra verifica recuperación del último encargo confirmado sin recibir otro pedido. El [corte por instalación](../guides/mensajeria-rabbitmq.md) se hizo el 2026-12-17 en las dos de producción.

Estado: **decidido el 2026-12-07 ([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md),
[AB-292](https://ezequielellena0003.atlassian.net/browse/AB-292)) y terminado; se cerró el 2026-12-26 con
[AB-393](https://ezequielellena0003.atlassian.net/browse/AB-393), el paso a RabbitMQ.** Sale de
[AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271) y de [AB-288](https://ezequielellena0003.atlassian.net/browse/AB-288).

Decisiones del titular del 2026-12-07:
1. **Lo que se prende solo va con Wolverine** y su outbox transaccional, en colas locales durables, sin otro servidor.
2. **Los jobs por reloj van con Hangfire,** porque Wolverine no trae un panel gratuito para ver los jobs, correrlos a mano y
   reintentarlos.
3. **La revisión periódica de Wolverine va cada 30 s.** Suelta lo programado y recupera lo que quedó a medias si la app se
   cayó; con la app viva, una falla se reintenta en el acto.

Lo técnico que fija el ADR sin otra decisión:
- el outbox entra en `IUnitOfWork`: se vacía después de confirmar y se descarta si no confirma;
- los mensajes llevan sólo ids, y el contenido sigue cifrado en nuestras tablas;
- los handlers son adaptadores con registro explícito;
- los mensajes de un contacto van a una partición secuencial, y los 6 s y la ráfaga esperan en memoria;
- Wolverine en la versión 6.67, en modo Solo.

**Mientras tanto.** Las tres instalaciones llevan `Logging__LogLevel__<categoría>=Warning` para cuatro servicios:
`WhatsAppChatDispatchService`, `WhatsAppFlowDispatchService`, `FormPublicationDispatchService` y
`FormActionDispatchService`. Se saca en MW7.

### Qué pasa con cada worker

Son los 25 que corren todo el tiempo, contados el 2026-12-07.

| # | Worker | Hoy | Pasa a | Corte |
|---|---|---|---|---|
| 1 | Entrada de WhatsApp | Aviso en memoria o 30 s; 2 s con pendientes | Mensaje de Wolverine por contacto; la ráfaga espera en memoria | MW2 |
| 2 | Asistente (4 carriles) | Cada 1 s | Mensaje de Wolverine por turno, en una cola de 4 a la vez | MW2 |
| 3 | Retención del asistente | 1 s, 30 s y 60 min | Cierre de turnos vencidos programado a su hora; la purga, job de Hangfire | MW2 y MW6 |
| 4 | Salida de WhatsApp | 2 s; Redis cada 250 ms | Mensaje de Wolverine por contacto; los 6 s esperan en memoria | MW2 |
| 5 | Respuestas de Flows | Aviso en memoria o 30 s | Mensaje de Wolverine | MW2 |
| 6 | Correo | 0,5 s | Mensaje de Wolverine | MW3 |
| 7 | Acceso por WhatsApp | 0,5 s; reintento en memoria cada 6 s | Mensaje de Wolverine | MW3 |
| 8 | Acciones de formularios | 2 s | Mensaje de Wolverine; las consultas, programadas | MW4 |
| 9 | Publicación de formularios | 2 s, una por vuelta | Mensaje de Wolverine | MW4 |
| 10 | Relectura de documentos | 5 s | Mensaje de Wolverine | MW4 |
| 11 | Catálogos externos | 5 min | Job de Hangfire | MW6 |
| 12 | Publicación de Flows | 2 s, una por vuelta | Mensaje de Wolverine | MW4 |
| 13 | Retiro de Flows | 2 s, uno por vuelta | Mensaje de Wolverine, al cambiar el formulario o la sesión | MW4 |
| 14 | Soporte | Aviso en memoria o 30 s; 3 s esperando la IA | Mensaje de Wolverine | MW5 |
| 15 | Fallas de la app | Cola en memoria | Queda igual, a propósito | — |
| 16 | Comprobantes de ARCA | 2 s sin trabajo | Mensaje de Wolverine | MW5 |
| 17 | Robot de ARCA, lado de la plataforma | 30 s | Mensaje de Wolverine | MW5 |
| 18 | Robot de ARCA, lado de la empresa | Cola en memoria | Queda igual, a propósito: lleva la clave fiscal | — |
| 19 | Aviso del certificado de ARCA | 1 h | Job de Hangfire | MW6 |
| 20 a 25 | Limpiezas: mensajes de WhatsApp, borradores, documentos recibidos, pedidos cerrados, datos del ingreso y archivos privados | Su reloj | Jobs de Hangfire | MW6 |

La regla común de errores sale de la lista que tenía AV:
- todo reintento largo queda programado en Wolverine, no en memoria;
- lo incierto nunca se repite a ciegas;
- todo trabajo tiene un final explícito;
- lo que falla o espera a una persona se ve en una pantalla con permiso;
- cada tabla de cola dice quién la purga;
- lo que ya no sirve no sale tarde: cada tipo de envío tiene su vigencia, que se fija en su corte.

### Cortes

Antigravity revisa el ADR y este plan en paralelo con MW1 ([AB-293](https://ezequielellena0003.atlassian.net/browse/AB-293)), y
lo que encuentre se aplica sobre lo hecho. Los tickets llevan la etiqueta `mensajeria`. Cada corte entra a `main` apenas anda, con sus tests: el build sin advertencias,
los unitarios y `ArchitectureTests` enteros y la integración de lo que cambió. Publicar en dev va con el sí del titular.

1. **MW1, la base** ([AB-294](https://ezequielellena0003.atlassian.net/browse/AB-294)). Ningún worker cambia todavía:
   - sacar la pieza de AV1;
   - Wolverine 6.67 en modo Solo, con colas locales durables, el outbox en `IUnitOfWork`, la revisión cada 30 s, sin
     métricas y con el log al mínimo;
   - reglas de arquitectura: handlers como adaptadores, sin el middleware transaccional de Wolverine, y mensajes sólo con
     ids;
   - tests con PostgreSQL de verdad: lo confirmado sale en el acto, también con dos unidades de trabajo en un scope; lo
     deshecho no sale; y lo guardado sin liberar sale después de una caída.

   Hangfire pasa a MW6, con su primer job y el panel (enmienda del ADR 0039).
2. **MW2, la respuesta de WhatsApp, hecho el 2026-12-07** ([AB-295](https://ezequielellena0003.atlassian.net/browse/AB-295)): la entrada, los carriles y el cierre de turnos de la IA, la salida y las respuestas
   de Flows. La demora se mide con `WhatsAppAssistantLatencyIntegrationTests` antes y después ([whatsapp](../features/whatsapp.md)):
   la salida pasó de 2,18 a 0,40 s y del proveedor de audio al envío, de 1,78 a 0,66 s.

   - **MW2a, las respuestas de Flows, hecho el 2026-12-07.** El guardado del webhook publica el aviso en su unidad de
     trabajo, y `WhatsAppFlowRepliesPendingHandler` corre la vuelta, que dice si hace falta otra: enseguida si el
     lote vino lleno y, si no, cuando vence la próxima respuesta, también la que espera su reintento después de fallar
     (`WhatsAppFlowReplyRoundService`). `WhatsAppFlowRepliesStartup` avisa al arrancar si quedó alguna pendiente (ajuste del 2026-12-12, A1 de la revisión
     integral: antes, una que fallaba esperaba a la próxima respuesta). Los avisos van de a uno, en la cola secuencial
     `whatsapp-flow-replies`. Se borraron el worker y su señal.
   - **MW2b, la entrada, hecho el 2026-12-07.** `WhatsAppInboundPending(ContactId)` va en 64 colas secuenciales por
     contacto. Lo publican en su unidad de trabajo el guardado del webhook, el cierre de una operación de la IA (el puerto
     neutral pasa a la UoW del cierre y el canal encuentra el contacto por el pedido), aceptar una sugerencia, pedir una
     transcripción y una captura Completed. `WhatsAppInboundRoundService` corre los pasos (`IWhatsAppInboundProcessor`, en
     Infrastructure) y dice cuándo vuelve: la ráfaga, el contacto tomado o un intento cercano esperan en memoria; un
     reintento de descarga vuelve a su hora, programado; un paso que falló, a los 30 s; lo que espera a la IA, con su
     cierre. Al arrancar, un barrido avisa a lo pendiente. Se borraron la señal, el sondeo y `InboundPollSeconds`.
     - Un chat que pasa a Asistente no avisa: su último mensaje se mira en la próxima vuelta del contacto
       (`WhatsAppChatModeService` ya tiene 8 dependencias).
   - **MW2c, la IA, hecho el 2026-12-07.** `AddTurn` publica `AiAssistantTurnPending` en la unidad de trabajo que acepta
     (H11), y la cola `ai-assistant` corre `RunningCapacity` avisos a la vez, en lugar de los carriles que preguntaban cada
     segundo. `AiAssistantTurnService` toma el siguiente con el corredor (`IAiAssistantTurnRunner`: el coordinador con el
     vaciado de I12) y dice cuándo vuelve: enseguida si quedan pendientes, a los 30 s si no pudo tomar. Aceptar y tomar un
     turno programan su cierre (`AiAssistantTurnDue`, con `IMessageOutbox.Schedule`), y `ExpireAsync` lo cierra a su hora
     con el aviso al canal. Al arrancar, un aviso por pendiente, hasta el tope. La retención corre cada 60 min (H12), con
     la conciliación por lotes como respaldo. Se borraron los carriles y `WorkerPollingSeconds`.
   - **MW2d, la salida, hecho el 2026-12-07.** `WhatsAppOutgoingPending(ContactId)` va en 64 colas secuenciales por contacto, como
     la entrada (H7). Lo publican el repositorio que agrega el envío (H11) y el reintento manual de un aviso. La vuelta de
     Application (`WhatsAppOutgoingRoundService`) corre el procesador de Infrastructure, que manda el envío más viejo de ese chat
     con la lease de Redis por teléfono, y dice cuándo vuelve: el ritmo de 6 s espera en memoria; el reintento y la recuperación
     de un envío en curso, programados. Al arrancar, un aviso por contacto con algo esperando. Cada chat corre por su lado, así que
     el orden entre chats de H31 deja de existir; dentro de un chat, se mantiene. Se borró el worker de la salida.
3. **MW3, el correo y el acceso por WhatsApp, hecho el 2026-12-07** ([AB-296](https://ezequielellena0003.atlassian.net/browse/AB-296)):
   - el contenido sigue cifrado en `QueuedDeliveries` (ADR 0015), con una migración aditiva (`SendFailures`) para contar los
     intentos transitorios de la cola de acceso sin cambiar el formato JSON cifrado (H25);
   - `EmailQueue` publica `EmailDeliveryPending` y `WhatsAppSendQueue` publica `WhatsAppAccessPending` con `IMessageOutbox.Publish`
     en la misma unidad de trabajo que agrega la fila, hacia las colas locales secuenciales `email-delivery` y `whatsapp-access`
     (`Email:ProcessInBackground` y `WhatsApp:ProcessAccessInBackground`), con sus barridos al arrancar (`EmailDeliveryStartup` y
     `WhatsAppAccessStartup`);
   - `EmailDeliveryRoundService` y `WhatsAppAccessRoundService` conducen una reserva por intento (`EmailDeliveryProcessor` y
     `WhatsAppAccessProcessor`), conservan la lease de Redis por teléfono con la salida del chat (`WhatsAppDispatchCoordinator`, H5),
     esperan en memoria sólo los tramos cortos (≤ 5 s en correo, ≤ 6 s en WhatsApp) y programan en Wolverine las esperas mayores,
     descartan como vencido todo código cuyo reintento caería en o después de `ExpiresAtUtc`, dejan incierto y sin reenvío todo corte
     durante el cuerpo SMTP o el POST a Meta (ADR 0018) y devuelven a pendiente lo cortado por el apagado antes del proveedor;
   - se borraron `EmailBackgroundService`, `WhatsAppSenderBackgroundService`, `IMessageSource` e `IdleMessageSource`;
   - queda para **MW6** pasar la purga periódica de `QueuedDeliveries` vencidos (cuando no entran reservas) a un job de Hangfire
     (H12).
4. **MW4, formularios y Flows, hecho el 2026-12-08** ([AB-297](https://ezequielellena0003.atlassian.net/browse/AB-297)):
   - cinco colas locales secuenciales de Wolverine (`form-publications`, `form-actions`, `form-document-rereads`, `whatsapp-flows` y `whatsapp-flow-deprecations`), con sus `*RoundService`, procesadores y barridos de arranque (`*Startup`), respetando `BusinessForms:{PublicationWorker,ActionWorker,DocumentRereadWorker}:ProcessInBackground` y `WhatsApp:ProcessFlowsInBackground`;
   - cruces entre módulos por puertos neutrales en `Application/Interfaces/Channels` (`IStructuredFormPublicationSignal`, `IStructuredFormRetirementSignal`, `IStructuredRecordActionSignal` y colección `IAssistantOperationCompletionSignal` con `TryAddEnumerable`, H12);
   - el retiro de Flows programa además una vuelta para el `MAX(ExpiresAtUtc)` de las sesiones abiertas de versiones ya no usadas, así retira por reloj cuando vencen sin respuesta (H8);
   - el tope de tres lanzamientos consecutivos por documento en la relectura (`MaxThrows = 3`) se persiste en `FormDocumentProposals.RereadThrowIds` (`AddFormDocumentProposalRereadThrows`, H12), sin diccionario en memoria;
   - se borraron `FormPublicationBackgroundService`, `FormActionBackgroundService`, `FormDocumentRereadBackgroundService`, `WhatsAppFlowBackgroundService` y `WhatsAppFlowDeprecationBackgroundService`.
5. **MW5, Soporte y ARCA, hecho el 2026-12-08** ([AB-298](https://ezequielellena0003.atlassian.net/browse/AB-298)):
   - tres colas locales secuenciales de Wolverine (`helpdesk-dispatches`, `arca-vouchers` y `arca-platform-robots`), con sus `*RoundService`, procesadores y barridos al arrancar (`*Startup`), respetando `Helpdesk:Worker:ProcessInBackground`, `Arca:Invoicing:Worker:ProcessInBackground` y `Arca:Robot:{Enabled,ProcessInBackground}`;
   - el despacho de Soporte cubre pedidos y respuestas (`HelpdeskReplyDispatchService`, H12), despierta al cerrar la clasificación con IA por `IAssistantOperationCompletionSignal` (`helpdesk-classification`) o en su tope programado de un minuto sin bucle de 3 s, y no realimenta pedidos «Sistema» cuando Jira cae o vence;
   - los comprobantes de ARCA mantienen la numeración secuencial estricta por punto de venta y tipo (ADR 0028), concilian antes de reenviar intentos inciertos, generan el PDF fiscal enseguida después del CAE en la misma ronda (H12) y avisan a formularios por `IStructuredRecordActionSignal`;
   - se borraron `HelpdeskDispatchBackgroundService`, `HelpdeskDispatchSignal`, `IHelpdeskDispatchSignal`, `ArcaVoucherBackgroundService` y `ArcaPlatformRobotBackgroundService`; quedan en memoria, a propósito, `HelpdeskFailureBackgroundService` (#15) y `ArcaCompanyRobotBackgroundService` (#18).
6. **MW6, los jobs, hecho el 2026-12-08** ([AB-299](https://ezequielellena0003.atlassian.net/browse/AB-299)):
   - Hangfire (`Hangfire.Core` y `Hangfire.AspNetCore` 1.8.25, `Hangfire.PostgreSql` 1.21.1, más pin de seguridad `Newtonsoft.Json` 13.0.4 por NU1903) entra en `Infrastructure/Jobs/` con `JobStorage` e `IJobFilterProvider` por contenedor de DI sobre el esquema `hangfire` (nunca `JobStorage.Current`, H2), servidor mínimo (`QueuePollInterval` y `SchedulePollingInterval` de 1 min, `WorkerCount = 1` y latido de 5 min, apagado por defecto en `ApiFactory` con `Hangfire:RunServerInBackground`) y sanitización de excepciones con vencimiento a 7 días en `hangfire.state` (`HangfireJobRunner`, `SanitizedFailedStateFilter` y `HangfireJobExpirationFilter`, H10);
   - diez jobs por reloj idempotentes y sin datos personales en sus argumentos (`IHangfireRecurringJob` con `TryAddEnumerable`): `queued-deliveries-retention` (purga horaria de `QueuedDeliveries` vencidos, H12), `identity-retention`, `private-file-cleanup`, `form-catalog-feeds` (cada 5 min, con salida rápida `EXISTS` cuando no hay catálogos vencidos o el origen externo no está activo, H14), `form-draft-retention`, `form-received-document-retention`, `arca-certificate-notice`, `whatsapp-message-retention`, `helpdesk-closed-request-retention` y `ai-assistant-retention`;
   - se borraron los ocho `BackgroundService` por reloj y `WhatsAppMessageRetentionService` dejó de heredar de `BackgroundService`;
   - el panel `/hangfire` autentica la cookie `IdentityConstants.ApplicationScheme` con el permiso `settings.manage` (`RequireAuthorization`, `StatsPollingInterval = 15 s` y sin cadena de conexión en pantalla, H9), abre `'unsafe-inline'` en `script-src` sólo bajo `/hangfire` y suma `/hangfire` en `BackendPrefixes`, `SpaHostingTests` y `vite.config.ts` del front. Un enlace desde el menú del SPA requiere su tablero de diseño antes de programarse y queda anotado.
7. **MW7, el cierre, en código el 2026-12-08** ([AB-300](https://ezequielellena0003.atlassian.net/browse/AB-300)):
   - hecho en el repositorio:
     - `BackgroundPollingTests` (y sus casos de control en `BackgroundPollingControls`): ningún `IHostedService` o `BackgroundService` propio usa `Task.Delay` ni `PeriodicTimer`, ni queda vivo fuera de `*Startup` salvo los dos lectores explícitos de `Channel` en memoria (`HelpdeskFailureBackgroundService` y `ArcaCompanyRobotBackgroundService`); en Application, `Task.Delay` sólo se admite en los `*RoundService` de Wolverine y en la espera acotada dentro del POST activo (`HelpdeskRequestService.WaitForTicketAsync`, H14);
     - `WolverineHealthCheck` en `/health` (`Healthy` normal, `Degraded` si `wolverine.wolverine_dead_letters` tiene mensajes o si el almacenamiento falla, sin degradar `/alive` y cacheado 60 s sobre `TimeProvider`, H14), más prueba de cero líneas de log `Information` en vueltas ociosas (`WolverineHealthTests`);
     - documentación actualizada en [backend.md](../architecture/backend.md) y en las reglas funcionales (`identidad`, `inteligencia-artificial`, `soporte`, `arca` y `whatsapp`);
   - en Azure, después del push:
     - el parche del log ya no está en ninguna de las tres instalaciones;
     - medido 18 h en las dos instalaciones de clientes el 13 y el 14/12 (paso 13 de la [revisión integral](../reviews/2026-12-12-claude-revision-integral.md), M1): el log en reposo quedó en cero, pero ningún minuto bajó de 0,01 vCPU y la CPU sube con la vida del proceso. Sigue en [AB-373](https://ezequielellena0003.atlassian.net/browse/AB-373);
     - H3, pendiente de la decisión del titular: con esa medición se recomienda mantener `Dynamic`. El arranque cuesta 8 a 12 vCPU·s y la primera respuesta de WhatsApp, unos 3 s más.
8. **MW8, el multitenant** ([AB-301](https://ezequielellena0003.atlassian.net/browse/AB-301), cerrado el 2026-12-26): sale de este plan. Es de su repositorio, que ya decidió RabbitMQ, con la empresa en cada mensaje; recibió este trabajo en el [traspaso](2026-12-16-traspaso-multitenant.md).

### Lo que dejó la revisión de Antigravity

El [informe de AB-293](../reviews/2026-12-07-antigravity-mensajeria-wolverine.md) se verificó contra el código de Wolverine
6.67.1, y el veredicto de cada hallazgo quedó al pie del informe. MW1 aplicó:
- H1;
- H2, salvo Hangfire;
- H3, con `Dynamic`;
- H4: el proveedor de los pedidos «Sistema» ignora Wolverine, JasperFx y Hangfire;
- H10: el vencimiento de la cola de errores.

El resto es de cada corte:
- **MW2:**
  - la salida encola «procesar el contacto» y drena nuestra tabla en orden, con 64 a 128 particiones y una sola espera
    corta por paso (H7, elegido por el titular el 2026-12-07);
  - la lease de Redis por teléfono sigue, por el cruce con el acceso por WhatsApp. La convivencia de revisiones al
    publicar no se cubre: el titular la juzgó muy improbable (H5);
  - el reloj que le queda a la retención de la IA pasa a 60 min hasta MW6 (H12);
  - el puerto de encolar entra donde reemplaza a un `*Signal` o en el repositorio que agrega la fila, porque 78 servicios
    ya tienen 8 dependencias (H11);
  - H3 queda para decidir con la medición en Azure (MW7): el primer mensaje de cada arranque paga la compilación de Wolverine
    (texto → envío 7,3 s contra 4,2 s antes de MW2); `Static` lo evita a cambio de generar el código en el build.
- **MW3 (hecho el 2026-12-07):** correo y acceso por WhatsApp corren con avisos de Wolverine sobre `QueuedDeliveries`; la purga periódica de `QueuedDeliveries` vencidos cuando no entran reservas pasa a un job de Hangfire en **MW6** (H12).
- **MW4 (hecho el 2026-12-08):**
  - el retiro de un Flow se programa para cuando vence la última sesión abierta (H8);
  - los cruces entre módulos van por puertos neutrales (`IStructuredFormPublicationSignal`, `IStructuredFormRetirementSignal`, `IStructuredRecordActionSignal` e `IAssistantOperationCompletionSignal` múltiple), y el tope de la relectura (`MaxThrows = 3`) queda persistido en `FormDocumentProposals.RereadThrowIds` (H12).
- **MW5 (hecho el 2026-12-08):** el despacho cubre pedidos y respuestas sin bucle de 3 s en la clasificación, ARCA drena por secuencia fiscal con el PDF enseguida después del CAE (H12) y los lectores en memoria (#15 y #18) se conservan sin tablas de Wolverine ni Hangfire.
- **MW6:**
  - el panel autentica la cookie de Identity con un permiso, abre `unsafe-inline` sólo en su ruta, pide autorización para
    no caer en el límite anónimo y suma su prefijo de backend (H9);
  - la cola de errores de Wolverine queda sin pantalla por ahora, por decisión del titular (H4): `/health` avisa si
    tiene algo, en MW7.
- **MW7:** la salud mira la memoria o cachea su consulta 60 s, y el job de catálogos sale enseguida si no hay vencidos (H14).
- **MW8:**
  - `Balanced`;
  - los esquemas los crea el dueño en las migraciones;
  - colas separadas por urgencia, con turno por empresa;
  - el panel, sólo para la plataforma (H6).
- **Errores, de MW2 a MW5:**
  - un resultado incierto termina bien en el handler y queda en nuestra fila;
  - los reintentos, la vigencia y el final `Failed` los resuelve el servicio, y la cola de errores queda para lo
    imprevisto (H4);
  - si hace falta, `RetrySchedule` se recupera de `6e05bbdf` (H13).

**Hecho cuando:**
- ningún worker propio busca trabajo con una espera fija;
- lo que se guarda para mandar sale al confirmar;
- los jobs se ven y se corren a mano en el panel;
- está publicado en dev y en cada cliente y medido.

## OpenRouter con créditos y proveedores directos

**Objetivo.** Mostrar en Consumo el gasto informado por cada vía de contratación, aislado por instalación. La empresa puede conservar OpenAI directo, usar OpenRouter o consultar ambos durante una transición. Las consultas de texto siguen la conexión elegida. El saldo es común al titular y las claves y el consumo se separan por espacio.

**Arquitectura.** Usar Adapter en dos límites distintos. Los adaptadores de costos traducen los formatos de cada proveedor a un importe por período. Los de inferencia traducen un pedido del asistente a un protocolo, con su propio catálogo, credencial y capacidades. El nombre del modelo no decide la factura. Por ejemplo, un modelo de OpenAI contratado por OpenRouter descuenta créditos sólo de OpenRouter.

**Tecnología.** Azure Container Apps, Entra, Key Vault, Node 24 y fetch en el servicio aislado. .NET 10 en la API de cada instalación y React, Zod y TanStack Query para la pantalla. Ejecutar en orden con la guía de validación de la plantilla. Marcar cada paso con su evidencia.

### Contrato e invariantes

| Límite | Entrada | Salida y condición de aceptación |
| --- | --- | --- |
| Navegador → API | `GET /api/ai/usage/costs?month=yyyy-MM`, sesión con `ai.read` (aparte de la tabla `GET /api/ai/usage` desde AB-441) | `providerCosts` por origen, acceso 401/403 intacto |
| API → servicio | `GET /costs/yyyy-MM`, bearer de identidad administrada | `month`, `checkedAtUtc` y `reports` con `provider` y `amountUsd`. Mantener el campo anterior del servicio para OpenAI mientras haya consumidores |
| Directorio central | `oid` validado por firma, vencimiento, emisor, audiencia y tenant | Un proyecto OpenAI y/o un workspace OpenRouter por instalación. Rechazar mapeos repetidos, identidades ajenas y parámetros de selección en la URL |
| Adaptador | Configuración privada, mes y reloj común | USD informado sin redondear a centavos. Cero si la respuesta válida no trae cargos. Importe nulo ante falta de datos fiables. Ausencia del origen si no fue configurado |
| Presentación | Reportes del mes UTC y estimaciones del mes local | Una tarjeta por origen. Separar Meta, importes locales y costos del proveedor. Evitar total combinado y doble conteo |

Ejemplo de respuesta del servicio con una fuente caída, válido para la prueba del consumidor.

```json
{"month":"2026-11","checkedAtUtc":"2026-11-27T15:00:00Z","amountUsd":null,"reports":[{"provider":"OpenAI","amountUsd":null},{"provider":"OpenRouter","amountUsd":0.0019475}]}
```

### Seguimiento del 16/12/2026

Alta individual con los tres espacios y el predeterminado separado. El asistente de alta creó una clave en el predeterminado, que quedó fuera de las instalaciones. Sin tarjeta, recargas ni tráfico nuevo. Clave de administración de sólo lectura de Analytics en el vault. La API de OpenRouter devolvió tres informes válidos y vacíos para diciembre. La validación de la dimensión en filas con cargos requiere tráfico autorizado.

El servicio actualizado de Azure devolvió HTTP 200 para las tres identidades, con dos importes de USD 0 cada una. Durante una lectura parcial, el reporte directo llegó nulo y el de créditos siguió disponible. La siguiente consulta recuperó ambos. Una solicitud sin token recibió 401. Pruebas locales aprobadas (6 del servicio, 15 de integración, 9.413 unitarias, 295 de arquitectura, 77 del front, 71 de arquitectura del front y 14 visuales). Build, TypeScript y lint sin errores. Pendientes del sitio, publicación de API y SPA, topes, saldo, claves de inferencia y verificación con tráfico autorizado.

### 1. Alta y límites operativos

- [x] Verificar titular, identidad y condiciones. Crear la cuenta de OpenRouter sin recargas automáticas ni medios de pago nuevos. Registrar tres espacios independientes, uno de desarrollo y dos de producción. Comprobar en el selector que son distintos y dejar el predeterminado sin tráfico.
- [x] Registrar fuera de Git la correspondencia entre la identidad de sistema de cada Container App y el UUID de su espacio. Verificarla en dos sentidos. No publicar los nombres de clientes, sus identificadores ni credenciales.
- [x] En Management Keys elegir sólo lectura de Analytics. Si el plan no permite limitar la clave, evaluar claves de lectura por espacio antes de otorgar administración. Guardar con referencia a Key Vault sólo para el servicio central. Las claves de inferencia pertenecen a cada instalación y van en su conexión cifrada.
- [ ] Acordar monto inicial, medio de pago y topes por espacio o clave con el titular antes de gastar. Mantener sin BYOK. Revisar las condiciones de datos del proveedor y deshabilitar rutas no aptas para datos de clientes. Sin claves compartidas entre empresas.
- [ ] Rotación de claves de inferencia dentro del mismo espacio sin perder el historial. Al recrear una identidad, revocar el vínculo viejo y probar 403 antes de habilitar el nuevo. No cambiar de workspace para rotar una clave.

### 2. Servicio y aislamiento

- [x] Escribir primero pruebas en `costs/costs.test.mjs` y `costs/openrouter.test.mjs`. Ejecutar `npm --prefix costs test` y verificar falla por adaptador ausente. Usar transportes falsos, dos UUID, misma fecha y cargos distintos.
- [x] Extraer la selección por identidad a `costs/reports.mjs`. Adaptar `costs/server.mjs` y `costs/Dockerfile`. Probar también el arranque con sólo OpenRouter. Mantener el lector existente en `costs/costs.mjs`. Resolver los orígenes habilitados por identidad, ejecutar en paralelo, limitar espera y aislar cada error. Sólo las respuestas resumidas cruzan el límite.
- [x] Implementar `costs/openrouter.mjs` con `POST https://openrouter.ai/api/v1/analytics/query`. Usar `metrics: ["credits_usage"]`, dimensión workspace, filtro `{field:"workspace",operator:"eq",value:uuid}`, límites UTC entre inicio de mes y el menor de ahora y el comienzo del siguiente. Comprobar el identificador o la etiqueta devuelta contra el mapa privado. No usar saldo, compras, costo BYOK ni el contador del mes actual para reconstruir el pasado.
- [x] Rechazar informes truncados, advertencias de filtro, filas de otro espacio, período inesperado, importes inválidos, 401/403/429, redirecciones, timeout o JSON roto. No convertir una ventana histórica rechazada en cero.
- [ ] Verificar con la API real resolución de etiquetas, límites de fechas y permisos antes del corte.
- [x] Verificar mes bisiesto, mes actual, días sin gasto, fracciones de centavo, dos fuentes simultáneas y falla parcial. Repetir `npm --prefix costs test`. Publicar imagen por digest sólo con los archivos del servicio y sin secretos.

### 3. API de la instalación

Rutas relativas a `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/`, `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/` y `tests/ArquitecturaBase.Api.IntegrationTests/Modules/ArtificialIntelligence/`.

- [x] Extender primero `AiUsageEndpointsTests.cs` con ambos orígenes, fallo parcial y monto cero. Ejecutar el filtro de la sección de verificación. Confirmar la falla por el campo faltante.
- [x] Modificar `Interfaces/Integrations/IAiProjectCosts.cs`, `Models/AiUsageModels.cs`, `Services/AiUsageService.cs` y `AiProjectCosts.cs`. Contrato tipado para orígenes, monto nullable y hora UTC. Preservar el dato individual de OpenAI para el consumidor anterior. Verificar el lector HTTP con informes sintéticos. Aceptar sólo el mes solicitado, orígenes conocidos sin duplicados y fechas UTC. Ningún controlador nuevo, permiso extra o migración de datos.
- [ ] Confirmar que la API local mantiene los modelos, precios y tokens ante la caída del servicio. Sin configuración no hay llamadas. Un fallo total no inventa proveedores ni gasto. Validar cancelación y conservar el límite HTTP. El navegador nunca recibe las claves o IDs de facturación.

### 4. Consumo y selector

Rutas relativas a `../ArquitecturaBaseFront/src/`.

- [x] Primero en `features/usage/pages/UsagePage.test.tsx` cubrir dos fuentes, sólo OpenRouter, sólo OpenAI, error parcial, cero, importes pequeños, navegación mensual y botón de actualización.
- [x] Actualizar `shared/api/aiUsage.ts`, `features/usage/usageModel.ts`, `features/usage/components/UsageSummary.tsx`, `features/usage/components/AiUsageZone.tsx` y `locales/{es,en}/usage.json`. Etiqueta clara de créditos consumidos, moneda, hora de consulta y diferencia con las estimaciones manuales.
- [x] Actualizar `test/visual/usageFixtures.ts` y comprobar `test/visual/usage.spec.ts` en ambos idiomas, 320, 390 y 1440 px. La tabla se desplaza dentro de su zona. Un reporte fallido conserva los demás. El selector sigue comparando precios sobre la misma carga estimada, sin repartir el gasto mensual.

### 5. Inferencia y extensiones independientes

| Contratación | Camino de texto | Fuente de costos y condición para habilitar |
| --- | --- | --- |
| OpenAI directo | Responses existente | Proyecto exclusivo con lectura de costos |
| OpenRouter con créditos | Proveedor OpenRouter de destino fijo, adaptador Chat Completions compartido y catálogo público | Analytics del workspace. Verificar GET de modelos, herramientas, respuesta y límites. No reenviar clave de OpenAI |
| Claude directo | Anthropic Messages existente | Adaptar el reporte de Anthropic sólo con desglose comprobado por empresa |
| Gemini directo | generateContent existente | Validar el proyecto y el alcance de facturación de Google Cloud |
| DeepSeek y Qwen directos | DeepSeek y Alibaba Model Studio existentes | Confirmar primero reporte económico por instalación. Un saldo global resulta insuficiente |
| Grok y Kimi directos | Ensayar Chat Completions compatible con cada host | Evaluar API de costos de xAI o Moonshot con credenciales independientes |
| Llama y Hermes | Según el alojamiento, compatible o vía OpenRouter | El operador de la infraestructura determina el gasto. Sin una fuente fiable mantener estimación etiquetada |

- [x] Revisar `docs/guides/configurar-ia.md`, ADR 0046, `Providers/ChatCompletions/` y `AiSettingsPage.tsx`. El proveedor OpenRouter usa el protocolo existente y un destino fijo propio. El contrato sintético prueba la URL, las herramientas y el catálogo de más de 1 MB sin autenticación. El editor busca por nombre e ID en ambos idiomas y conserva el modelo al escribir la clave.
- [x] Validar el cliente compilado contra el catálogo público sin Authorization ni inferencia. El 16/12/2026 devolvió 473 modelos de texto y 414 con herramientas. Se aceptan los alias con `~`. Pasaron los 55 contratos de adaptadores y los 18 casos de la conexión, 84 pruebas del front y 20 recorridos de configuración.
- [ ] En Dev abrir OpenRouter y buscar un modelo sin guardar. Confirmar al salir que proveedor, modelo y revisión originales siguen iguales. Conservar revisión, cifrado por destino, cuotas, validación de herramientas y reintentos actuales. Separar los perfiles de audio y documentos de la aptitud para texto.
- [ ] Por cada protocolo nuevo escribir primero prueba de contrato con respuesta sintética y rechazo de credenciales de otro destino. Agregar un adaptador dedicado sólo si el contrato no encaja. Para otro facturador crear lector en `costs/` con las mismas pruebas de aislamiento y fallo parcial, registrar su etiqueta y traducciones, verificar con una factura del período y documentar límites. No habilitar rutas automáticas que cambien de facturador sin autorización.

### 6. Verificación, publicación y reversión

- [x] Desde la raíz ejecutar `dotnet build ArquitecturaBase.slnx`, `dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence.AiUsageEndpointsTests"` y los proyectos Domain.UnitTests, Application.UnitTests y ArchitectureTests enteros. Usar el carril según la guía de validación. Exigir cero advertencias y pruebas verdes.
- [x] Desde el front ejecutar `npx tsc -b`, `npm run lint`, `npx vitest run src/features/usage src/features/artificial-intelligence/pages/AiSettingsPage.test.tsx` y `npx playwright test src/test/visual/usage.spec.ts`. Revisar capturas y diff. Separar commits de plan, servicio, consumidor y presentación.
- [x] Probar las tres identidades en Azure y comprobar 401 sin token.
- [ ] Verificar con una identidad ajena en Azure el 403 cubierto en el directorio por pruebas locales. Comparar mes UTC de cada origen contra el panel correspondiente. Con saldo aprobado hacer una sola prueba de texto en Dev. Registrar hora, modelo e incremento en Dev, y verificar que las otras dos empresas no reciban ese cargo.
- [ ] Publicar API y SPA en Dev mediante el circuito habitual una vez resuelto el corte de mensajería. Promover el mismo paquete por huella a una instalación por vez con revisión del titular. Comprobar salud, ingreso, WhatsApp, selector y Consumo. Sin cambios de proveedores en producción antes de validar capacidad y costo.
- [ ] Ante una discrepancia detener el cambio de proveedor, recuperar la conexión anterior desde su almacenamiento seguro, retirar el mapeo afectado o volver al digest anterior. Mantener claves anteriores durante la verificación y separar la baja posterior. No borrar espacios ni reasignar gasto histórico.

Fuentes de contrato consultadas el 16/12/2026. [Especificación de OpenRouter](https://openrouter.ai/openapi.json), [espacios](https://openrouter.ai/docs/guides/features/workspaces/overview), [costos de OpenAI](https://developers.openai.com/api/reference/resources/admin/subresources/organization/subresources/usage/methods/costs) y [operación del servicio](../deploy/costos.md).
