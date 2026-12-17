#!/usr/bin/env bash
# Crea o completa una instalación de ArquitecturaBase en Azure: dev, o la de un cliente (una por empresa), y la deja
# lista para que GitHub publique en ella.
#
# Se puede volver a correr: conserva los recursos y los secretos generados (regenerar un PFX o un anillo de claves
# cerraría las sesiones y dejaría ilegible lo cifrado). Corre en Azure Cloud Shell (Bash) o en
# Git Bash con Azure CLI y `az login` hecho. Dev: docs/deploy/azure-dev.md. Clientes: docs/deploy/produccion-por-cliente.md.
#
# Datos de entrada, como variables de entorno:
#   AZURE_SUBSCRIPTION_ID    obligatoria.
#   INSTALLATION             «dev» (por defecto) o el nombre corto del cliente: de 2 a 12 minúsculas y dígitos, empezando
#                            con una letra. De él salen los nombres de los recursos y el environment de GitHub
#                            («dev» o «prod-<cliente>», que pide la aprobación del titular).
#   GITHUB_REPOSITORY        owner/repo del backend. Con `gh` autenticado crea el environment y sus variables, y deduce
#                            el subject de OIDC.
#   GITHUB_OIDC_SUBJECT      opcional: el subject que GitHub emite para el environment; sin él se arma con el prefijo
#                            que devuelve la API de GitHub (azure-dev.md, etapa 4).
#   CUSTOM_DOMAIN            opcional: el origen público propio (por ejemplo cliente.midominio.com), con certificado
#                            administrado de Container Apps. Hasta que estén sus registros DNS se usa el FQDN de Azure.
#   ALERT_EMAIL, BUDGET_USD  opcionales: el correo de las alertas de errores 5xx y de presupuesto, y el presupuesto
#                            mensual del grupo en dólares (70 por defecto).
#   EMAIL_DAILY_LIMIT        opcional: el tope diario de correos de la instalación, por debajo del cupo de su casilla.
#   GOOGLE_PLACES_API_KEY    opcional: la clave de Google Places de la pregunta de ubicación (configurar-google-places.md).
#   EXTRA_SETTINGS_FILE      opcional: un archivo con una configuración no secreta por línea, `Clave__Anidada=valor`;
#                            por ejemplo, los perfiles calificados del asistente (ArtificialIntelligence__Assistant__*).
#   SMTP_USERNAME, SMTP_PASSWORD, SMTP_FROM_ADDRESS
#                            obligatorias la primera vez: sin SMTP la Api no arranca en Production. La contraseña es
#                            una contraseña de aplicación de Gmail, propia de la instalación.
#   Las credenciales de Meta, Jira y correo son propias de cada instalación: el script frena antes de cargar un secreto
#   que ya tiene otra (AB-370).
#   SEED_ADMIN_EMAIL         el correo del administrador inicial (InviteOnly: es la única cuenta que se puede crear).
#   GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET
#                            opcionales: con ellas se prende el ingreso con Google.
#   MODULES_WHATSAPP_ENABLED, MODULES_BUSINESS_FORMS_ENABLED, MODULES_AI_ENABLED, MODULES_ARCA_ENABLED,
#   MODULES_HELPDESK_ENABLED, MODULES_EXTERNAL_DATABASES_ENABLED, MODULES_MCP_ENABLED
#                            true o false. Por defecto, los cinco módulos existentes en true y los dos nuevos en false.
#   EXTERNAL_DB_TUNNELS      opcional: hostname:puerto separados por coma, dentro de 14330–14399. Usa los secretos
#                            cf-access-client-id y cf-access-client-secret ya cargados en la Container App.
#   SQL_MCP_PROFILE          opcional: 14330-v1 usa el túnel y los secretos de esa revisión en la misma réplica.
#                            Omitir conserva el perfil. «off» retira solo el contenedor DAB y su montaje.
#   WHATSAPP_PHONE_NUMBER_ID, WHATSAPP_ACCESS_TOKEN, WHATSAPP_APP_SECRET, WHATSAPP_VERIFY_TOKEN, WHATSAPP_WABA_ID,
#   WHATSAPP_DISPLAY_PHONE_NUMBER, WHATSAPP_SEND_ARGENTINE_MOBILES_WITHOUT_NINE, WHATSAPP_META_APP_ID
#                            opcionales: con el número se prende WhatsApp. Cada instalación tiene su app de Meta
#                            (WHATSAPP_META_APP_ID), con su App Secret, su palabra de verificación y el token de un System
#                            User que sólo alcanza su WABA. En dev el webhook de la app se carga a mano; en un cliente, la
#                            publicación le pone al número un webhook propio hacia su origen. Con
#                            MODULES_WHATSAPP_ENABLED=false se retiran el número, los datos de Meta y sus secretos.
#   HELPDESK_JIRA_BASE_URL, HELPDESK_JIRA_PROJECT_KEY, HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID,
#   HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID, HELPDESK_JIRA_ACCOUNT_EMAIL, HELPDESK_JIRA_API_TOKEN
#                            opcionales: con la dirección de la API de Jira se prende Soporte, y hacen falta todas. Con
#                            una cuenta de servicio es la del gateway, https://api.atlassian.com/ex/jira/<cloudId>
#                            (despliegue.md): el proyecto de soporte, los ids de los tipos «Error» y «Tarea», y el correo
#                            y el token de la cuenta de servicio de la instalación, que no alcanza los pedidos de otra. El
#                            token va como secreto; la etiqueta de la instalación es cliente-$INSTALLATION.
#   LOCATION, RG y los nombres de abajo tienen valores por defecto; los que deben ser únicos en Azure llevan un sufijo
#   derivado de la suscripción, así una segunda corrida encuentra los mismos recursos. Una instalación con otros nombres
#   los pasa en cada corrida (dev, PG y ACA_ENV: README.md): si su Container App usa otro entorno u otro PostgreSQL que
#   los de la corrida, el script frena antes de crear nada y nombra los que usa (AB-372).
set -euo pipefail

# Git Bash convierte en rutas de Windows los argumentos que empiezan con «/» (los IDs de recursos y el -subj de
# openssl). En Cloud Shell no hace nada.
export MSYS_NO_PATHCONV=1

: "${AZURE_SUBSCRIPTION_ID:?Falta AZURE_SUBSCRIPTION_ID}"
INSTALLATION=${INSTALLATION:-dev}
if [[ ! "$INSTALLATION" =~ ^[a-z][a-z0-9]{1,11}$ ]]; then
  # El tope sale del nombre de la Container App (32): ca-arquitecturabase-<instalación>.
  echo "INSTALLATION va en minúsculas y dígitos, de 2 a 12, empezando con una letra." >&2
  exit 1
fi
MODULES_WHATSAPP_ENABLED=${MODULES_WHATSAPP_ENABLED:-true}
MODULES_BUSINESS_FORMS_ENABLED=${MODULES_BUSINESS_FORMS_ENABLED:-true}
MODULES_AI_ENABLED=${MODULES_AI_ENABLED:-true}
MODULES_ARCA_ENABLED=${MODULES_ARCA_ENABLED:-true}
MODULES_HELPDESK_ENABLED=${MODULES_HELPDESK_ENABLED:-true}
MODULES_EXTERNAL_DATABASES_ENABLED=${MODULES_EXTERNAL_DATABASES_ENABLED:-false}
MODULES_MCP_ENABLED=${MODULES_MCP_ENABLED:-false}
for module_flag in MODULES_WHATSAPP_ENABLED MODULES_BUSINESS_FORMS_ENABLED MODULES_AI_ENABLED MODULES_ARCA_ENABLED \
  MODULES_HELPDESK_ENABLED MODULES_EXTERNAL_DATABASES_ENABLED MODULES_MCP_ENABLED; do
  if [[ "${!module_flag}" != true && "${!module_flag}" != false ]]; then
    echo "$module_flag va con true o false." >&2
    exit 1
  fi
done
reconcile_external_db_tunnels=false
external_db_options=(--app)
external_db_renderer="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)/external-db-tunnels.py"
external_db_render() {
  local python=python3 renderer="$external_db_renderer"
  if [[ "$OSTYPE" == msys* || "$OSTYPE" == cygwin* ]]; then
    python=python
    renderer=$(cygpath -m "$renderer")
  fi
  "$python" "$renderer" "$@"
}
if [[ "${SQL_MCP_PROFILE+x}" == x ]]; then
  if [[ "$SQL_MCP_PROFILE" != off && ( "$MODULES_MCP_ENABLED" != true || "$MODULES_EXTERNAL_DATABASES_ENABLED" != true ) ]]; then
    echo "Activar SQL MCP requiere los módulos MCP y Bases externas." >&2
    exit 1
  fi
  external_db_options+=(--sql-mcp "$SQL_MCP_PROFILE")
  reconcile_external_db_tunnels=true
elif [[ "$MODULES_MCP_ENABLED" == false || "$MODULES_EXTERNAL_DATABASES_ENABLED" == false ]]; then
  external_db_options+=(--sql-mcp off)
fi
if [[ "$MODULES_EXTERNAL_DATABASES_ENABLED" == false ]]; then
  external_db_options+=(-- "")
elif [[ "${EXTERNAL_DB_TUNNELS+x}" == x ]]; then
  external_db_options+=(-- "$EXTERNAL_DB_TUNNELS")
  reconcile_external_db_tunnels=true
fi
if [[ "$reconcile_external_db_tunnels" == true ]]; then
  external_db_render --validate "${external_db_options[@]}" || exit 1
fi
render_sql_sidecars() {
  az containerapp show --resource-group "$RG" --name "$APP" --query properties --output json \
    | external_db_render "${external_db_options[@]}"
}
# Soporte a medias no arranca la Api: se frena antes de tocar Azure, con lo que falta.
if [[ "$MODULES_HELPDESK_ENABLED" == true && -n "${HELPDESK_JIRA_BASE_URL:-}" ]]; then
  if [[ ! "$HELPDESK_JIRA_BASE_URL" =~ ^https://[^/[:space:]]+ ]]; then
    echo "HELPDESK_JIRA_BASE_URL va con https, como https://api.atlassian.com/ex/jira/<cloudId>." >&2
    exit 1
  fi
  helpdesk_missing=()
  for name in HELPDESK_JIRA_PROJECT_KEY HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID \
    HELPDESK_JIRA_ACCOUNT_EMAIL HELPDESK_JIRA_API_TOKEN; do
    [[ -n "${!name:-}" ]] || helpdesk_missing+=("$name")
  done
  if ((${#helpdesk_missing[@]})); then
    echo "Con HELPDESK_JIRA_BASE_URL hacen falta también: ${helpdesk_missing[*]}." >&2
    exit 1
  fi
fi
if [[ "$INSTALLATION" == dev ]]; then default_environment=dev default_backup_days=7; else
  default_environment="prod-$INSTALLATION" default_backup_days=14
fi
GITHUB_ENVIRONMENT=${GITHUB_ENVIRONMENT:-$default_environment}

suffix=$(printf %s "$AZURE_SUBSCRIPTION_ID" | sha256sum | cut -c1-6)
LOCATION=${LOCATION:-centralus}
RG=${RG:-rg-arquitecturabase-$INSTALLATION}
# Un solo registry para todas las instalaciones, en el grupo de dev: todas corren la misma imagen.
ACR_RESOURCE_GROUP=${ACR_RESOURCE_GROUP:-rg-arquitecturabase-dev}
ACR=${ACR:-acrarqbasedev$suffix}
PG=${PG:-psql-arqbase-$INSTALLATION-$suffix}
PG_ADMIN=${PG_ADMIN:-pgadmin}
# PostgreSQL puede ir en otra región cercana si la del resto no tiene el tamaño B1ms para la suscripción (SkuNotAvailable).
PG_LOCATION=${PG_LOCATION:-$LOCATION}
PG_BACKUP_DAYS=${PG_BACKUP_DAYS:-$default_backup_days}
# El Storage admite 24 caracteres: con un nombre largo se acorta el prefijo (dev conserva el suyo).
default_storage="starqbase$INSTALLATION$suffix"
(( ${#default_storage} <= 24 )) || default_storage="st$INSTALLATION$suffix"
ST=${ST:-$default_storage}
ACA_ENV=${ACA_ENV:-cae-arquitecturabase-$INSTALLATION}
APP=${APP:-ca-arquitecturabase-$INSTALLATION}
REDIS_APP=${REDIS_APP:-ca-redis-$INSTALLATION}
DEPLOY_IDENTITY=${DEPLOY_IDENTITY:-id-github-arquitecturabase-$INSTALLATION}
CACHE_KEY_PREFIX=${CACHE_KEY_PREFIX:-arquitecturabase:$INSTALLATION}
REDIS_IMAGE_SOURCE=${REDIS_IMAGE_SOURCE:-docker.io/library/redis:8.6@sha256:fa066aacdbdca15b843799d30e0d7d210054ad6ed25646a6311f7ffe18dbe49a}
BUDGET_USD=${BUDGET_USD:-70}

if [[ -z "${GITHUB_OIDC_SUBJECT:-}" ]]; then
  if [[ -z "${GITHUB_REPOSITORY:-}" ]] || ! command -v gh >/dev/null; then
    echo "Falta GITHUB_OIDC_SUBJECT, o GITHUB_REPOSITORY con gh autenticado para deducirlo." >&2
    exit 1
  fi
  oidc_prefix=$(gh api "repos/$GITHUB_REPOSITORY/actions/oidc/customization/sub" --jq '.sub_claim_prefix // empty')
  [[ -n "$oidc_prefix" ]] || oidc_prefix="repo:$GITHUB_REPOSITORY"
  GITHUB_OIDC_SUBJECT="$oidc_prefix:environment:$GITHUB_ENVIRONMENT"
fi

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
if [[ "$OSTYPE" == msys* || "$OSTYPE" == cygwin* ]]; then
  # En Windows, az y openssl son programas nativos: la carpeta temporal va como C:/..., y az termina cada línea con \r.
  tmp=$(cygpath -m "$tmp")
  az() { command az "$@" | tr -d '\r'; }
fi

log() { printf '\n==> %s\n' "$*"; }
exists() { "$@" --only-show-errors --output none >/dev/null 2>&1; }
# Hex y base64 no llevan caracteres que rompan una cadena de conexión ni la línea de comandos de az.cmd.
random_hex() { openssl rand -hex "$1"; }
random_b64() { openssl rand -base64 "$1" | tr -d '\n'; }
# PostgreSQL pide tres clases de caracteres: minúsculas, mayúsculas y dígitos alcanzan.
random_pg_password() { printf '%s%s' "$(random_hex 16)" "$(random_hex 8 | tr 'a-f' 'A-F')"; }

az account set --subscription "$AZURE_SUBSCRIPTION_ID"
# Al volver a correr sobre una instalación que ya existe, los nombres de la corrida tienen que ser los de sus recursos:
# con otros, el script crearía un entorno vacío al lado del real y le cambiaría la revisión a Redis antes de frenar en
# PostgreSQL, como en dev sin sus PG y ACA_ENV (AB-372). Antes de crear nada se comparan con los que usa su Container App.
log "Nombres de la instalación: entorno $ACA_ENV y PostgreSQL $PG"
if exists az containerapp show --resource-group "$RG" --name "$APP"; then
  names_in_use=() names_to_pass=()
  app_environment=$(az containerapp show --resource-group "$RG" --name "$APP" --query properties.managedEnvironmentId \
    --output tsv)
  environment_id="/subscriptions/$AZURE_SUBSCRIPTION_ID/resourceGroups/$RG/providers/Microsoft.App/managedEnvironments/$ACA_ENV"
  # Azure no distingue mayúsculas en los IDs y a veces los devuelve en minúsculas.
  if [[ "${app_environment,,}" != "${environment_id,,}" ]]; then
    names_in_use+=("el entorno ${app_environment##*/}") names_to_pass+=("ACA_ENV=${app_environment##*/}")
  fi
  # La conexión lleva la contraseña: de ella sólo se toma el servidor, y no se muestra.
  database_host='(^|;)Host=([^.;]+)'
  app_database=$(az containerapp secret list --resource-group "$RG" --name "$APP" --show-values \
    --query "[?name=='db-connection'].value | [0]" --output tsv)
  if [[ "$app_database" =~ $database_host ]] && [[ "${BASH_REMATCH[2],,}" != "${PG,,}" ]]; then
    names_in_use+=("el servidor PostgreSQL ${BASH_REMATCH[2]}") names_to_pass+=("PG=${BASH_REMATCH[2]}")
  fi
  unset app_database
  if ((${#names_to_pass[@]})); then
    echo "La instalación ya existe con otros nombres que los de esta corrida: su Container App $APP usa" \
      "${names_in_use[0]}${names_in_use[1]:+ y ${names_in_use[1]}}. Volvé a correr el script con ${names_to_pass[*]};" \
      "no se creó nada." >&2
    exit 1
  fi
  # Validate the selected listener and secret references before changing the existing installation.
  if [[ "$reconcile_external_db_tunnels" == true ]]; then
    render_sql_sidecars > /dev/null
  fi
elif [[ "${SQL_MCP_PROFILE:-off}" != off ]]; then
  echo "Creá la instalación y cargá los secretos del perfil antes de activar SQL MCP." >&2
  exit 1
fi
for namespace in Microsoft.App Microsoft.OperationalInsights Microsoft.ContainerRegistry Microsoft.DBforPostgreSQL \
  Microsoft.Storage Microsoft.ManagedIdentity Microsoft.Insights; do
  az provider register --namespace "$namespace" --wait --only-show-errors
done

log "Grupo de recursos $RG (instalación $INSTALLATION)"
# Si ya existe se reusa aunque esté en otra región: la del grupo es sólo dónde guarda sus datos de gestión.
if ! exists az group show --name "$RG"; then
  az group create --name "$RG" --location "$LOCATION" --tags "installation=$INSTALLATION" --output none
fi

log "Registry compartido $ACR, en $ACR_RESOURCE_GROUP (Basic, sin usuario administrador)"
if ! exists az acr show --resource-group "$ACR_RESOURCE_GROUP" --name "$ACR"; then
  if [[ "$ACR_RESOURCE_GROUP" != "$RG" ]]; then
    echo "No está el registry $ACR en $ACR_RESOURCE_GROUP: se crea con la instalación dev, antes que los clientes." >&2
    exit 1
  fi
  az acr create --resource-group "$RG" --name "$ACR" --location "$LOCATION" --sku Basic --admin-enabled false --output none
fi
ACR_ID=$(az acr show --resource-group "$ACR_RESOURCE_GROUP" --name "$ACR" --query id --output tsv)
# Redis sale del registry propio: Container Apps no depende del límite de descargas anónimas de Docker Hub. Corre fijado
# por su huella, así una etiqueta pisada en el registry no cambia lo que corre una instalación (AB-369).
[[ "$REDIS_IMAGE_SOURCE" =~ ^([^@]+):([^:@/]+)@(sha256:[a-f0-9]{64})$ ]] || {
  echo "REDIS_IMAGE_SOURCE va con etiqueta y huella, como docker.io/library/redis:8.6@sha256:<huella>." >&2
  exit 1
}
redis_source=${BASH_REMATCH[1]} redis_tag=${BASH_REMATCH[2]} redis_digest=${BASH_REMATCH[3]}
redis_image="$ACR.azurecr.io/redis@$redis_digest"
if ! exists az acr repository show --name "$ACR" --image "redis@$redis_digest"; then
  az acr import --name "$ACR" --source "$redis_source@$redis_digest" --image "redis:$redis_tag" --force --output none
fi

log "Entorno de Container Apps $ACA_ENV"
if ! exists az containerapp env show --resource-group "$RG" --name "$ACA_ENV"; then
  # Log Analytics explícito: la consola JSON de la Api llega a ContainerAppConsoleLogs_CL (despliegue.md, logs).
  az containerapp env create --resource-group "$RG" --name "$ACA_ENV" --location "$LOCATION" \
    --logs-destination log-analytics --output none
fi
ENV_ID=$(az containerapp env show --resource-group "$RG" --name "$ACA_ENV" --query id --output tsv)

# Las Container Apps se crean con un PUT a ARM en una versión estable de la API: `az containerapp create --yaml` arma un
# cuerpo que la API rechaza («could not be converted to System.Boolean»), con la extensión y sin ella (az 2.93).
CONTAINER_APPS_API=2024-03-01
apps_url="https://management.azure.com/subscriptions/$AZURE_SUBSCRIPTION_ID/resourceGroups/$RG/providers/Microsoft.App/containerApps"
wait_for_app() { # $1 nombre
  local state=""
  for _ in $(seq 1 60); do
    state=$(az containerapp show --resource-group "$RG" --name "$1" --query properties.provisioningState --output tsv)
    [[ "$state" == Succeeded ]] && return 0
    [[ "$state" == Failed ]] && break
    sleep 5
  done
  echo "La Container App $1 quedó en «$state»." >&2
  return 1
}
create_app() { # $1 nombre, $2 archivo JSON
  az rest --method PUT --url "$apps_url/$1?api-version=$CONTAINER_APPS_API" --body "@$2" --output none
  wait_for_app "$1"
}

# Redis interno: ingress TCP sólo dentro del entorno, sin puerto en Internet. Los valores reconstruibles tienen TTL,
# pueden salir por presión de memoria y no persisten a disco.
log "Redis interno $REDIS_APP"
if ! exists az containerapp show --resource-group "$RG" --name "$REDIS_APP"; then
  cat > "$tmp/redis.json" <<JSON
{"location": "$LOCATION", "identity": {"type": "SystemAssigned"}, "properties": {
  "managedEnvironmentId": "$ENV_ID",
  "configuration": {
    "activeRevisionsMode": "Single",
    "secrets": [{"name": "redis-password", "value": "$(random_hex 32)"}],
    "ingress": {"external": false, "transport": "tcp", "targetPort": 6379, "exposedPort": 6379}
  },
  "template": {
    "containers": [{"name": "redis", "image": "mcr.microsoft.com/k8se/quickstart:latest", "resources": {"cpu": 0.25, "memory": "0.5Gi"}}],
    "scale": {"minReplicas": 1, "maxReplicas": 1}
  }
}}
JSON
  create_app "$REDIS_APP" "$tmp/redis.json"
  rm -f "$tmp/redis.json"
fi

# La Api conecta al nombre de Redis por el puerto 6379. Si ya hay deriva, detenerse sin tocar su configuración.
redis_ingress=$(az containerapp show --resource-group "$RG" --name "$REDIS_APP" \
  --query "properties.configuration.ingress | @ && join(':', [to_string(external), to_string(transport), to_string(targetPort), to_string(not_null(exposedPort, targetPort))])" \
  --output tsv)
if [[ "${redis_ingress,,}" != false:tcp:6379:6379 ]]; then
  echo "La Container App $REDIS_APP requiere ingress TCP interno (external=false, targetPort=6379, exposedPort=6379). Corregí el ingress antes de reaplicar." >&2
  exit 1
fi

redis_identity=$(az containerapp show --resource-group "$RG" --name "$REDIS_APP" --query identity.principalId --output tsv)
az role assignment create --assignee-object-id "$redis_identity" --assignee-principal-type ServicePrincipal \
  --role AcrPull --scope "$ACR_ID" --output none
redis_command=$(cat <<'COMMAND'
exec redis-server --requirepass "$REDIS_PASSWORD" --maxmemory 256mb --maxmemory-policy allkeys-lru --save '' --appendonly no --rename-command FLUSHALL '' --rename-command FLUSHDB '' --rename-command CONFIG '' --rename-command DEBUG '' --rename-command REPLICAOF '' --rename-command SLAVEOF '' --rename-command MODULE ''
COMMAND
)
redis_current_image=$(az containerapp show --resource-group "$RG" --name "$REDIS_APP" \
  --query 'properties.template.containers[0].image' --output tsv)
redis_current_command=$(az containerapp show --resource-group "$RG" --name "$REDIS_APP" \
  --query 'properties.template.containers[0].args[1]' --output tsv)
if [[ "$redis_current_image" != "$redis_image" || "$redis_current_command" != "$redis_command" ]]; then
  az containerapp registry set --resource-group "$RG" --name "$REDIS_APP" --server "$ACR.azurecr.io" --identity system --output none
  # El contenedor real va en un PATCH, que en Container Apps es JSON Merge Patch: reemplaza el template y deja la
  # configuración (el secreto y el registry). `az containerapp update --args` no acepta valores que empiezan con «-».
  redis_command_json=${redis_command//\"/\\\"}
  cat > "$tmp/redis-template.json" <<JSON
{"properties": {"template": {
  "containers": [{
    "name": "redis",
    "image": "$redis_image",
    "command": ["/bin/sh"],
    "args": ["-c", "$redis_command_json"],
    "env": [{"name": "REDIS_PASSWORD", "secretRef": "redis-password"}],
    "resources": {"cpu": 0.25, "memory": "0.5Gi"}
  }],
  "scale": {"minReplicas": 1, "maxReplicas": 1}
}}}
JSON
  az rest --method PATCH --url "$apps_url/$REDIS_APP?api-version=$CONTAINER_APPS_API" \
    --body "@$tmp/redis-template.json" --output none
  wait_for_app "$REDIS_APP"
fi

log "Container App $APP (Api y front)"
if ! exists az containerapp show --resource-group "$RG" --name "$APP"; then
  # La imagen de ejemplo no pasa los probes: el primer despliegue la reemplaza por la Api (azure-setup.md#probes).
  cat > "$tmp/app.json" <<JSON
{"location": "$LOCATION", "identity": {"type": "SystemAssigned"}, "properties": {
  "managedEnvironmentId": "$ENV_ID",
  "configuration": {
    "activeRevisionsMode": "Single",
    "ingress": {"external": true, "transport": "auto", "targetPort": 8080, "allowInsecure": false}
  },
  "template": {
    "terminationGracePeriodSeconds": 60,
    "containers": [{
      "name": "api",
      "image": "mcr.microsoft.com/k8se/quickstart:latest",
      "resources": {"cpu": 0.5, "memory": "1Gi"},
      "probes": [
        {"type": "Startup", "httpGet": {"path": "/alive", "port": 8080}, "initialDelaySeconds": 5, "periodSeconds": 10, "timeoutSeconds": 3, "failureThreshold": 10},
        {"type": "Liveness", "httpGet": {"path": "/alive", "port": 8080}, "periodSeconds": 30, "timeoutSeconds": 5},
        {"type": "Readiness", "httpGet": {"path": "/health", "port": 8080}, "periodSeconds": 10, "timeoutSeconds": 5}
      ]
    }],
    "scale": {"minReplicas": 1, "maxReplicas": 1}
  }
}}
JSON
  create_app "$APP" "$tmp/app.json"
fi
APP_IDENTITY=$(az containerapp show --resource-group "$RG" --name "$APP" --query identity.principalId --output tsv)
FQDN=$(az containerapp show --resource-group "$RG" --name "$APP" --query properties.configuration.ingress.fqdn --output tsv)
ORIGIN="https://$FQDN"
az role assignment create --assignee-object-id "$APP_IDENTITY" --assignee-principal-type ServicePrincipal \
  --role AcrPull --scope "$ACR_ID" --output none
az containerapp registry set --resource-group "$RG" --name "$APP" --server "$ACR.azurecr.io" --identity system --output none

# Dominio propio con certificado administrado (gratis). Azure pide antes dos registros DNS: el CNAME hacia el FQDN y el
# TXT asuid con el ID de verificación de la app. Sin ellos se sigue con el FQDN y se vuelve a correr cuando estén.
domain_pending=""
if [[ -n "${CUSTOM_DOMAIN:-}" ]]; then
  log "Dominio $CUSTOM_DOMAIN"
  binding=$(az containerapp hostname list --resource-group "$RG" --name "$APP" \
    --query "[?name=='$CUSTOM_DOMAIN'].bindingType | [0]" --output tsv 2>/dev/null || true)
  if [[ "$binding" != SniEnabled ]]; then
    if { [[ -n "$binding" ]] || exists az containerapp hostname add --resource-group "$RG" --name "$APP" --hostname "$CUSTOM_DOMAIN"; } &&
      exists az containerapp hostname bind --resource-group "$RG" --name "$APP" --hostname "$CUSTOM_DOMAIN" \
        --environment "$ACA_ENV" --validation-method CNAME; then
      binding=SniEnabled
    else
      domain_pending=$(az containerapp show --resource-group "$RG" --name "$APP" --query properties.customDomainVerificationId --output tsv)
    fi
  fi
  [[ "$binding" == SniEnabled ]] && ORIGIN="https://$CUSTOM_DOMAIN"
fi

log "Archivos privados en $ST"
if ! exists az storage account show --resource-group "$RG" --name "$ST"; then
  az storage account create --resource-group "$RG" --name "$ST" --location "$LOCATION" --kind StorageV2 \
    --sku Standard_LRS --allow-blob-public-access false --allow-shared-key-access false --min-tls-version TLS1_2 \
    --output none
  az storage account blob-service-properties update --resource-group "$RG" --account-name "$ST" \
    --enable-delete-retention true --delete-retention-days 14 --enable-container-delete-retention true \
    --container-delete-retention-days 14 --enable-versioning true --enable-change-feed true --change-feed-days 14 \
    --enable-restore-policy true --restore-days 13 --output none
fi
if ! exists az storage container-rm show --resource-group "$RG" --storage-account "$ST" --name files-content; then
  az storage container-rm create --resource-group "$RG" --storage-account "$ST" --name files-content \
    --public-access off --output none
fi
ST_ID=$(az storage account show --resource-group "$RG" --name "$ST" --query id --output tsv)
az role assignment create --assignee-object-id "$APP_IDENTITY" --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Data Contributor" --scope "$ST_ID/blobServices/default/containers/files-content" --output none
# Para emitir SAS de delegación de usuario de un solo uso y que el navegador suba directo al contenedor privado.
az role assignment create --assignee-object-id "$APP_IDENTITY" --assignee-principal-type ServicePrincipal \
  --role "Storage Blob Delegator" --scope "$ST_ID" --output none
az storage account blob-service-properties cors-rule clear --resource-group "$RG" --account-name "$ST" --output none
az storage account blob-service-properties cors-rule add --resource-group "$RG" --account-name "$ST" \
  --allowed-origins "$ORIGIN" --allowed-methods PUT OPTIONS --allowed-headers "*" \
  --exposed-headers "ETag" "x-ms-request-id" --max-age 3600 --output none

# Los secretos de la Api viven en la Container App: se crean sólo los que faltan y nunca se muestran. deploy.yml lee
# de ahí la conexión de la base para las migraciones.
existing_secrets=" $(az containerapp secret list --resource-group "$RG" --name "$APP" --query '[].name' --output tsv | tr '\n' ' ') "
has_secret() { [[ "$existing_secrets" == *" $1 "* ]]; }
new_secrets=()
# Un origen por instalación. No se rota al volver a aplicar el provisionador.
has_secret messaging-origin || new_secrets+=("messaging-origin=$(random_hex 16)")
initialize_external_db_ring=false
initialize_mcp_ring=false

log "PostgreSQL $PG (B1ms, 32 GB, versión 18, respaldos de $PG_BACKUP_DAYS días) y base appdb"
if ! has_secret db-connection; then
  pg_password=$(random_pg_password)
  if exists az postgres flexible-server show --resource-group "$RG" --name "$PG"; then
    # El servidor existe pero su contraseña no quedó guardada (una corrida cortada): se cambia por una nueva.
    az postgres flexible-server update --resource-group "$RG" --name "$PG" --admin-password "$pg_password" --output none
  else
    az postgres flexible-server create --resource-group "$RG" --name "$PG" --location "$PG_LOCATION" \
      --admin-user "$PG_ADMIN" --admin-password "$pg_password" --sku-name Standard_B1ms --tier Burstable \
      --version 18 --storage-size 32 --public-access None --backup-retention "$PG_BACKUP_DAYS" --geo-redundant-backup Disabled \
      --yes --output none
  fi
  # Se guarda enseguida: si la corrida se corta después, la próxima no vuelve a cambiar la contraseña.
  # Maximum Pool Size: el B1ms admite unas 50 conexiones; 15 por réplica deja lugar a dos revisiones y al bundle.
  az containerapp secret set --resource-group "$RG" --name "$APP" --output none --secrets \
    "db-connection=Host=$PG.postgres.database.azure.com;Port=5432;Database=appdb;Username=$PG_ADMIN;Password=$pg_password;SSL Mode=Require;Maximum Pool Size=15"
  unset pg_password
fi
# az 2.93 renombró argumentos de `flexible-server db` y `firewall-rule`: el servidor pasó a --server-name y la base o la
# regla, a --name (antes --database-name y --rule-name). Se arma la forma que entiende la CLI instalada.
if az postgres flexible-server firewall-rule create --help 2>/dev/null | grep -q -- '--rule-name'; then
  database_args=(--server-name "$PG" --database-name appdb)
  rule_args=(--name "$PG" --rule-name allow-azure-services)
else
  database_args=(--server-name "$PG" --name appdb)
  rule_args=(--server-name "$PG" --name allow-azure-services)
fi
# Desde az 2.93, `--public-access None` crea el servidor con el acceso público apagado, y sin él no hay reglas de
# firewall. Prenderlo no abre nada: sólo entran las IP de las reglas.
if [[ "$(az postgres flexible-server show --resource-group "$RG" --name "$PG" --query network.publicNetworkAccess --output tsv)" != Enabled ]]; then
  az postgres flexible-server update --resource-group "$RG" --name "$PG" --public-access Enabled --yes --output none
fi
if [[ "$(az postgres flexible-server show --resource-group "$RG" --name "$PG" --query backup.backupRetentionDays --output tsv)" != "$PG_BACKUP_DAYS" ]]; then
  az postgres flexible-server update --resource-group "$RG" --name "$PG" --backup-retention "$PG_BACKUP_DAYS" --output none
fi
if ! exists az postgres flexible-server db show --resource-group "$RG" "${database_args[@]}"; then
  az postgres flexible-server db create --resource-group "$RG" "${database_args[@]}" --output none
fi
# Permite conexiones desde Azure (también de otras suscripciones; siguen pidiendo usuario y contraseña). Es la
# simplificación de dev de azure-setup.md: antes de datos reales, red privada.
if ! exists az postgres flexible-server firewall-rule show --resource-group "$RG" "${rule_args[@]}"; then
  az postgres flexible-server firewall-rule create --resource-group "$RG" "${rule_args[@]}" \
    --start-ip-address 0.0.0.0 --end-ip-address 0.0.0.0 --output none
fi

log "Secretos de la Api"
# La publicación controla los cambios de clave. Al reaplicar, usá la misma referencia de la revisión.
dispatch_resume_number=$(az containerapp show --resource-group "$RG" --name "$APP" \
  --query "properties.template.containers[0].env[?name=='WHATSAPP_DISPATCH_RESUME_PHONE_NUMBER_ID'].value | [0]" \
  --output tsv)
[[ -z "$dispatch_resume_number" ]] || { echo "Esperá a cerrar la pausa de WhatsApp antes de reaplicar." >&2; exit 1; }
login_code_hash_ref=$(az containerapp show --resource-group "$RG" --name "$APP" \
  --query "properties.template.containers[0].env[?name=='Authentication__LoginCode__HashKey'].secretRef | [0]" \
  --output tsv)
if [[ -z "$login_code_hash_ref" ]]; then
  login_code_hash_setting=$(az containerapp show --resource-group "$RG" --name "$APP" \
    --query "properties.template.containers[0].env[?name=='Authentication__LoginCode__HashKey'].name | [0]" \
    --output tsv)
  [[ -z "$login_code_hash_setting" ]] || { echo "La clave de códigos debe ser una referencia a un secreto." >&2; exit 1; }
  login_code_hash_ref=login-code-hash-key
  has_secret "$login_code_hash_ref" || new_secrets+=("$login_code_hash_ref=$(random_b64 48)")
fi
if ! has_secret redis-connection; then
  redis_password=$(az containerapp secret show --resource-group "$RG" --name "$REDIS_APP" --secret-name redis-password --query value --output tsv)
  new_secrets+=("redis-connection=$REDIS_APP:6379,password=$redis_password,abortConnect=false")
  unset redis_password
fi
# Tres PFX autofirmados: firma y cifrado de OpenIddict, y el que cifra las claves de Data Protection. Comparten una
# contraseña, que se genera con ellos. Respaldo: `az containerapp secret show`, guardado aparte de la base.
if ! has_secret signing-pfx; then
  pfx_password=$(random_hex 24)
  make_pfx() {
    openssl req -x509 -newkey rsa:2048 -nodes -days 1825 -subj "/CN=ArquitecturaBase $1" -addext "keyUsage=$2" \
      -keyout "$tmp/key.pem" -out "$tmp/cert.pem" 2>/dev/null
    openssl pkcs12 -export -inkey "$tmp/key.pem" -in "$tmp/cert.pem" -passout "pass:$pfx_password" -out "$tmp/cert.pfx"
    base64 -w0 "$tmp/cert.pfx"
    rm -f "$tmp/key.pem" "$tmp/cert.pem" "$tmp/cert.pfx"
  }
  new_secrets+=("pfx-password=$pfx_password")
  new_secrets+=("signing-pfx=$(make_pfx Signing digitalSignature)")
  new_secrets+=("encryption-pfx=$(make_pfx Encryption keyEncipherment)")
  new_secrets+=("dataprotection-pfx=$(make_pfx DataProtection keyEncipherment,digitalSignature)")
  unset pfx_password
fi
# Anillos de IA y ARCA: un ID y una clave propios de esta instalación, que no se comparten con otra (configurar-ia.md).
if [[ "$MODULES_AI_ENABLED" == true ]]; then
  has_secret ai-installation-id || new_secrets+=("ai-installation-id=$(random_hex 16)")
  has_secret ai-key-v1 || new_secrets+=("ai-key-v1=$(random_b64 32)")
  [[ -z "${GOOGLE_PLACES_API_KEY:-}" ]] || new_secrets+=("google-places-api-key=$GOOGLE_PLACES_API_KEY")
fi
if [[ "$MODULES_ARCA_ENABLED" == true ]]; then
  has_secret arca-installation-id || new_secrets+=("arca-installation-id=$(random_hex 16)")
  has_secret arca-key-v1 || new_secrets+=("arca-key-v1=$(random_b64 32)")
fi
if [[ "$MODULES_EXTERNAL_DATABASES_ENABLED" == true ]]; then
  if [[ -n "${EXTERNAL_DB_TUNNELS:-}" || "${SQL_MCP_PROFILE:-off}" != off ]]; then
    for name in cf-access-client-id cf-access-client-secret; do
      if ! has_secret "$name"; then
        echo "Falta el secreto $name en la Container App." >&2
        exit 1
      fi
    done
  fi
  external_db_active_key=$(az containerapp show --resource-group "$RG" --name "$APP" \
    --query "properties.template.containers[0].env[?name=='ExternalDatabases__SecretProtection__ActiveKeyId'].name | [0]" \
    --output tsv)
  if [[ -z "$external_db_active_key" ]]; then
    initialize_external_db_ring=true
    has_secret external-db-installation-id || new_secrets+=("external-db-installation-id=$(random_hex 16)")
    has_secret external-db-key-v1 || new_secrets+=("external-db-key-v1=$(random_b64 32)")
  fi
fi
if [[ "$MODULES_MCP_ENABLED" == true ]]; then
  mcp_active_key=$(az containerapp show --resource-group "$RG" --name "$APP" \
    --query "properties.template.containers[0].env[?name=='Mcp__SecretProtection__ActiveKeyId'].name | [0]" \
    --output tsv)
  if [[ -z "$mcp_active_key" ]]; then
    initialize_mcp_ring=true
    has_secret mcp-installation-id || new_secrets+=("mcp-installation-id=$(random_hex 16)")
    has_secret mcp-key-v1 || new_secrets+=("mcp-key-v1=$(random_b64 32)")
  fi
fi
if [[ -n "${SMTP_PASSWORD:-}" ]]; then
  new_secrets+=("smtp-password=$SMTP_PASSWORD")
elif ! has_secret smtp-password; then
  echo "Falta SMTP_PASSWORD: sin SMTP la Api no arranca en Production." >&2
  exit 1
fi
[[ -n "${GOOGLE_CLIENT_SECRET:-}" ]] && new_secrets+=("google-client-secret=$GOOGLE_CLIENT_SECRET")
if [[ "$MODULES_WHATSAPP_ENABLED" == true && -n "${WHATSAPP_PHONE_NUMBER_ID:-}" ]]; then
  : "${WHATSAPP_ACCESS_TOKEN:?Con WHATSAPP_PHONE_NUMBER_ID hace falta WHATSAPP_ACCESS_TOKEN}"
  : "${WHATSAPP_APP_SECRET:?El webhook necesita WHATSAPP_APP_SECRET}"
  : "${WHATSAPP_VERIFY_TOKEN:?El webhook necesita WHATSAPP_VERIFY_TOKEN}"
  new_secrets+=("whatsapp-access-token=$WHATSAPP_ACCESS_TOKEN" "whatsapp-app-secret=$WHATSAPP_APP_SECRET"
    "whatsapp-verify-token=$WHATSAPP_VERIFY_TOKEN")
fi
if [[ "$MODULES_HELPDESK_ENABLED" == true && -n "${HELPDESK_JIRA_BASE_URL:-}" ]]; then
  new_secrets+=("helpdesk-jira-token=$HELPDESK_JIRA_API_TOKEN")
fi
# Cada instalación lleva sus propias credenciales de Meta, Jira y correo (AB-370): con las de otra, quien obtuviera los
# secretos de una podría mandar desde el número de otra, firmar sus webhooks o leer sus pedidos. Antes de cargarlas se
# comparan con las de las demás instalaciones, sin mostrar ningún valor.
refuse_shared_secrets() { # los secretos «nombre=valor» que se van a cargar
  local own=() secret name value other_group other_app installations values reused=()
  for secret in "$@"; do
    case "${secret%%=*}" in
      whatsapp-access-token | whatsapp-app-secret | whatsapp-verify-token | smtp-password | helpdesk-jira-token)
        own+=("$secret") ;;
    esac
  done
  ((${#own[@]})) || return 0
  installations=$(az containerapp list --query "[?starts_with(name, 'ca-arquitecturabase-')].[resourceGroup, name]" \
    --output tsv)
  while read -r other_group other_app; do
    [[ -n "$other_app" && "$other_app" != "$APP" ]] || continue
    values=$(az containerapp secret list --resource-group "$other_group" --name "$other_app" --show-values \
      --query "[?name=='whatsapp-access-token' || name=='whatsapp-app-secret' || name=='whatsapp-verify-token' || name=='smtp-password' || name=='helpdesk-jira-token'].[name, value]" \
      --output tsv)
    while IFS=$'\t' read -r name value; do
      for secret in "${own[@]}"; do
        if [[ "$secret" == "$name=$value" ]]; then reused+=("$name (${other_app#ca-arquitecturabase-})"); fi
      done
    done <<< "$values"
  done <<< "$installations"
  if ((${#reused[@]})); then
    echo "Cada instalación lleva sus propias credenciales, y estas ya las usa otra: ${reused[*]}." >&2
    return 1
  fi
}
if ((${#new_secrets[@]})); then
  refuse_shared_secrets "${new_secrets[@]}"
  az containerapp secret set --resource-group "$RG" --name "$APP" --secrets "${new_secrets[@]}" --output none
fi
unset new_secrets

log "Configuración de la Api"
settings=(
  ASPNETCORE_ENVIRONMENT=Production
  ConnectionStrings__appdb=secretref:db-connection
  ConnectionStrings__cache=secretref:redis-connection
  Messaging__Origin=secretref:messaging-origin
  "Caching__KeyPrefix=$CACHE_KEY_PREFIX"
  ForwardedHeaders__TrustAll=true
  "Authentication__Issuer=$ORIGIN/"
  "Authentication__Clients__Web__RedirectUris__0=$ORIGIN/auth/callback"
  "Authentication__Clients__Web__RedirectUris__1=$ORIGIN/silent-renew.html"
  "Authentication__Clients__Web__PostLogoutRedirectUris__0=$ORIGIN/login"
  "Authentication__LoginCode__HashKey=secretref:$login_code_hash_ref"
  Authentication__Certificates__Signing__Base64=secretref:signing-pfx
  Authentication__Certificates__Signing__Password=secretref:pfx-password
  Authentication__Certificates__Encryption__Base64=secretref:encryption-pfx
  Authentication__Certificates__Encryption__Password=secretref:pfx-password
  Authentication__Certificates__DataProtection__Base64=secretref:dataprotection-pfx
  Authentication__Certificates__DataProtection__Password=secretref:pfx-password
  FileStorage__Enabled=true
  FileStorage__CredentialMode=ManagedIdentity
  "FileStorage__ServiceUri=https://$ST.blob.core.windows.net/"
  FileStorage__ContentContainer=files-content
  Email__Smtp__Password=secretref:smtp-password
)
[[ -n "${SMTP_USERNAME:-}" ]] && settings+=("Email__Smtp__UserName=$SMTP_USERNAME")
[[ -n "${SMTP_FROM_ADDRESS:-}" ]] && settings+=("Email__Smtp__FromAddress=$SMTP_FROM_ADDRESS")
[[ -n "${SEED_ADMIN_EMAIL:-}" ]] && settings+=("Seed__AdminEmail=$SEED_ADMIN_EMAIL")
# El tope diario queda por debajo del cupo de la casilla de la instalación (despliegue.md, «Cupo del correo»).
[[ -n "${EMAIL_DAILY_LIMIT:-}" ]] && settings+=("Email__DailyLimit=$EMAIL_DAILY_LIMIT")
if [[ "$MODULES_AI_ENABLED" == true ]]; then
  settings+=(ArtificialIntelligence__SecretProtection__InstallationId=secretref:ai-installation-id
    ArtificialIntelligence__SecretProtection__ActiveKeyId=v1
    ArtificialIntelligence__SecretProtection__Keys__v1=secretref:ai-key-v1)
  [[ -z "${GOOGLE_PLACES_API_KEY:-}" ]] || settings+=(ArtificialIntelligence__GooglePlaces__ApiKey=secretref:google-places-api-key)
fi
if [[ "$MODULES_ARCA_ENABLED" == true ]]; then
  settings+=(Arca__SecretProtection__InstallationId=secretref:arca-installation-id
    Arca__SecretProtection__ActiveKeyId=v1
    Arca__SecretProtection__Keys__v1=secretref:arca-key-v1)
fi
if [[ "$initialize_external_db_ring" == true ]]; then
  settings+=(ExternalDatabases__SecretProtection__InstallationId=secretref:external-db-installation-id
    ExternalDatabases__SecretProtection__ActiveKeyId=v1
    ExternalDatabases__SecretProtection__Keys__v1=secretref:external-db-key-v1)
fi
if [[ "$initialize_mcp_ring" == true ]]; then
  settings+=(Mcp__SecretProtection__InstallationId=secretref:mcp-installation-id
    Mcp__SecretProtection__ActiveKeyId=v1
    Mcp__SecretProtection__Keys__v1=secretref:mcp-key-v1)
fi
if [[ -n "${EXTRA_SETTINGS_FILE:-}" ]]; then
  while IFS= read -r line || [[ -n "$line" ]]; do
    line=${line%$'\r'}
    [[ "$line" == *=* && "$line" != \#* ]] || continue
    key=${line%%=*}
    key=${key//__/:}
    case "${key,,}" in
      authentication:logincode:hashkey|whatsapp_dispatch_compatibility|whatsapp_dispatch_resume_phone_number_id)
        echo "EXTRA_SETTINGS_FILE contiene una opción reservada al control de publicación." >&2
        exit 1 ;;
    esac
    settings+=("$line")
  done < "$EXTRA_SETTINGS_FILE"
fi
if [[ -n "${GOOGLE_CLIENT_ID:-}" ]]; then
  settings+=("Authentication__Google__ClientId=$GOOGLE_CLIENT_ID" Authentication__Google__ClientSecret=secretref:google-client-secret)
fi
# Con el módulo instalado, el número configura el transporte y el webhook se carga después en Meta.
if [[ "$MODULES_WHATSAPP_ENABLED" == true && -n "${WHATSAPP_PHONE_NUMBER_ID:-}" ]]; then
  settings+=(
    "WhatsApp__PhoneNumberId=$WHATSAPP_PHONE_NUMBER_ID"
    WhatsApp__AccessToken=secretref:whatsapp-access-token
    WhatsApp__AppSecret=secretref:whatsapp-app-secret
    WhatsApp__VerifyToken=secretref:whatsapp-verify-token
  )
  [[ -n "${WHATSAPP_WABA_ID:-}" ]] && settings+=("WhatsApp__WabaId=$WHATSAPP_WABA_ID")
  [[ -n "${WHATSAPP_META_APP_ID:-}" ]] && settings+=("WhatsApp__MetaAppId=$WHATSAPP_META_APP_ID")
  [[ -n "${WHATSAPP_DISPLAY_PHONE_NUMBER:-}" ]] && settings+=("WhatsApp__DisplayPhoneNumber=$WHATSAPP_DISPLAY_PHONE_NUMBER")
  [[ -n "${WHATSAPP_SEND_ARGENTINE_MOBILES_WITHOUT_NINE:-}" ]] &&
    settings+=("WhatsApp__SendArgentineMobilesWithoutNine=$WHATSAPP_SEND_ARGENTINE_MOBILES_WITHOUT_NINE")
fi
# Soporte usa la dirección de Jira para configurar el módulo instalado.
if [[ "$MODULES_HELPDESK_ENABLED" == true && -n "${HELPDESK_JIRA_BASE_URL:-}" ]]; then
  settings+=(
    "Helpdesk__Jira__BaseUrl=$HELPDESK_JIRA_BASE_URL"
    "Helpdesk__Jira__ProjectKey=$HELPDESK_JIRA_PROJECT_KEY"
    "Helpdesk__Jira__ProblemIssueTypeId=$HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID"
    "Helpdesk__Jira__ImprovementIssueTypeId=$HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID"
    "Helpdesk__Jira__AccountEmail=$HELPDESK_JIRA_ACCOUNT_EMAIL"
    Helpdesk__Jira__ApiToken=secretref:helpdesk-jira-token
    "Helpdesk__CustomerLabel=cliente-$INSTALLATION"
  )
fi
settings+=(
  "Modules__WhatsApp__Enabled=$MODULES_WHATSAPP_ENABLED"
  "Modules__BusinessForms__Enabled=$MODULES_BUSINESS_FORMS_ENABLED"
  "Modules__ArtificialIntelligence__Enabled=$MODULES_AI_ENABLED"
  "Modules__Arca__Enabled=$MODULES_ARCA_ENABLED"
  "Modules__Helpdesk__Enabled=$MODULES_HELPDESK_ENABLED"
  "Modules__ExternalDatabases__Enabled=$MODULES_EXTERNAL_DATABASES_ENABLED"
  "Modules__Mcp__Enabled=$MODULES_MCP_ENABLED"
)
# Al apagar WhatsApp se retiran el número, los datos de su app de Meta y sus secretos (AB-370): una instalación sin
# WhatsApp no guarda un token que alcance un número. Los secretos salen después de la revisión que deja de usarlos.
retired_settings=()
if [[ "$MODULES_WHATSAPP_ENABLED" == false ]]; then
  whatsapp_settings=$(az containerapp show --resource-group "$RG" --name "$APP" \
    --query "properties.template.containers[0].env[?starts_with(name, 'WhatsApp__')].name" --output tsv)
  [[ -z "$whatsapp_settings" ]] || retired_settings=(--remove-env-vars $whatsapp_settings)
fi
api_container=$(az containerapp show --resource-group "$RG" --name "$APP" --query 'properties.template.containers[0].name' --output tsv)
az containerapp update --resource-group "$RG" --name "$APP" --container-name "$api_container" --set-env-vars "${settings[@]}" \
  "${retired_settings[@]}" --output none
if [[ "$MODULES_WHATSAPP_ENABLED" == false ]]; then
  retired_secrets=()
  for name in whatsapp-access-token whatsapp-app-secret whatsapp-verify-token; do
    if has_secret "$name"; then retired_secrets+=("$name"); fi
  done
  if ((${#retired_secrets[@]})); then
    az containerapp secret remove --resource-group "$RG" --name "$APP" --secret-names "${retired_secrets[@]}" --output none
  fi
fi

# Reconcile shared SQL sidecars in one revision, using the current API template after its settings update.
if [[ "$reconcile_external_db_tunnels" == false && ( "$MODULES_EXTERNAL_DATABASES_ENABLED" == false || "$MODULES_MCP_ENABLED" == false ) ]]; then
  managed_filter="name=='sql-mcp'"
  if [[ "$MODULES_EXTERNAL_DATABASES_ENABLED" == false ]]; then
    managed_filter+=" || starts_with(name, 'external-db-tunnel-')"
  fi
  managed_count=$(az containerapp show --resource-group "$RG" --name "$APP" \
    --query "length(properties.template.containers[?$managed_filter])" --output tsv)
  [[ "$managed_count" == 0 ]] || reconcile_external_db_tunnels=true
fi
if [[ "$reconcile_external_db_tunnels" == true ]]; then
  log "Túneles de bases externas y SQL MCP"
  render_sql_sidecars > "$tmp/external-db-template.json"
  if [[ -s "$tmp/external-db-template.json" ]]; then
    az rest --method PATCH --url "$apps_url/$APP?api-version=$CONTAINER_APPS_API" \
      --body "@$tmp/external-db-template.json" --output none
    wait_for_app "$APP"
  fi
fi

log "Identidad de GitHub $DEPLOY_IDENTITY (OIDC, sin contraseña)"
if ! exists az identity show --resource-group "$RG" --name "$DEPLOY_IDENTITY"; then
  az identity create --resource-group "$RG" --name "$DEPLOY_IDENTITY" --location "$LOCATION" --output none
fi
DEPLOY_CLIENT_ID=$(az identity show --resource-group "$RG" --name "$DEPLOY_IDENTITY" --query clientId --output tsv)
DEPLOY_PRINCIPAL=$(az identity show --resource-group "$RG" --name "$DEPLOY_IDENTITY" --query principalId --output tsv)
if ! exists az identity federated-credential show --resource-group "$RG" --identity-name "$DEPLOY_IDENTITY" --name "github-$GITHUB_ENVIRONMENT"; then
  az identity federated-credential create --resource-group "$RG" --identity-name "$DEPLOY_IDENTITY" --name "github-$GITHUB_ENVIRONMENT" \
    --issuer https://token.actions.githubusercontent.com --subject "$GITHUB_OIDC_SUBJECT" \
    --audiences api://AzureADTokenExchange --output none
fi
RG_ID=$(az group show --name "$RG" --query id --output tsv)
az role assignment create --assignee-object-id "$DEPLOY_PRINCIPAL" --assignee-principal-type ServicePrincipal \
  --role Contributor --scope "$RG_ID" --output none
# Sólo dev sube imágenes al registry compartido. Un cliente publica la huella que subió dev y sólo lee el registry: ni
# dev ni otro cliente pueden cambiar lo que corre (AB-369). Reader: la publicación busca el registry por nombre, y un
# cliente tiene Contributor sólo en su grupo.
if [[ "$INSTALLATION" == dev ]]; then registry_role=AcrPush; else registry_role=AcrPull; fi
az role assignment create --assignee-object-id "$DEPLOY_PRINCIPAL" --assignee-principal-type ServicePrincipal \
  --role "$registry_role" --scope "$ACR_ID" --output none
az role assignment create --assignee-object-id "$DEPLOY_PRINCIPAL" --assignee-principal-type ServicePrincipal \
  --role Reader --scope "$ACR_ID" --output none
if [[ "$registry_role" != AcrPush ]]; then
  push_assignments=$(az role assignment list --scope "$ACR_ID" \
    --query "[?principalId=='$DEPLOY_PRINCIPAL' && roleDefinitionName=='AcrPush'].id" --output tsv)
  for assignment in $push_assignments; do
    az role assignment delete --ids "$assignment" --output none
  done
fi

TENANT_ID=$(az account show --query tenantId --output tsv)
github_variables=(
  "AZURE_CLIENT_ID=$DEPLOY_CLIENT_ID"
  "AZURE_TENANT_ID=$TENANT_ID"
  "AZURE_SUBSCRIPTION_ID=$AZURE_SUBSCRIPTION_ID"
  "AZURE_RESOURCE_GROUP=$RG"
  "AZURE_REGISTRY=$ACR"
  "AZURE_CONTAINER_APP=$APP"
  "AZURE_POSTGRES_SERVER=$PG"
)
if [[ -n "${GITHUB_REPOSITORY:-}" ]] && command -v gh >/dev/null; then
  log "Environment $GITHUB_ENVIRONMENT de $GITHUB_REPOSITORY"
  # Dev publica con cada push; un cliente espera la aprobación del titular (el dueño del repositorio).
  if [[ "$GITHUB_ENVIRONMENT" == dev ]]; then reviewers='[]'; else
    reviewers="[{\"type\": \"User\", \"id\": $(gh api user --jq .id)}]"
  fi
  gh api --method PUT "repos/$GITHUB_REPOSITORY/environments/$GITHUB_ENVIRONMENT" --input - >/dev/null <<JSON
{"reviewers": $reviewers, "deployment_branch_policy": {"protected_branches": false, "custom_branch_policies": true}}
JSON
  if ! gh api "repos/$GITHUB_REPOSITORY/environments/$GITHUB_ENVIRONMENT/deployment-branch-policies" --jq '.branch_policies[].name' | grep -qx main; then
    gh api --method POST "repos/$GITHUB_REPOSITORY/environments/$GITHUB_ENVIRONMENT/deployment-branch-policies" -f name=main -f type=branch >/dev/null
  fi
  for variable in "${github_variables[@]}"; do
    gh variable set "${variable%%=*}" --env "$GITHUB_ENVIRONMENT" --body "${variable#*=}" --repo "$GITHUB_REPOSITORY"
  done
fi

# Una alerta avisa, no corta el consumo: la de presupuesto mira el gasto real y el pronosticado del grupo, y la de 5xx,
# los errores de la Api o del ingress (despliegue.md, «Logs, trazas y alertas»).
if [[ -n "${ALERT_EMAIL:-}" ]]; then
  log "Alertas de errores y de presupuesto a $ALERT_EMAIL"
  action_group="ag-arquitecturabase-$INSTALLATION"
  az monitor action-group create --resource-group "$RG" --name "$action_group" --short-name "$(printf %.12s "ab-$INSTALLATION")" \
    --action email titular "$ALERT_EMAIL" --output none
  if ! exists az monitor metrics alert show --resource-group "$RG" --name api-5xx; then
    az monitor metrics alert create --resource-group "$RG" --name api-5xx \
      --scopes "$(az containerapp show --resource-group "$RG" --name "$APP" --query id --output tsv)" \
      --condition "total Requests > 5 where statusCodeCategory includes 5xx" --window-size 5m --evaluation-frequency 1m \
      --action "$action_group" --description "La Api respondió errores 5xx" --output none
  fi
  cat > "$tmp/budget.json" <<JSON
{"properties": {"category": "Cost", "amount": $BUDGET_USD, "timeGrain": "Monthly",
  "timePeriod": {"startDate": "$(date -u +%Y-%m-01T00:00:00Z)"},
  "notifications": {
    "actual80": {"enabled": true, "operator": "GreaterThanOrEqualTo", "threshold": 80, "thresholdType": "Actual", "contactEmails": ["$ALERT_EMAIL"]},
    "forecast100": {"enabled": true, "operator": "GreaterThanOrEqualTo", "threshold": 100, "thresholdType": "Forecasted", "contactEmails": ["$ALERT_EMAIL"]}
  }}}
JSON
  if ! exists az rest --method GET --url "https://management.azure.com$RG_ID/providers/Microsoft.Consumption/budgets/budget-arquitecturabase-$INSTALLATION?api-version=2021-10-01"; then
    az rest --method PUT --url "https://management.azure.com$RG_ID/providers/Microsoft.Consumption/budgets/budget-arquitecturabase-$INSTALLATION?api-version=2021-10-01" \
      --body "@$tmp/budget.json" --output none
  fi
fi

log "Listo"
echo "URL: $ORIGIN"
if [[ -n "$domain_pending" ]]; then
  echo "El dominio $CUSTOM_DOMAIN todavía no se pudo enlazar. Creá estos registros DNS y volvé a correr el script:"
  echo "  CNAME  $CUSTOM_DOMAIN  ->  $FQDN"
  echo "  TXT    asuid.$CUSTOM_DOMAIN  ->  $domain_pending"
fi
echo "Variables del environment $GITHUB_ENVIRONMENT de GitHub:"
printf '  %s\n' "${github_variables[@]}"
if [[ "$GITHUB_ENVIRONMENT" == dev ]]; then
  echo "Después: DEV_DEPLOY_ENABLED=true como variable de repositorio y correr deploy.yml en main."
else
  echo "Después: Actions > «Publicar un paquete probado» > Run workflow, con el environment $GITHUB_ENVIRONMENT, y aprobarlo."
fi
