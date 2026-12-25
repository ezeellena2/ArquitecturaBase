# Producción por cliente

Cómo dar de alta, actualizar y dar de baja la instalación de una empresa cliente. Hasta que el multitenant esté listo,
cada cliente tiene su instalación aislada en Azure ([plan y decisiones](../plans/2026-11-27-produccion-por-cliente.md)):
su grupo de recursos, su entorno con la Api y Redis, su PostgreSQL, su Storage, sus anillos de claves, su origen público
y su número de WhatsApp. Puede consultar el [servicio de costos compartido](costos.md) con su identidad propia.
Las instalaciones comparten el registry porque todas corren la misma imagen. La sube dev y cada
cliente la lee y la corre fijada por su huella (`@sha256:`), sin poder escribir el registry. [Azure dev](azure-dev.md)
sigue siendo donde se prueba y se rompe.

Un push a `main` publica sólo en dev. Un cliente cambia cuando el titular corre **«Publicar un paquete probado»**
(`deploy-production.yml`) y lo aprueba: recibe la imagen y el bundle de una corrida de dev que terminó en verde, sin volver a
compilar.

**Costo:** unos USD 35 a 60 por mes por cliente (PostgreSQL B1ms, la Api y Redis siempre prendidos, Storage y logs), más
los mensajes de WhatsApp que cobre Meta. El script deja un presupuesto mensual del grupo que avisa al titular.

## Las instalaciones

El repo es público, así que no lista las instalaciones ni sus datos. Cada una está en Azure, en su grupo
`rg-arquitecturabase-<cliente>`, y en GitHub, en su environment `prod-<cliente>`, que se ve con sus despliegues en la
página del repo. `<cliente>` es el nombre corto del cliente, en minúsculas (por ejemplo `acme`), para reconocer cada
instalación en Azure. Su número de WhatsApp y sus identificadores de Meta los guarda el titular fuera del repo.

El administrador inicial de cada instalación es el titular, que después invita a la gente del cliente. Su cuenta nace con el
idioma del navegador (`Accept-Language`); se cambia desde su menú.

## Alta de un cliente

### 1. Lo que junta el titular

| Dato | Para qué |
|---|---|
| Nombre corto del cliente, de 2 a 12 minúsculas y dígitos (por ejemplo `acme`) | Los nombres de los recursos y el environment `prod-<cliente>`; el nombre que ve la gente va en Apariencia |
| Subdominio (por ejemplo `acme.midominio.com`) | El origen público; opcional al principio |
| Correo del administrador del cliente | `SEED_ADMIN_EMAIL`: la única cuenta que se puede crear al empezar (InviteOnly); desde ahí invita al resto |
| Cuenta SMTP propia de la instalación | Una casilla del cliente (su dominio, con el servidor de su hosting) o una Gmail aparte, con su contraseña: nunca la de otra instalación. `EMAIL_DAILY_LIMIT` va por debajo del cupo de esa casilla (más de 50, por la reserva de invitaciones) |
| Módulos instalados | Indicá las banderas que cambian del valor por defecto, por ejemplo `MODULES_WHATSAPP_ENABLED=false`. Conservá esos valores al volver a correr el script. [Módulos por instalación](../guides/modulos-por-instalacion.md) |
| Número de WhatsApp del cliente, en su propia app de Meta | `WHATSAPP_PHONE_NUMBER_ID`, `WHATSAPP_WABA_ID`, `WHATSAPP_DISPLAY_PHONE_NUMBER` y `WHATSAPP_META_APP_ID`; el token, el App Secret y la palabra de verificación son los de esa app ([credenciales propias](#credenciales-propias-de-cada-instalación)) |
| Soporte en el Jira del titular, si el cliente lo tiene | `HELPDESK_JIRA_BASE_URL`, `HELPDESK_JIRA_PROJECT_KEY`, `HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID`, `HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID`, `HELPDESK_JIRA_ACCOUNT_EMAIL` y `HELPDESK_JIRA_API_TOKEN`: el proyecto de soporte es el mismo, y la cuenta de servicio y su token son de la instalación. La etiqueta de cada uno, `cliente-<nombre corto>`, la pone el script |

El número se registra en la app de Meta del cliente («Paso 2. Configuración de producción» › agregar número): el código
que llega por SMS o llamada lo pone el titular. En esa cuenta de WhatsApp tienen que estar aprobadas las plantillas
(`codigo_ingreso` e `invitacion_acceso`) y cargado un medio de pago para los mensajes que inicia la empresa.

### Credenciales propias de cada instalación

Ninguna instalación comparte credenciales de Meta, Jira o correo con otra (AB-370): quien obtuviera los secretos de una no
alcanza el número, los webhooks ni la casilla de otra. El script frena antes de cargar una credencial que ya tiene otra
instalación. Las crea el titular en cada consola; Claude las deja armadas hasta el botón y él las guarda en sus
user-secrets con un bloque `Read-Host`, bajo `Instalaciones:<nombre corto>:` (las de dev van en la raíz).

- **Meta:** una app por instalación con WhatsApp, en el portfolio del titular, con el caso de uso de WhatsApp y
  **publicada** (Publicar › Publicar, después de cargar en Información básica la política de privacidad, la URL de
  borrado de datos y la categoría): en modo desarrollo Meta no manda los webhooks de los mensajes reales. Su token es
  el de un System User **empleado** que sólo tiene asignadas esa app y la cuenta de WhatsApp y la de mensajes del
  cliente (uno administrador ve todas las del portfolio); se genera para esa app, sin vencimiento, con
  `whatsapp_business_messaging` y `whatsapp_business_management`. Van además su App Secret y una palabra de verificación
  al azar. Las plantillas, el nombre visible y el medio de pago son de la cuenta de WhatsApp, no de la app.
- **Jira:** una cuenta de servicio por instalación con Soporte, con el rol «Usuario» de Jira y los cinco permisos del
  esquema de `SOP` (navegar, crear, desplazar, comentar y adjuntar), y un token de un año con `read:jira-work` y
  `write:jira-work`. Todos los clientes usan el mismo proyecto y la etiqueta los distingue, así que cada token lee los
  pedidos de todos: es una decisión del titular del 2026-12-14, y un proyecto por cliente lo cerraría.
- **Correo:** una casilla por instalación. Si no es una Gmail, el servidor y el puerto van en `EXTRA_SETTINGS_FILE`
  (`Email__Smtp__Host=…` y `Email__Smtp__Port=587`); el dominio del remitente tiene que autorizar ese servidor en su SPF.

### Pasar un número a la app de su instalación

Para llevar un número que ya funciona a una app nueva sin perder mensajes. La Api responde 401 a una firma que no es la
suya (Meta reintenta hasta 7 días) y descarta un mensaje repetido por su id, así que durante el cambio las dos apps
pueden recibir lo mismo. Eso vale si el número no tiene ruteo de conversaciones: `GET /<PHONE_NUMBER_ID>/routing_roles`
responde «Conversation routing is not enabled» y cada app suscripta recibe todo. Si lo tiene, la app nueva no recibe
nada mientras la vieja sea la principal: en ese caso el paso 5 va antes del 4 (con una sola app, Meta borra el ruteo) y lo
que se rechace en el medio llega con los reintentos.

1. Con la app nueva publicada y su System User creados, cargar en la instalación la palabra de verificación nueva
   (`az containerapp secret set` de `whatsapp-verify-token`); la toma la revisión siguiente, la de una corrida del script
   sin WhatsApp o un reinicio. La app vieja sigue entregando.
2. En la app nueva: el webhook (`https://<origen>/webhooks/whatsapp`, con esa palabra) y los mismos campos que la vieja.
3. Suscribir la app nueva a la cuenta de mensajes (`POST /<WABA_ID>/subscribed_apps` con su token). Desde ahí llega todo
   por las dos apps; lo de la nueva se rechaza y Meta lo reintenta.
4. Correr el script con el token, el App Secret, la palabra de verificación y `WHATSAPP_META_APP_ID` de la app nueva. Desde
   la revisión nueva se acepta lo de la app nueva, también lo que Meta reintenta.
5. Sacar la app vieja, en este orden y con su token: primero su webhook propio del número (`override_callback_uri` vacío)
   y después su suscripción (`DELETE /<WABA_ID>/subscribed_apps`). Comprobar con `GET /<WABA_ID>/subscribed_apps` que ya no
   figure: el 14/12, vaciar el webhook propio después del `DELETE` la volvió a dejar suscripta y hubo que repetirlo.
   Después, quitarle la cuenta al System User viejo y renovar el App Secret de la app vieja si la sigue usando otra
   instalación.
6. Comprobar con un mensaje real: llega a la bandeja, la instalación contesta y la zona «Conexión» muestra la app nueva.

### 2. Crear la instalación

```bash
INSTALLATION=acme CUSTOM_DOMAIN=acme.midominio.com ALERT_EMAIL=<correo del titular> \
AZURE_SUBSCRIPTION_ID=<id> GITHUB_REPOSITORY=ezeellena2/ArquitecturaBase \
SEED_ADMIN_EMAIL=admin@cliente.com SMTP_USERNAME=... SMTP_PASSWORD=... SMTP_FROM_ADDRESS=... EMAIL_DAILY_LIMIT=150 \
WHATSAPP_PHONE_NUMBER_ID=... WHATSAPP_ACCESS_TOKEN=... WHATSAPP_APP_SECRET=... WHATSAPP_VERIFY_TOKEN=... \
WHATSAPP_WABA_ID=... WHATSAPP_DISPLAY_PHONE_NUMBER=... WHATSAPP_SEND_ARGENTINE_MOBILES_WITHOUT_NINE=true \
GOOGLE_CLIENT_ID=... GOOGLE_CLIENT_SECRET=... GOOGLE_PLACES_API_KEY=... EXTRA_SETTINGS_FILE=ia-perfiles.txt \
HELPDESK_JIRA_BASE_URL=https://api.atlassian.com/ex/jira/<cloudId> HELPDESK_JIRA_PROJECT_KEY=SOP \
HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID=10016 HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID=10014 \
HELPDESK_JIRA_ACCOUNT_EMAIL=... HELPDESK_JIRA_API_TOKEN=... \
LOCATION=centralus bash docs/deploy/provision-azure.sh
```

`EXTRA_SETTINGS_FILE` lleva una configuración no secreta por línea (`Clave__Anidada=valor`). Sirve para los perfiles
calificados del asistente (`ArtificialIntelligence__Assistant__…`): sin ellos el asistente no anda aunque se cargue la
clave del proveedor. Esa clave se carga después en Configuración › Inteligencia artificial de la instalación, porque se
guarda cifrada en su base.

Sin `HELPDESK_JIRA_BASE_URL` Soporte queda apagado y no se carga nada. Con ella hacen falta las demás: si falta alguna,
el script frena antes de tocar Azure, porque la Api no arrancaría. El token queda como secreto de la Container App
(`helpdesk-jira-token`) y la etiqueta, `cliente-<nombre corto>`, distingue en Jira los pedidos de cada cliente
([Soporte](../features/soporte.md#la-conexión-por-despliegue)). Qué buscar en Jira para cada variable está en
[despliegue](../guides/despliegue.md#soporte-las-variables-de-jira).

Lo mismo que en dev ([etapa 2](azure-dev.md#etapa-2-elegir-y-crear-los-recursos)): se corre en Cloud Shell o en Git Bash
con `az login`, genera dentro de Azure las contraseñas, los PFX y los anillos con un `InstallationId` propio, y se puede
volver a correr sin regenerar nada. Para un cliente además:
- crea el environment `prod-<cliente>`, limitado a `main` y con el titular como revisor obligatorio, con sus variables;
- le da a la identidad de GitHub de la instalación AcrPull y Reader sobre el registry compartido (sólo dev sube imágenes;
  si tenía AcrPush, se lo saca), y a la Api y a Redis, AcrPull;
- deja los respaldos de PostgreSQL en 14 días.

Si la región no tiene B1ms para la suscripción, `PG_LOCATION` lo pone en otra cercana; un intento fallido deja el nombre
ocupado un rato, y `PG=` elige otro ([azure-setup.md](azure-setup.md#4-postgresql-flexible-server)).

### 3. El dominio

En la primera corrida el script no puede enlazar el dominio: al terminar imprime los dos registros que pide Azure, un
`CNAME` del subdominio hacia el FQDN de la Container App y un `TXT` `asuid.<subdominio>` con su ID de verificación. El
titular los crea en el proveedor del dominio y vuelve a correr el script: enlaza el subdominio con un certificado
administrado (gratis, se renueva solo) y pasa el issuer y las URI del cliente `web` al dominio. Hasta entonces la
instalación anda con el FQDN de Azure.

Para el ingreso con Google, `https://<subdominio>/signin-google` va a los redirect URIs del cliente OAuth. Sin
`GOOGLE_CLIENT_ID`, Google queda apagado y se entra con el código por correo.

### 4. Primera publicación

En GitHub: **Actions › Publicar un paquete probado › Run workflow** desde `main`, con el environment `prod-<cliente>`. Sin corrida elegida,
toma la última de dev en verde (su paquete se guarda 30 días). El job espera la aprobación del titular («Review
deployments»), y después:
1. comprueba los probes, fija la imagen por su huella (la que subió dev, y sólo si su configuración es la del paquete) y
   aplica las migraciones con el acceso temporal del runner;
2. crea la revisión, espera que quede sana y prueba `/health`, la web y el discovery desde Internet, en el origen público;
3. le pone al número de WhatsApp del cliente un webhook propio hacia `https://<origen>/webhooks/whatsapp`
   ([webhook overrides](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/override)).
   Cada número entrega sólo en su instalación, y lo pone el token de la app de esa instalación.

Después, el administrador del cliente entra con su correo y queda como Admin. Desde la pantalla:
- **Configuración › Inteligencia artificial:** la clave del proveedor (OpenAI), el modelo con perfil calificado
  (`gpt-6.1-sol`), «Disponible», «Probar conexión» y «Guardar». La clave puede ser la misma de dev o una aparte para
  ver el consumo del cliente.
- **Configuración › Información del negocio:** los datos reales del cliente (qué hace, horario, ubicación, servicios y
  políticas), con los que el asistente contesta por WhatsApp.
- **WhatsApp › Asistente:** el perfil del agente principal (sin él no contesta) y sus casos: uno propio para las consultas
  sobre la empresa con «Responder con la información del negocio». Lo que no entra en ningún caso también se contesta: los
  datos, con la consulta habilitada; lo del negocio, con esa información; y si no, el asistente dice que no sabe y en qué
  puede ayudar. Pasa a una persona si se la piden o por un tema bloqueado, con «Derivar a una persona» permitido en Límites;
  para derivar algo más, un caso propio con esa acción, y para no contestar algo, uno con «No responder». El asistente atiende sólo a quien tiene cuenta y el número vinculado; los demás
  le llegan a una persona en el chat.

## Actualizar un cliente

El mismo workflow, con la corrida de dev que se quiere llevar. Su imagen tiene que estar en el registry, y la sube sólo
la publicación en dev: un paquete que dev omitió por superado se publica antes en dev (`deploy-production.yml` con
`environment=dev` y la corrida). Una publicación por instalación a la vez: si hay otra en curso, espera. Las migraciones
van antes de la revisión nueva, igual que en dev ([despliegue](../guides/despliegue.md#el-orden-bundle-después-imagen)).

## Baja de un cliente

1. Respaldar lo que el cliente se lleve: la base (`pg_dump` o una restauración a un momento dado) y el contenedor de archivos.
2. Sacarle al número su webhook propio (`override_callback_uri` vacío, [en local](../guides/whatsapp-en-local.md#el-túnel-para-recibir-los-webhooks)) y darlo de baja en la app de Meta.
3. `az group delete --name rg-arquitecturabase-<cliente>`: borra la instalación entera, con su identidad de GitHub.
4. Borrar el environment `prod-<cliente>` en GitHub y su redirect en la consola de Google, si tenía.
5. Dar de baja sus credenciales: su app de Meta y su System User, su cuenta de servicio de Jira (y sus permisos en `SOP`)
   y la contraseña de su casilla de correo.

## Restaurar

Igual que en dev ([azure-setup.md](azure-setup.md#restaurar-a-un-momento-dado)): la base y el contenedor de archivos a la
misma hora, con los workers de WhatsApp, formularios y ARCA apagados la primera vez.
