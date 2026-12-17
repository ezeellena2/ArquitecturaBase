# Publicar en Azure

Por dónde empezar para subir ArquitecturaBase a Azure, publicar una versión o cambiar algo de una instalación, y qué
quedó configurado en cada lugar. El detalle de cada pieza está en las guías enlazadas. Claude Code sigue este
procedimiento con el skill [`publicar-en-azure`](../../.claude/skills/publicar-en-azure/SKILL.md).

## Cómo está armado

- **Una instalación por grupo de recursos** (`rg-arquitecturabase-<instalación>`): la Api con el front adentro (Container
  App), Redis interno, PostgreSQL, Storage, sus anillos de claves, su identidad de GitHub, un presupuesto y una alerta de
  errores. `dev` es donde se prueba y se rompe; cada cliente tiene la suya hasta que esté el multitenant
  ([producción por cliente](produccion-por-cliente.md)).
- **Lo compartido:** el registry `acrarqbasedev689638` (en el grupo de dev; todas corren la misma imagen, fijada por su
  huella, y sólo dev la sube), la suscripción, el cliente OAuth de Google y la clave de Google Places. Meta, Jira y el
  correo van con credenciales propias de cada instalación: el script frena si una ya la tiene otra (AB-370).
- **Región:** Central US, la más barata con PostgreSQL B1ms disponible para la suscripción
  ([por qué](azure-dev.md#etapa-2-elegir-y-crear-los-recursos)).
- **Publicar:** un push a `main` del back o del front corre `deploy.yml`, que compila, prueba, arma el paquete (imagen y
  bundle de migraciones) y lo publica en dev. Un cliente recibe ese mismo paquete con **«Publicar un paquete probado»** y la
  aprobación del titular; nada se compila para producción ([despliegue](../guides/despliegue.md)). Cada revisión usa la
  imagen por su huella (`@sha256:`): la sube dev, y un cliente la lee sin poder escribir el registry.
- **La infraestructura** no la crea el pipeline: la crea [`provision-azure.sh`](provision-azure.sh), que se puede volver a
  correr sin regenerar contraseñas, certificados ni anillos.

Dev está en https://ca-arquitecturabase-dev.lemonmushroom-745a5099.centralus.azurecontainerapps.io; las instalaciones de los
clientes no se listan en el repo ([producción por cliente](produccion-por-cliente.md#las-instalaciones)).

## Qué se configura y dónde

| Lugar | Qué | Cómo se carga |
|---|---|---|
| Azure, Container App de cada instalación | Secretos generados (`db-connection`, `redis-connection`, `login-code-hash-key`, los tres PFX, `pfx-password`, anillos de IA y ARCA) y los del titular (SMTP, Google, Places, WhatsApp, el token de Soporte); las variables de entorno que los referencian; probes y tamaño | `provision-azure.sh`. Un cambio puntual, con `az containerapp secret set` y reinicio de la revisión |
| Azure, grupo de cada instalación | Presupuesto mensual (USD 70) y alerta de errores 5xx al correo del titular | `provision-azure.sh` con `ALERT_EMAIL` |
| Azure, registry compartido | La identidad de GitHub de dev sube imágenes (AcrPush); las de los clientes sólo leen (AcrPull y Reader); cada Api y cada Redis leen con su identidad (AcrPull). Redis va fijado por la huella que lleva el script | `provision-azure.sh` en cada instalación |
| GitHub, backend | Environment `dev` o `prod-<cliente>` (éste con el titular como revisor) con las variables `AZURE_*`; variable de repositorio `DEV_DEPLOY_ENABLED=true` | `provision-azure.sh` con `gh` autenticado; la variable de repositorio, una vez ([etapa 4](azure-dev.md#etapa-4-conectar-github-con-azure)) |
| GitHub, front | Secreto `BACKEND_WORKFLOW_TOKEN` (PAT fine-grained, vence el 2027-11-26) y `DEV_DEPLOY_ENABLED=true` | Una vez ([etapa 5](azure-dev.md#etapa-5-permitir-que-un-push-del-front-solicite-la-publicación)) |
| Google Cloud, proyecto `arquitecturabase-509114` | En el cliente OAuth, el redirect `https://<origen>/signin-google` de cada instalación. La clave «ArquitecturaBase Places Servidor», sólo para Places API (New) y sin restricción de IP | A mano en la consola, una vez por instalación ([Places](../guides/configurar-google-places.md#credencial)) |
| Meta, una app por instalación con WhatsApp | La de dev, con el número de prueba y su webhook hacia Azure dev (o un webhook propio del número hacia el túnel de la PC); la de cada cliente, con su número y un webhook propio hacia su instalación. Cada una con su App Secret, su palabra de verificación y el token de un System User empleado que sólo alcanza su cuenta | El titular crea la app y el System User ([credenciales propias](produccion-por-cliente.md#credenciales-propias-de-cada-instalación)); el webhook del número de un cliente lo pone la publicación ([WhatsApp en local](../guides/whatsapp-en-local.md#el-túnel-para-recibir-los-webhooks)) |
| Atlassian, Jira de Soporte | Una cuenta de servicio por instalación con Soporte, con los permisos de `SOP` de `PedidosDeSoporte` (la de dev) | El titular la crea y guarda su token ([credenciales propias](produccion-por-cliente.md#credenciales-propias-de-cada-instalación)) |
| DNS del dominio del cliente | `CNAME` del subdominio hacia la Container App y `TXT` `asuid.<subdominio>` | El titular, con lo que imprime el script ([dominio](produccion-por-cliente.md#3-el-dominio)) |
| La pantalla de cada instalación | Clave de OpenAI y modelo (`gpt-6.1-sol`) en Configuración › Inteligencia artificial, guardada cifrada en su base; información del negocio; usuarios | El administrador, después de publicar |

## De dónde salen los valores

Los del titular están en los user-secrets de la Api de su PC: se leen de ahí y se pasan al script como variables de
entorno, sin escribirlos en archivos del repositorio ni mostrarlos.

| Variable de `provision-azure.sh` | User-secret de la Api |
|---|---|
| `SMTP_USERNAME`, `SMTP_PASSWORD`, `SMTP_FROM_ADDRESS` | `Email:Smtp:UserName`, `Email:Smtp:Password`, `Email:Smtp:FromAddress` |
| `SEED_ADMIN_EMAIL` y `ALERT_EMAIL` | `Seed:AdminEmail` (el titular; un cliente puede tener otro administrador inicial) |
| `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET` | `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` |
| `GOOGLE_PLACES_API_KEY` | `ArtificialIntelligence:GooglePlaces:ApiKey` |
| `EXTRA_SETTINGS_FILE` | Cada `ArtificialIntelligence:Assistant:*`, con `__` en lugar de `:`, una por línea: sin esos perfiles el asistente no anda |
| `WHATSAPP_*` | `WhatsApp:PhoneNumberId`, `AccessToken`, `AppSecret`, `VerifyToken`, `WabaId`, `DisplayPhoneNumber`, `SendArgentineMobilesWithoutNine`, `MetaAppId`; los de la app de Meta de esa instalación |
| `HELPDESK_JIRA_ACCOUNT_EMAIL`, `HELPDESK_JIRA_API_TOKEN` | `Helpdesk:Jira:AccountEmail`, `Helpdesk:Jira:ApiToken`: la cuenta de servicio de Soporte de esa instalación. Solas no prenden Soporte en la PC, porque falta la dirección |

Las credenciales de Meta, Jira y correo son propias de cada instalación. Las de dev están en la raíz de los user-secrets,
las mismas que usa la PC; las de un cliente, bajo `Instalaciones:<instalación>:` con el mismo nombre (por ejemplo
`Instalaciones:<instalación>:Email:Smtp:Password`), junto con sus datos no secretos de Meta, Jira y correo.

No se copian `FileStorage:*` (la cuenta de Storage del desarrollo local), los `SecretProtection` de IA y ARCA (cada
instalación genera su anillo) ni los user-secrets del AppHost. Fijos: `AZURE_SUBSCRIPTION_ID=59608b9d-bdb8-466a-a5a3-149fe20a8e2b`,
`GITHUB_REPOSITORY=ezeellena2/ArquitecturaBase` y `LOCATION=centralus`; dev además lleva `PG=psql-arqbase-dev-cus-689638` y
`ACA_ENV=cae-arquitecturabase-dev-cus`. Soporte, en la instalación que lo tenga, suma la dirección del gateway de
Atlassian, `SOP` y los ids de sus dos tipos, que están en el [skill](../../.claude/skills/publicar-en-azure/SKILL.md).

## Procedimientos

### Instalación nueva

1. Juntar el nombre corto del cliente (2 a 12 minúsculas y dígitos), el subdominio si lo hay, el administrador inicial y
   el tope de correos. Confirmar el costo con el titular: unos USD 35 a 60 por mes por instalación.
2. Correr `provision-azure.sh` con los valores de arriba (tarda 15 a 20 minutos).
3. Agregar `https://<origen>/signin-google` al cliente OAuth de Google.
4. Con dominio: crear los dos registros DNS y volver a correr el script; el redirect de Google pasa al dominio.
5. **Actions › Publicar un paquete probado** con `prod-<cliente>` (o
   `gh workflow run deploy-production.yml -f environment=prod-<cliente>`) y aprobarlo en «Review deployments».
6. Comprobar (abajo), entrar con el administrador, cargar la clave de IA con «Probar conexión» y la información del negocio.
7. Anotar la instalación fuera del repo ([producción por cliente](produccion-por-cliente.md#las-instalaciones)).

### Publicar una versión

- **Dev:** un push a `main` publica solo. Se sigue en Actions › «Verificar y desplegar Azure dev» (20 a 30 minutos).
- **Un cliente:** «Publicar un paquete probado», que por defecto toma la última corrida de dev en verde. El paquete dura 30 días.

### Cambiar una configuración

- [SQL MCP Server y el túnel compartido](sql-mcp.md) explica cómo preparar un perfil de lectura, probar la plantilla y retirar el contenedor opcional.

- Un valor que pasa el script (SMTP, Google, Places, WhatsApp, perfiles de IA): volver a correrlo con el valor nuevo.
  Vuelve a cargar los secretos que recibe y crea una revisión con las variables; no regenera lo generado.
- Un secreto suelto: `az containerapp secret set` y después `az containerapp revision restart` de la revisión activa;
  sin el reinicio, la Api sigue con el valor anterior.
- El tamaño: `az containerapp update --cpu … --memory …` (dev y los clientes usan 0,5 vCPU y 1 GiB; con 0,5 GiB la Api queda en el techo de memoria, AB-336).

### Dar de baja

[Baja de un cliente](produccion-por-cliente.md#baja-de-un-cliente): respaldar, sacarle el webhook al número y borrar el
grupo, el environment y el redirect de Google.

## Comprobar

- `az containerapp revision list -g <grupo> -n <app>`: la revisión activa `Healthy` y `Running`.
- `az containerapp show -g <grupo> -n <app> --query "properties.template.containers[0].image"`: la Api y Redis van por
  `@sha256:`, nunca por etiqueta.
- `https://<origen>/health` responde `Healthy`.
- Entrar en el navegador con el administrador: la cuenta nace con el idioma del navegador y se cambia desde su menú.
- Logs de la Api: `az containerapp logs show -g <grupo> -n <app> --tail 100`.

## Trampas conocidas

- **Azure CLI 2.93:** `az postgres flexible-server db` usa `--name`, `firewall-rule` usa `--server-name` y `--name`,
  `--public-access None` deja el acceso público apagado, y `az containerapp create --yaml` falla con «System.Boolean» (el
  script usa `az rest`). Están resueltos en el script ([azure-setup](azure-setup.md)).
- **Git Bash:** sin `MSYS_NO_PATHCONV=1` convierte los IDs de recursos en rutas de Windows; la salida de `az` trae `\r`.
  Los `.sh` van con LF (`.gitattributes`).
- **Región:** que `list-skus` ofrezca B1ms no garantiza que se pueda crear; con `SkuNotAvailable`, `PG_LOCATION`. Un
  intento fallido deja el nombre del servidor ocupado un rato: `PG=` elige otro.
- **Un secreto mal guardado** (por ejemplo, la conexión de una base que no llegó a crearse) se borra antes de volver a
  correr el script: él sólo agrega los que faltan.
- **Una instalación con otros nombres:** dev lleva `PG` y `ACA_ENV` propios (arriba). Si la Container App usa otro
  entorno u otro servidor PostgreSQL que los de la corrida, el script frena antes de crear nada y dice con qué valores
  volver a correrlo. Sin esa guarda (AB-372), una corrida en dev sin ellos creó un entorno vacío al lado del real.
- **Google Places:** la clave del navegador (restringida por referencia) no sirve desde un servidor y la Api lo registra
  como `Ai.Places.ConfigurationInvalid`.
- **Asistente:** la clave de OpenAI no viaja con el script; sin los perfiles calificados tampoco anda aunque la clave esté.
- **WhatsApp:** mientras dev use el número de prueba, que apunta al túnel de la PC, Azure dev no recibe mensajes.
- **Soporte:** el token de la cuenta de servicio entra sólo por el gateway (`https://api.atlassian.com/ex/jira/<cloudId>`).
  Con la dirección del sitio, Jira responde 401 y los pedidos terminan en «No se pudo enviar». Cada token vence al año:
  renovarlo antes de su vencimiento ([skill](../../.claude/skills/publicar-en-azure/SKILL.md)).
- **Una credencial de otra instalación:** el script frena antes de cargarla y nombra la instalación que ya la tiene.
  Cada una lleva su app de Meta, su cuenta de Jira y su casilla de correo.
- **Probar un token de Jira de Soporte:** `GET …/rest/api/3/mypermissions?projectKey=SOP` con la cuenta y el token.
  `/myself` responde 401 aunque el token ande, porque no tiene `read:me`.
- **Una cuenta de servicio nueva no aparece al dar permisos:** el buscador del esquema de `SOP` puede tardar horas en
  mostrarla. Los cinco permisos se dan igual con `POST /rest/api/3/permissionscheme/<id>/permission` y
  `holder: {type: "user", parameter: "<accountId>"}` (con `value` responde «null is not a valid account ID»); el
  `accountId` está en la dirección de la cuenta en Administración de Atlassian.
- **Una app de Meta en modo desarrollo** no recibe los webhooks de los mensajes reales: la de cada instalación va
  publicada, como en [credenciales propias](produccion-por-cliente.md#credenciales-propias-de-cada-instalación).
