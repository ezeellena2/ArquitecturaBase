# Traspaso 20 · 01 · El despliegue en Azure

Desde el 26/11, ArquitecturaBase corre en Azure: **dev**, donde se prueba y se rompe, y **una instalación por cada empresa
cliente**, hasta que el multitenant esté listo y los clientes pasen a él. Es la primera vez que la plantilla corre fuera de
la PC: todo lo de este archivo está probado contra Azure, GitHub y Meta reales.

**Las fuentes**, que mandan sobre este resumen:
- [`docs/deploy/README.md`](../../deploy/README.md), por dónde empezar, con lo que se configura en cada lugar y las trampas;
- [`azure-dev.md`](../../deploy/azure-dev.md), la puesta en marcha de dev etapa por etapa;
- [`azure-setup.md`](../../deploy/azure-setup.md), la receta técnica de cada recurso;
- [`produccion-por-cliente.md`](../../deploy/produccion-por-cliente.md), el alta y la baja de un cliente;
- el script [`provision-azure.sh`](../../deploy/provision-azure.sh) y la guía [`despliegue.md`](../../guides/despliegue.md);
- el plan [producción por cliente](../2026-11-27-produccion-por-cliente.md), con las decisiones PR1 a PR16;
- el skill [`publicar-en-azure`](../../../.claude/skills/publicar-en-azure/SKILL.md), cómo lo hace Claude Code desde la PC
  del titular.

**Commits.** Backend `1272b709` a `e4b4b866` (del 26 al 27/11) y `6b7d58fb` (el consumo). Front `2bc8e09d` a `78cabb70`
(la pantalla Consumo).

## 1. Cómo quedó armado

**Una instalación es un grupo de recursos,** `rg-arquitecturabase-<instalación>`. Adentro tiene:

| Pieza | Qué es | Tamaño |
| --- | --- | --- |
| Container App de la Api | La Api con el front compilado adentro, un solo origen. HTTPS externo al puerto 8080, revisiones en modo Single, probes y 60 s para apagarse | Dev, 0,25 vCPU y 0,5 GiB (la Api arranca con unos 170 MB); los clientes, 0,5 vCPU y 1 GiB; una réplica (PR7) |
| Redis | Redis 8.6 en otra Container App del mismo entorno, con ingress TCP interno (sin puerto en Internet), contraseña, `noeviction` y sin persistencia. Es el mismo servidor que en local | 0,25 vCPU, 0,5 GiB y 256 MB |
| PostgreSQL | Flexible Server 18, B1ms, TLS y una regla para los servicios de Azure | 32 GB; respaldos de 7 días en dev y 14 en un cliente (PR8) |
| Storage | GPv2 con el contenedor privado `files-content`, sin claves compartidas, con borrado temporal, versiones y restauración. La Api entra con su identidad | — |
| Identidad de GitHub | Identidad administrada con una credencial federada (OIDC) del environment de esa instalación: publica sin contraseñas. Vive y se borra con el grupo, sin una App Registration | Contributor del grupo y AcrPush |
| Presupuesto y alerta | Presupuesto mensual del grupo (USD 70; avisa al 80 % del gasto real y al 100 % del pronosticado) y una alerta de errores 5xx al correo del titular. Avisan, no cortan el consumo | — |

- **Lo compartido** entre instalaciones: el registry (ACR Basic, en el grupo de dev: todas corren la misma imagen, PR2), la
  suscripción, la app de Meta, el cliente OAuth de Google, la clave de Google Places y la Gmail que manda los correos.
- **La región es Central US.** El titular eligió East US 2 por precio, pero para su suscripción no tiene PostgreSQL B1ms
  (`SkuNotAvailable`, aunque `list-skus` lo ofrece), y East US tiene restringida la creación de PostgreSQL. Central US tiene
  las mismas tarifas y unos 150 ms desde la Argentina. La Api y la base van en la misma región; el registry quedó en
  Brazil South, la región del grupo de dev.
- **El costo** es de unos USD 35 a 60 por mes por instalación, según la Api esté activa o en reposo, más los mensajes de
  WhatsApp que cobra Meta. El titular lo aprobó el 26/11. Hasta el 2026-12-17, PostgreSQL B1ms entra en los servicios
  gratuitos de la suscripción. La comparación de tarifas está en [`azure-dev-costos.md`](../../deploy/azure-dev-costos.md).
- **Dev corre con `ASPNETCORE_ENVIRONMENT=Production`**: certificados persistentes, sin migraciones al arrancar ni secretos
  locales. El nombre «dev» no convierte sus datos en datos de producción.

## 2. La infraestructura la crea un script, no la tubería

[`provision-azure.sh`](../../deploy/provision-azure.sh) crea una instalación entera: `INSTALLATION=dev`, o el nombre corto de
un cliente, de 2 a 12 minúsculas y dígitos. Corre en Cloud Shell o en Git Bash con `az login`, tarda de 15 a 20 minutos y
**se puede volver a correr**: no regenera nada de lo que ya existe.

- **Lo que genera dentro de Azure, sin mostrarlo:** las contraseñas de PostgreSQL y de Redis, la clave HMAC de los códigos,
  los tres PFX (firma y cifrado de OpenIddict, y Data Protection) con su contraseña, y los anillos de IA y de ARCA, cada uno
  con un `InstallationId` propio. Quedan como secretos de la Container App (`db-connection`, `redis-connection`,
  `login-code-hash-key`, `signing-pfx`, `encryption-pfx`, `dataprotection-pfx`, `pfx-password`, `ai-installation-id`,
  `ai-key-v1`, `arca-installation-id`, `arca-key-v1`, `smtp-password` y `google-client-secret`). Una segunda corrida sólo
  agrega los que faltan, porque regenerar un PFX o un anillo cerraría las sesiones y dejaría ilegible lo cifrado.
- **Lo que recibe del titular**, como variables de entorno del mismo proceso: el SMTP, el administrador inicial, Google,
  Places, los perfiles de IA (`EXTRA_SETTINGS_FILE`, una línea `Clave__Anidada=valor` por perfil: sin ellos el asistente no
  anda aunque haya clave), WhatsApp (sólo en la instalación dueña del número), `ALERT_EMAIL`, `CUSTOM_DOMAIN` y
  `EMAIL_DAILY_LIMIT`. Salen de los user-secrets de la Api de su PC. El skill los lee y los pasa sin escribirlos en el chat,
  en archivos ni en la salida.
- **El environment de GitHub:** crea `dev`, o `prod-<cliente>` con el titular como revisor obligatorio, los dos limitados a
  `main`, con las variables `AZURE_*`. GitHub no guarda ningún secreto: las migraciones leen la conexión del secreto
  `db-connection` de la Container App, la misma que usa la Api, con la identidad de OIDC, y la enmascaran.
- **Para un cliente, además:** AcrPull y Reader sobre el registry compartido para su identidad de GitHub (sólo dev sube
  imágenes), y AcrPull para su Api.
- **El dominio propio:** en la primera corrida el script no puede enlazarlo, así que imprime los dos registros que pide Azure
  (un `CNAME` hacia la Container App y un `TXT` `asuid.<subdominio>`). El titular los crea y vuelve a correrlo: enlaza el
  subdominio con un certificado administrado, gratis y renovado solo, y pasa el issuer y las URI del cliente `web` al
  dominio. Hasta entonces la instalación anda con el nombre que le da Azure.
- **Las trampas que ya resolvió:**
  - en Azure CLI 2.93, `az postgres flexible-server db` usa `--name`, `firewall-rule` usa `--server-name` y `--name`, y
    `--public-access None` deja apagado el acceso público;
  - `az containerapp create --yaml` falla con «System.Boolean», así que el script usa `az rest`;
  - Git Bash necesita `MSYS_NO_PATHCONV=1` (convierte los ID de recursos en rutas de Windows), la salida de `az` trae `\r`
    y los `.sh` van con LF;
  - con `SkuNotAvailable`, `PG_LOCATION` pone la base en otra región, y como un intento fallido deja el nombre del servidor
    ocupado un rato, `PG=` elige otro;
  - un secreto mal guardado (por ejemplo, la conexión a una base que no llegó a crearse) se borra a mano antes de volver a
    correr el script, porque el script sólo agrega los que faltan.

## 3. La tubería: de un push a dev

[`deploy.yml`](../../../.github/workflows/deploy.yml) («Verificar y desplegar Azure dev») corre con cada push a `main` del
backend. Un push a `main` del front también lo dispara: su `deploy-dev.yml` le pide la corrida con
`BACKEND_WORKFLOW_TOKEN`, un PAT fine-grained que sólo tiene Actions en escritura sobre el backend y vence el 2027-11-26.
Publicar exige la variable de repositorio `DEV_DEPLOY_ENABLED=true`, que está prendida en los dos repos desde el 26/11.

1. **Las pruebas van partidas y en paralelo** para entrar en el tope de cada trabajo; en total son unos 16 minutos:
   - Playwright en 4 partes sobre Windows, que es donde se tomaron las capturas de referencia, con un reintento por
     `net::ERR_NO_BUFFER_SPACE`, un corte de navegación que sólo pasa en ese runner;
   - Vitest en 6 partes;
   - .NET en 3 partes (la integración de WhatsApp, la de Formularios y el resto), con PostgreSQL y Redis de Testcontainers.
     El runner instala `tzdata-legacy`, porque la imagen `aspnet:10.0` trae los nombres viejos de zona
     (`America/Buenos_Aires`) y el Ubuntu del runner no, y Chromium para el robot de ARCA.
2. **El paquete** (`build`):
   - exige que las 10 partes del front hayan probado el mismo commit que empaqueta;
   - corre el lint y compila React, y copia todo `dist/` a `wwwroot`;
   - arma la imagen con `dotnet publish /t:PublishContainer` en un archivo, sin Dockerfile ni Azure;
   - compara por SHA-256 cada archivo del front publicado;
   - genera el bundle EF con conexiones de mentira y un `manifest.json` con los dos commits;
   - lo guarda como `azure-dev-package` por 30 días (PR5), para poder promoverlo después.
3. **La publicación** es [`publish-azure.yml`](../../../.github/workflows/publish-azure.yml), un workflow reutilizable que
   comparten dev y los clientes. En orden:
   1. omite el paquete si `main` ya lo superó;
   2. valida la configuración sin mostrar valores y entra a Azure por OIDC;
   3. corta si la Container App no tiene sus probes (Startup y Liveness en `/alive`, Readiness en `/health`);
   4. sube la imagen (sólo dev), la fija por su huella (`@sha256:`) y abre un acceso temporal del runner a PostgreSQL;
   5. aplica las migraciones y cierra el acceso, también si algo falló;
   6. **recién entonces** crea la revisión nueva y espera que esa revisión quede sana;
   7. prueba desde Internet `/health`, `/`, `/silent-renew.html` y el discovery de OpenIddict.

   Hay una sola publicación a la vez por environment, y GitHub conserva sólo la última pendiente.
4. **Migración antes de la revisión.** Entre el bundle y la revisión nueva, la imagen vieja corre un rato contra el esquema
   nuevo. Por eso una migración primero agrega, y lo viejo se borra en un despliegue posterior. Pasa ahora con la columna
   `EmailLogoUrl` ([03](03-apariencia-y-marca.md)).
5. **Lo que pasó la primera vez** (26/11, corrida 45922520503): OIDC, probes, imagen, migraciones, revisión y comprobación,
   todo en verde. Las fallas que aparecieron sólo en el runner, y no en la PC, ya están arregladas:
   - el corte de navegación de Windows, con el reintento;
   - un `requestAnimationFrame` que en una máquina más rápida le ganaba la carrera a un test;
   - las zonas horarias viejas, con `tzdata-legacy`;
   - una parte de Vitest que se pasó de tiempo y anduvo al repetirla.

## 4. Producción por cliente (PR1 a PR11)

El titular ya tiene clientes y el multitenant no está listo: el 27/11 decidió que cada empresa que contrata tenga su
instalación aislada en Azure, igual a la de dev. Cuando el multitenant esté listo, los clientes pasan a él con un plan
aparte.

| # | Decisión | Por qué |
| --- | --- | --- |
| PR1 | Un grupo por empresa con su entorno, su Api, su Redis, su PostgreSQL y su Storage. No comparten base, caché, archivos ni claves | Aislamiento completo, y el costo y la baja quedan por cliente |
| PR2 | Un solo registry para todos | Es la misma imagen |
| PR3 | Un cliente recibe **la imagen y el bundle que ya pasaron por dev**, sin volver a compilar | Lo que se publica es exactamente lo que se probó |
| PR4 | La promoción es manual: «Publicar en un cliente» (`deploy-production.yml`) se corre a mano y espera la aprobación del titular en `prod-<cliente>` | Un push publica sólo en dev; un cliente cambia cuando el titular decide |
| PR5 | El paquete de dev se guarda 30 días | Para promover una versión probada unos días antes |
| PR6 | Un subdominio por cliente con certificado administrado; hasta tenerlo, el nombre de Azure | Una sola compra de dominio |
| PR7 | Una réplica por instalación | La limpieza de archivos todavía no tiene lease para varias réplicas |
| PR8 | Respaldos de 14 días en producción y 7 en dev | Más margen para restaurar un error de un cliente |
| PR9 | Una alerta de presupuesto y una de 5xx por grupo | Cada cliente se ve por separado |
| PR10 | El número de WhatsApp de cada cliente queda en el portfolio de Meta del titular: la misma app y un webhook propio por número hacia su instalación. Con más clientes, registrarse como proveedor de tecnología (Embedded Signup) | Arranca sin que cada empresa tenga su cuenta de Meta |
| PR11 | Los correos salen de la Gmail del titular (unos 500 por día), repartida con `EMAIL_DAILY_LIMIT` entre las instalaciones | Una cuenta por cliente o un proveedor transaccional cuando no alcance |

- **El alta**, en siete pasos ([procedimiento](../../deploy/README.md#instalación-nueva)):
  1. juntar el nombre corto, el subdominio, el administrador inicial y el tope de correos, y confirmar el costo;
  2. correr el script;
  3. agregar `https://<origen>/signin-google` al cliente OAuth;
  4. con dominio propio, crear los dos registros DNS y volver a correr el script;
  5. correr «Publicar en un cliente» y aprobarlo;
  6. comprobar, entrar con el administrador y cargar la clave de IA y la información del negocio;
  7. anotar la instalación en la tabla de clientes.
- **«Publicar en un cliente».** Sin una corrida elegida, toma la última de `deploy.yml` en `main` terminada en verde.
  Comprueba que sea de ese workflow, de `main`, en verde, y que su paquete no haya vencido, y valida que el environment se
  llame `prod-<cliente>`. Después publica con el mismo `publish-azure.yml` y le pone al número del cliente un webhook
  propio hacia su instalación (`override_callback_uri`). El webhook de la app de Meta sigue en dev, y cada número entrega
  sólo en su instalación.
- **Cambiar algo:**
  - un valor que pasa el script, volviéndolo a correr;
  - un secreto suelto, con `az containerapp secret set` y un reinicio de la revisión activa, porque sin el reinicio la Api
    sigue con el valor anterior;
  - el tamaño, con `az containerapp update`.
- **La baja:**
  1. respaldar la base y los archivos;
  2. sacarle el webhook al número y darlo de baja en Meta;
  3. `az group delete`, que borra la instalación entera, con su identidad de GitHub;
  4. borrar el environment y el redirect de Google.
- **El primer cliente** se publicó el 27/11, sin dominio propio ni número de WhatsApp todavía; sus datos quedan fuera
  del repo ([producción por cliente](../../deploy/produccion-por-cliente.md#las-instalaciones)). El administrador inicial de cada instalación es el
  titular, que después invita a la gente del cliente. Su cuenta nace con el idioma del navegador y se cambia desde su menú.

## 5. Lo que se configura fuera del script

| Dónde | Qué |
| --- | --- |
| Google Cloud | En el cliente OAuth, el redirect `https://<origen>/signin-google` de cada instalación. Para Places, una clave de **servidor**, sólo para Places API (New) y sin restricción de IP: la del navegador, restringida por referencia, Google la rechaza desde un servidor (`Ai.Places.ConfigurationInvalid`) |
| Meta | **Una sola app.** Su webhook apunta a Azure dev. El número de prueba tiene un webhook propio hacia el túnel de la PC, cargado por Graph API, para depurar en local; cada número de un cliente tiene el suyo hacia su instalación, que pone la publicación. No hay una segunda app de Meta |
| DNS del cliente | El `CNAME` y el `TXT` que imprime el script |
| La pantalla de cada instalación | La clave de OpenAI y el modelo (`gpt-6.1-sol`) en Configuración › Inteligencia artificial, con «Probar conexión»: la clave se guarda cifrada en la base de cada instalación y no viaja con el script. También la información del negocio y los usuarios |

- **Un número para cada lado.** Mientras Azure dev use el mismo número de prueba que la PC, Azure dev no recibe mensajes:
  el webhook propio del número gana sobre el de la app. Dev pasa a un número propio (un chip que va a comprar el titular)
  cambiando tres variables del script.
- **Las plantillas y el pago.** En la cuenta de WhatsApp de cada número tienen que estar aprobadas `codigo_ingreso` e
  `invitacion_acceso`, y cargado un medio de pago.

## 6. El consumo de cada instalación (CO1-B, PR12 a PR16)

Para calcular cuánto le cuesta cada cliente, el titular pidió ver en cada instalación el consumo de la IA y de WhatsApp de
cada mes. Eligió el tablero CO1-B el 27/11 ([diseño](../../../../ArquitecturaBaseFront/docs/design/consumo.md)).

- **La pantalla.** Está en Configuración › Consumo, con el mes en la dirección (`?mes=2026-11`; el actual no va). Tiene un
  resumen arriba («Inteligencia artificial», «WhatsApp» y «Total del mes», que aparece sólo si las dos zonas van en
  dólares) y una zona por módulo:
  - la IA, con una fila por modelo: pedidos, tokens de entrada y de salida, minutos de audio, costo estimado y el lápiz de
    sus precios;
  - WhatsApp, con el número y una fila por tipo de mensaje: entregados y costo.
- **La IA (PR12 y PR13).** Se suman por mes y por modelo los turnos que llegaron al proveedor. Antes de que la retención
  borre una conversación (a los 30 días como mucho), sus turnos se suman a `AiUsageMonths`. El costo es una estimación con
  los precios por modelo que carga el administrador (USD por millón de tokens de entrada y de salida, y por minuto de audio),
  con revisión y 409. Sin precio, el modelo no suma y la pantalla lo dice: no hay precios en el código.
- **WhatsApp (PR14).** Muestra lo que informa Meta (`pricing_analytics` de la cuenta, filtrado por el número de la
  instalación), en la moneda de la cuenta. Se lee al abrir la pantalla, sin caché. Si Meta no responde, el 500 trae
  `WhatsApp.Usage.Unavailable` y la zona ofrece «Reintentar»; la zona de la IA sigue andando.
- **Las rutas:**
  - `GET api/ai/usage?month=`;
  - `PUT api/ai/usage/prices`;
  - `GET api/whatsapp/usage?month=`.
- **Los permisos (PR15).** No hay permisos nuevos: la zona de la IA pide `ai.read` y sus precios `ai.manage`; la de
  WhatsApp, `settings.manage`.
- **El mes (PR16).** Es el del negocio, en la zona horaria de la Configuración general (`BusinessMonth`), como los cupos
  diarios.
- **En dev** Meta respondió de verdad. La cuenta va en pesos, así que «Total del mes» no aparece (la IA va en dólares).
  El primer cliente la tiene desde su publicación del 28/11.
- **Falta:**
  - que el titular cargue los precios de `gpt-6.1-sol`;
  - mirar los días del borde del mes.

## 7. Lo que falta del despliegue

- **Contra Azure:**
  - probar el código por correo, la renovación de la sesión y un reinicio;
  - recibir un mensaje de WhatsApp en dev, que necesita su número propio.
- **De la lista del primer despliegue** ([despliegue](../../guides/despliegue.md#lista-antes-del-primer-despliegue)):
  - respaldar los PFX aparte de PostgreSQL;
  - darle un destino a OpenTelemetry;
  - anotar el cupo de la Gmail.
- **Lo que quedó para después:**
  - la red privada para la base y Key Vault ([verificación y producción](../verificacion-y-produccion.md#despliegue-y-operación));
  - compartir un servidor de PostgreSQL entre clientes si el costo lo pide;
  - pasar los clientes al multitenant (plan aparte).
- **El vencimiento del PAT del front:** renovarlo antes del 2027-11-26.

## Para el multitenant

Tu E10 ([plan](../../../../ArquitecturaBaseMutitenant/docs/plans/2026-10-16-etapa-10-despliegue.md)) ya pide casi todo lo
de acá:

- Container Apps con una réplica siempre activa (P1);
- PostgreSQL Flexible 18 en B1ms con 32 GB (P2);
- Blob privado (P4);
- la Gmail por SMTP (P6);
- una imagen con la Api y el SPA;
- los tres probes;
- OIDC sin claves permanentes;
- el bundle antes del tráfico;
- la promoción manual del artefacto verificado, sin recompilarlo.

Lo nuevo es que acá ya está probado contra Azure real. Tomalo como receta, no como código (tu decisión 18).

**Lo que sirve tal cual,** como receta:
- el script idempotente que genera los secretos dentro de Azure y nunca los regenera;
- las pruebas partidas, con las tres fallas que sólo aparecen en el runner;
- el paquete de 30 días;
- esperar la revisión concreta antes de probarla desde Internet;
- apuntar el webhook de un número con `override_callback_uri`;
- las trampas de la CLI y de la región: si usás la misma suscripción, East US 2 no tiene B1ms y East US no deja crear
  PostgreSQL, y Central US anduvo.

**Lo que cambia en tu modelo:**

- **Una sola instalación de la plataforma**, no una por empresa. El aislamiento lo dan RLS y la Api, así que los
  environments son por ambiente (desarrollo y producción) y no por cliente. «Publicar en un cliente» pasa a ser «promover
  a producción». El presupuesto y la alerta van por ambiente.
- **Tus dos roles de base:** acá el bundle usa la misma conexión que la Api (el secreto `db-connection`). Tu runbook lo
  corre como `mt_owner` en un trabajo previo, con `Migrations__ConnectionString`, y la Api sólo como `mt_app`, con la base
  creada con ICU `es-AR`. El paso de las migraciones de `publish-azure.yml` no te sirve tal cual: necesita la otra conexión.
- **Los encabezados reenviados:** acá Container Apps usa `ForwardedHeaders:TrustAll=true`, porque las IP internas del
  ingress cambian y Kestrel no se alcanza por fuera de él. Tu runbook prohíbe `TrustAll` y pide `KnownProxies` o
  `KnownNetworks`. Para declarar una red hace falta conocer la del entorno: es la pregunta 91 ([06](06-preguntas.md)).
- **Redis:** acá es una Container App interna, sin TLS dentro del entorno. Tu P3 es Redis Cloud pago con TLS, y tu runbook
  exige TLS con validación de certificado. Es la pregunta 92.
- **El dominio:** acá cada cliente tiene su subdominio con un certificado administrado por nombre. Tu P5 pide el comodín de
  Let's Encrypt por DNS-01 para los subdominios de las organizaciones (tu ADR 0031). Verificá si Container Apps lo emite;
  si no, hay que subirlo al entorno y renovarlo.
- **Tus repos son privados (P7).** El environment `prod-<cliente>` con un revisor obligatorio no te sirve, como ya dice tu
  E10 de los ambientes protegidos de GitHub Free. Tampoco son gratis los minutos: la suite de acá corre 13 trabajos en
  paralelo (4 en Windows, que se cobran más caros) en unos 13 minutos por push. Medilo antes de copiar el reparto.
- **WhatsApp:** acá hay una sola app de Meta, con un webhook propio por número. Tu P8 pide dos apps, una de desarrollo y
  otra de producción, y tu E11 el alta embebida para que cada organización conecte su número. Es la pregunta 93.
- **El consumo** va por organización, para su administrador, y la plataforma necesita además una vista de todas. Con el alta
  embebida, WhatsApp lo paga cada organización en su cuenta, y la IA depende de si usa la clave de la plataforma o una
  propia (la pregunta 80 del 18). Es la pregunta 94.
- **El pase de los clientes:** cuando el multitenant esté listo, cada instalación de acá pasa a ser una organización tuya,
  con sus datos, su número y su marca. Es la pregunta 90.
