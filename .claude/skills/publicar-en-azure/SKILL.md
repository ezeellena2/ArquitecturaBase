---
name: publicar-en-azure
description: Publicar ArquitecturaBase en Azure o cambiar algo de una instalación. Usalo cuando el titular pida subir, publicar o desplegar (en dev o en un cliente), dar de alta o de baja un cliente, cambiar una clave, un secreto, el tamaño o el dominio de una instalación, prender WhatsApp o el asistente en Azure, o revisar qué quedó configurado y cuánto cuesta.
---

# Publicar en Azure

La fuente es [`docs/deploy/README.md`](../../../docs/deploy/README.md): leela entera antes de empezar. Tiene cómo está
armado, qué se configura en cada lugar, de qué user-secret sale cada valor, los procedimientos y las trampas. Este skill
agrega sólo cómo hacerlo desde la PC del titular.

## Con el titular

- **Los valores están en sus user-secrets: leelos vos.** No le preguntes dónde está cada clave. Pasalas al script como
  variables de entorno del mismo proceso, sin escribirlas en el chat, en archivos del repositorio ni en la salida.
- **Confirmá antes de lo que cuesta o publica:** crear una instalación nueva (unos USD 35 a 60 por mes), agrandar una, y
  cada push a `main` (publica en dev). La publicación en un cliente la aprueba él en GitHub («Review deployments»).
- **Lo que tipea él:** claves que no están en sus user-secrets (la de OpenAI va en la pantalla de cada instalación; una
  clave nueva de Google o el token de la cuenta del soporte, con un `Read-Host -AsSecureString` que le das en un bloque
  de PowerShell), contraseñas y códigos por SMS. Vos nunca escribís una clave ni una contraseña en una página.
- **Su Chrome:** las consolas (Azure, Google Cloud, Meta, GitHub) y la app se manejan con Claude in Chrome, en su perfil
  de Gmail, nunca en el de un cliente. Si hay varios navegadores conectados, mirá sus pestañas antes de actuar.

## Herramientas en esta PC

- Azure CLI está en `C:\Program Files\Microsoft SDKs\Azure\CLI2\wbin`. En Git Bash:
  `export PATH="/c/Program Files/Microsoft SDKs/Azure/CLI2/wbin:$PATH"`. Desde PowerShell, `& $az` con la ruta de
  `az.cmd`. Un `--query` de JMESPath con corchetes se rompe al pasar por `az.cmd`: pedí `-o json` y filtrá con
  `ConvertFrom-Json`.
- `gh` está autenticado con su cuenta; `az login` ya está hecho (si vence, lo hace él en su navegador).
- El script tarda 15 a 20 minutos y una corrida de `deploy.yml` 20 a 30: corrélos en segundo plano.

## Correr provision-azure.sh con sus user-secrets

Desde la raíz del repo, en Bash. Lee los user-secrets, arma las variables y el archivo de perfiles en el scratchpad, y
los borra al terminar. Agregá las variables propias de la instalación (`INSTALLATION`, `CUSTOM_DOMAIN`,
`EMAIL_DAILY_LIMIT`, `SEED_ADMIN_EMAIL` si el administrador no es el titular, y para dev `PG` y `ACA_ENV`). `INSTALLATION` es el
nombre corto del cliente, de 2 a 12 minúsculas y dígitos (por ejemplo `acme`): de ahí salen los nombres de los recursos y
el environment `prod-<cliente>`, que se ve en el repo público. El nombre que ve la gente se carga en Apariencia.

Las credenciales de Meta, Jira y correo son propias de cada instalación (AB-370). Las de dev están en la raíz de sus
user-secrets, las mismas que usa la PC. Las de un cliente están bajo `Instalaciones:<instalación>:`, junto con sus datos no
secretos: los ids de Meta, la cuenta y el proyecto de Jira, y el servidor y el puerto del correo. El bloque toma las de la
instalación que se corre, nunca las de otra, y el script frena si alguna ya está cargada en otra instalación.

```bash
export PATH="/c/Program Files/Microsoft SDKs/Azure/CLI2/wbin:$PATH"
S="<scratchpad>"; I=<instalación>
dotnet user-secrets list --json --project src/ArquitecturaBase.Api > "$S/us.json"
python -I - "$S/us.json" "$S/extra-settings.txt" "$S/env.sh" "$I" <<'PY'
import sys, json, shlex
raw = open(sys.argv[1], encoding="utf-8").read()
d = json.loads(raw[raw.index("{"): raw.rindex("}") + 1])
own = "" if sys.argv[4] == "dev" else f"Instalaciones:{sys.argv[4]}:"
extra = [k.replace(":", "__") + "=" + v for k, v in sorted(d.items()) if k.startswith("ArtificialIntelligence:Assistant:")]
extra += [f"Email__Smtp__{n}={d[own + 'Email:Smtp:' + n]}" for n in ("Host", "Port") if d.get(own + "Email:Smtp:" + n)]
with open(sys.argv[2], "w", encoding="utf-8", newline="\n") as f:
    f.writelines(line + "\n" for line in extra)
shared = {"SEED_ADMIN_EMAIL": "Seed:AdminEmail", "ALERT_EMAIL": "Seed:AdminEmail",
          "GOOGLE_CLIENT_ID": "Authentication:Google:ClientId", "GOOGLE_CLIENT_SECRET": "Authentication:Google:ClientSecret",
          "GOOGLE_PLACES_API_KEY": "ArtificialIntelligence:GooglePlaces:ApiKey"}
mine = {"SMTP_USERNAME": "Email:Smtp:UserName", "SMTP_PASSWORD": "Email:Smtp:Password",
        "SMTP_FROM_ADDRESS": "Email:Smtp:FromAddress", "WHATSAPP_PHONE_NUMBER_ID": "WhatsApp:PhoneNumberId",
        "WHATSAPP_ACCESS_TOKEN": "WhatsApp:AccessToken", "WHATSAPP_APP_SECRET": "WhatsApp:AppSecret",
        "WHATSAPP_VERIFY_TOKEN": "WhatsApp:VerifyToken", "WHATSAPP_WABA_ID": "WhatsApp:WabaId",
        "WHATSAPP_DISPLAY_PHONE_NUMBER": "WhatsApp:DisplayPhoneNumber", "WHATSAPP_META_APP_ID": "WhatsApp:MetaAppId",
        "WHATSAPP_SEND_ARGENTINE_MOBILES_WITHOUT_NINE": "WhatsApp:SendArgentineMobilesWithoutNine",
        "HELPDESK_JIRA_BASE_URL": "Helpdesk:Jira:BaseUrl", "HELPDESK_JIRA_PROJECT_KEY": "Helpdesk:Jira:ProjectKey",
        "HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID": "Helpdesk:Jira:ProblemIssueTypeId",
        "HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID": "Helpdesk:Jira:ImprovementIssueTypeId",
        "HELPDESK_JIRA_ACCOUNT_EMAIL": "Helpdesk:Jira:AccountEmail", "HELPDESK_JIRA_API_TOKEN": "Helpdesk:Jira:ApiToken"}
with open(sys.argv[3], "w", encoding="utf-8", newline="\n") as f:
    for env, key in [(e, k) for e, k in shared.items()] + [(e, own + k) for e, k in mine.items()]:
        if d.get(key):
            f.write(f"export {env}={shlex.quote(d[key])}\n")
PY
rm -f "$S/us.json"; source "$S/env.sh"; rm -f "$S/env.sh"
INSTALLATION=$I LOCATION=centralus EXTRA_SETTINGS_FILE="$S/extra-settings.txt" \
AZURE_SUBSCRIPTION_ID=59608b9d-bdb8-466a-a5a3-149fe20a8e2b GITHUB_REPOSITORY=ezeellena2/ArquitecturaBase \
bash docs/deploy/provision-azure.sh 2>&1 | tr '\r' '\n' | grep -v "Running \.\.\|^WARNING\|^$"
rm -f "$S/extra-settings.txt"
```

WhatsApp: cada instalación con WhatsApp tiene su app de Meta. La raíz tiene la de dev, con el número de prueba. Un cliente
lleva siempre su número y su app, nunca ésos.

Soporte (los pedidos al Jira del titular): cada instalación tiene su cuenta de servicio en `SOP`, con su token. En dev, la
dirección y el proyecto no están en la raíz, porque la PC no manda a Jira: sumá a la línea del script
`HELPDESK_JIRA_BASE_URL=https://api.atlassian.com/ex/jira/0caac051-09ee-4d6e-a737-964299043c05 HELPDESK_JIRA_PROJECT_KEY=SOP
HELPDESK_JIRA_PROBLEM_ISSUE_TYPE_ID=10016 HELPDESK_JIRA_IMPROVEMENT_ISSUE_TYPE_ID=10014`. La dirección es la del gateway
de Atlassian, con el cloudId del sitio: el token de una cuenta de servicio no entra por la del sitio (responde 401). La
etiqueta `cliente-<instalación>` la pone el script.

Antes de publicar la fase 3 de Soporte (el video del pedido) en una instalación que ya existe, corré el script en ella:
el rol «Storage Blob Delegator» y el CORS de la subida de videos sólo los pone el script
([despliegue](../../../docs/guides/despliegue.md)). Como toda corrida, con su sí.

Cada instalación tiene su cuenta de servicio en Jira: dev, `PedidosDeSoporte`, y cada cliente, la suya. Cada token vence
al año. Para renovarlo, en su Chrome: Administración de Atlassian, en la organización `ezequielellena0003` (la que tiene
Jira; la otra organización no lo tiene) › Directorio › Cuentas de servicio › la cuenta › Crear credenciales › Token de
API, con un año y sólo `read:jira-work` y `write:jira-work`. Vos lo armás hasta «Crear»; él toca «Crear» y «Copiar» y lo
guarda con este bloque, con la clave de la instalación: `Helpdesk:Jira:ApiToken` para dev y
`Instalaciones:<instalación>:Helpdesk:Jira:ApiToken` para un cliente. Después volvé a correr el script en esa instalación.
Una cuenta nueva necesita, además, los cinco permisos de `PedidosDeSoporte` en el esquema de `SOP`: navegar, crear,
desplazar, comentar y adjuntar. Para probar un token, `GET …/rest/api/3/mypermissions?projectKey=SOP`: `/myself` responde
401 porque el token no tiene `read:me`.

```powershell
$clave = 'Instalaciones:<instalación>:Helpdesk:Jira:ApiToken'; $token = Read-Host -AsSecureString "Token (no se ve al pegarlo)"; @{ $clave = ([Net.NetworkCredential]::new('', $token).Password).Trim() } | ConvertTo-Json | dotnet user-secrets set --project "$HOME\source\repos\ArquitecturaBase\src\ArquitecturaBase.Api"
```

## Después de crear o publicar

1. Comprobar con los pasos de «Comprobar» del README: revisión sana, `/health`, ingreso en su Chrome.
2. En la pantalla de la instalación: él pega la clave de OpenAI; vos elegís `gpt-6.1-sol`, marcás «Disponible»,
   «Probar conexión» y «Guardar». La información del negocio la podés cargar vos con lo que él te pase o con su sitio.
3. Lo de la instalación de un cliente (a qué empresa corresponde, su número, sus identificadores y sus cambios) va sólo a
   la memoria `produccion-por-cliente`, nunca al repo, que es público. Lo de dev va a las notas de
   [Azure dev](../../../docs/deploy/azure-dev.md). Commit en español; el push, sólo con su sí.
