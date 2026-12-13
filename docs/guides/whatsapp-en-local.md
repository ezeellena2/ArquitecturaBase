# WhatsApp en local

## Probar acceso y atención separados — 2026-10-02

La prueba con teléfono real se hace con su titular y no se acredita por los tests simulados.
Coordiná el reinicio y la migración `SeparateWhatsAppAccessAndBusiness`; no cierres una instancia ajena.
En Development las migraciones se aplican al iniciar; en producción, bundle antes de imagen.

1. Mandá «Hola» desde un número con cuenta y otro sin cuenta. Deben aparecer una sola vez en
   `/whatsapp/chat`, en Manual, sin respuesta de acceso, alta, vínculo ni confirmación del teléfono.
2. Con permisos de lectura y respuesta, contestá desde el chat. Comprobá cola, aceptación y
   los receipts reales de entrega/lectura, sin interpretar un estado incierto como entregado.
3. Dejando el chat en Manual, abrí `/login`, elegí WhatsApp, pedí el código y verificalo en la web.
   El historial debe mostrar un evento de acceso con hora/estado, sin el código o URL secreta.
4. Probá `/registro` según la política de registro, y verificar/vincular/desvincular desde Mi perfil.
5. Invitá desde Usuarios con consentimiento. La plantilla manda el payload del botón con el idioma de la
   cuenta (`WANT_TO_ENTER:es` o `WANT_TO_ENTER:en`). Tocá «Quiero entrar»: debe orientar a `/login`, en ese
   idioma; pedí y verificá el código.
   Un botón histórico CREATE_ACCOUNT solo debe orientar a `/registro`.
6. Revisá lecturas por dos operadores, un borrador al cambiar de chat y la consulta de un
   envío incierto antes de repetir el mismo requestId. Anotá el resultado real en una línea.
7. Si levantaste una instancia propia con Aspire, terminá con `aspire stop`.

Cómo probar el acceso y la atención por WhatsApp en tu máquina: la configuración, los secretos, el túnel para recibir los webhooks de Meta y las plantillas. Las reglas del área (procesamiento de mensajes, historial y configuración completa con sus valores por defecto) están en [`docs/features/whatsapp.md`](../features/whatsapp.md); lo que pide WhatsApp en producción, en la [guía de despliegue](despliegue.md#configuración-obligatoria-en-production). Sin `WhatsApp:PhoneNumberId`, WhatsApp queda apagado y el resto del proyecto se levanta igual: nada de esto hace falta para `aspire run`.

La instalación local usa la app de Meta `4601782356805744` y su número de prueba: envía los códigos solicitados desde la web y recibe los mensajes para atención manual. Los botones de acceso reconocidos orientan al login o registro públicos. El repo trae WhatsApp apagado y sin los datos de una instalación: el número, la cuenta y los secretos van en los user-secrets de la Api, y nunca en el chat ni en un archivo versionado.

## MCP de Meta en Codex

El repositorio registra el servidor oficial [WhatsApp Business Tools MCP](https://developers.facebook.com/documentation/mcp/whatsapp-business-tools-mcp) en [`.codex/config.toml`](../../.codex/config.toml). Es una conexión remota para configurar y probar activos de Meta; no instala paquetes ni participa en la ejecución de la Api.

Para usarlo, abrí este proyecto como confiable en Codex, reiniciá Codex para cargar la configuración y, en **Settings → MCP servers → WhatsApp Business Tools**, elegí **Authenticate**. Iniciá sesión con una cuenta de Meta que administre el negocio y la app de WhatsApp correspondiente. Después, pedile al agente que liste los negocios disponibles antes de modificar números, plantillas o webhooks. La autorización OAuth queda en tu sesión local; el repositorio solo contiene la URL pública del servidor. Los secretos que necesita la Api siguen en user-secrets como se explica abajo. Meta habilita este MCP gradualmente: si aparece **Not yet available for your account**, la configuración queda preparada y hay que esperar a que Meta habilite esa cuenta.

## Qué va en `appsettings` y qué en user-secrets

**El repo trae los valores por defecto; lo de cada instalación, sea secreto o no, va en user-secrets.** Así la plantilla viene con WhatsApp apagado y no lleva el número de nadie cuando se copia para otro negocio. Toda la configuración de WhatsApp cuelga de la sección `WhatsApp` y se lee **al arrancar**, así que después de cambiar cualquier valor —el token incluido— hay que reiniciar la Api.

| Clave | Dónde | Valor en local | Qué es |
|---|---|---|---|
| `WhatsApp:PhoneNumberId` | user-secrets | — | **El interruptor.** Es el id del número de la Graph API, no el número. Sin él, WhatsApp queda apagado y la app arranca igual; con él y sin token, la Api **no** arranca |
| `WhatsApp:AccessToken` | user-secrets | — | el token del usuario del sistema |
| `WhatsApp:WabaId` | user-secrets en esta instalación | — | cuenta de la misma conexión para publicar Flows; se guarda después de comprobar que contiene PhoneNumberId |
| `WhatsApp:AppSecret` | user-secrets | — | con lo que Meta firma cada webhook |
| `WhatsApp:VerifyToken` | user-secrets | — | la palabra de verificación del webhook |
| `WhatsApp:DisplayPhoneNumber` | user-secrets | — | el WhatsApp del negocio, solo dígitos, para el botón que abre el chat desde Mi perfil |
| `WhatsApp:SendArgentineMobilesWithoutNine` | user-secrets en esta instalación | `true` | **solo para el número de prueba**: su lista de destinatarios guarda los celulares argentinos sin el 9 y rechaza `+549…` con el error 131030. En producción va apagada; el número se sigue guardando con el 9 |

Las que no son secretas se cargan desde la raíz del repo, una por comando, por ejemplo `dotnet user-secrets set "WhatsApp:PhoneNumberId" "<id del número>" --project src/ArquitecturaBase.Api`; los secretos, sin que se vean, como en la sección siguiente.

El resto de las claves (la versión de la Graph API, los nombres de las plantillas, los países, el tope diario, la retención, la cola, los reintentos, el procesador y el rate limit del webhook) no hace falta tocarlas para probar en local: sus valores por defecto y para qué sirve cada una están en [`whatsapp.md`, "Configuración"](../features/whatsapp.md#configuración).

Los user-secrets de esta instalación guardan además `WhatsApp:BusinessAccountId` como anotación histórica del panel; ningún componente lee esa clave. Flows usa explícitamente `WhatsApp:WabaId` de la misma conexión. Antes de guardarlo, consultá `GET /{WABA_ID}/phone_numbers?fields=id` con el token existente en el header Authorization y la versión Graph configurada; recorré los cursores si hay más páginas y compará el ID con PhoneNumberId. No confundir el ID del negocio o de la app con el WABA. El worker vuelve a verificar pertenencia antes de cada efecto externo; falta de configuración o verificación bloquea publicación.

El 2026-10-10 se identificó el WABA en el Administrador de WhatsApp y se agregó `WhatsApp:WabaId` a los user-secrets de la API. El 2026-10-11 se volvió a comprobar por Graph v25.0, con una consulta paginada de sólo lectura, que contiene el `PhoneNumberId` configurado. El worker vuelve a verificar esa pertenencia antes de cada efecto externo de publicación. Estas consultas no crean, cargan ni publican Flows y no acreditan por sí solas el piloto real.

**`Authentication:Issuer` es obligatorio con el webhook prendido.** Es el origen público de la web (en local, `https://localhost:5173/`), y de él salen los botones públicos de orientación de acceso y el botón del correo de invitación. Ya está en `appsettings.Development.json`; si falta, la Api no arranca. Fuera de Development y Testing es obligatorio siempre, y tiene que apuntar al origen del despliegue, no a `localhost`.

## Los tres secretos, y de dónde salen

| Clave | Qué es | De dónde sale |
|---|---|---|
| `WhatsApp:AccessToken` | el token del usuario del sistema, para mandar mensajes | [Configuración del negocio](https://business.facebook.com/latest/settings) › Usuarios del sistema, con `whatsapp_business_messaging` y `whatsapp_business_management` |
| `WhatsApp:AppSecret` | el secreto de la app, con el que Meta firma cada webhook | [Configuración › Básica](https://developers.facebook.com/apps/4601782356805744/settings/basic/) de la app |
| `WhatsApp:VerifyToken` | la palabra de verificación del webhook | la inventás vos, larga y al azar (solo letras y números, por ejemplo de un generador de contraseñas), y cargás la misma en Meta |

**El webhook se prende solo con `AppSecret` y `VerifyToken` juntos.** Sin ninguno, queda apagado: la Api arranca con un Warning que nombra las dos claves y el envío funciona igual. Con uno solo, la Api no arranca. Se leen al iniciar: después de cargarlos, reiniciá la Api.

Se cargan desde la raíz del repo, en PowerShell (sirve igual en Windows PowerShell 5.1 y en PowerShell 7). El valor se escribe sin que se vea. Con el SDK de .NET 10, `dotnet user-secrets set` solo nombra la clave al guardar, pero versiones viejas repetían también el valor, así que su salida va a `Out-Null` por las dudas. Eso se come la línea que confirma el guardado (los errores se siguen viendo): para confirmarlo está el comando que lista las claves, más abajo. No uses `-MaskInput`: en 5.1 no existe y el valor queda a la vista.

```powershell
$s = Read-Host "WhatsApp:AccessToken" -AsSecureString
dotnet user-secrets set "WhatsApp:AccessToken" (New-Object System.Net.NetworkCredential('', $s)).Password --project src/ArquitecturaBase.Api | Out-Null
Remove-Variable s
```

```powershell
$s = Read-Host "WhatsApp:AppSecret" -AsSecureString
dotnet user-secrets set "WhatsApp:AppSecret" (New-Object System.Net.NetworkCredential('', $s)).Password --project src/ArquitecturaBase.Api | Out-Null
Remove-Variable s
```

```powershell
$s = Read-Host "WhatsApp:VerifyToken" -AsSecureString
dotnet user-secrets set "WhatsApp:VerifyToken" (New-Object System.Net.NetworkCredential('', $s)).Password --project src/ArquitecturaBase.Api | Out-Null
Remove-Variable s
```

Para confirmar qué claves quedaron cargadas, sin mostrar los valores:

```powershell
(dotnet user-secrets list --project src/ArquitecturaBase.Api) -replace ' = .*', ''
```

## El túnel, para recibir los webhooks

**El webhook de la app (el del paso 4) apunta a Azure dev** ([Azure dev](../deploy/azure-dev.md#comprobaciones-todavía-externas)).
Meta busca primero el webhook propio del número y, si no tiene, usa el de la app
([webhook overrides](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/override)). Al
2026-12-12, Azure dev usa el mismo número de prueba (+1 555 163 2662, el `PhoneNumberId` de estos user-secrets) y el número
no tiene webhook propio: lo que le escriben llega a Azure dev, no a la PC. Para recibirlo en la PC hay que ponerle un
**webhook propio** con la URL del túnel. Mientras lo tenga, Azure dev no recibe nada de ese número, así que al terminar se
vacía. El del número no se ve en el panel; se lee y se cambia por la Graph API, con el token de la app:

```bash
curl -H "Authorization: Bearer <token>" "https://graph.facebook.com/v25.0/<PhoneNumberId>?fields=webhook_configuration"
curl -X POST -H "Authorization: Bearer <token>" -H "Content-Type: application/json" "https://graph.facebook.com/v25.0/<PhoneNumberId>" \
  -d '{"webhook_configuration":{"override_callback_uri":"https://<túnel>/webhooks/whatsapp","verify_token":"<WhatsApp:VerifyToken>"}}'
```

Meta verifica la URL al guardarla, así que el túnel tiene que estar prendido; con `override_callback_uri` vacío el número
vuelve a usar el de la app. El número de prueba sólo le escribe a hasta 5 destinatarios registrados en el paso 1 de la app.

Con el túnel, la zona «Conexión» de Configuración › WhatsApp marca el webhook: compara la URL de Meta con
`Authentication:Issuer` (`https://localhost:5173/`) más `webhooks/whatsapp`, y Meta entrega en el túnel. En local es lo
esperado; en una instalación, esa marca quiere decir que los mensajes llegan a otra.

Meta le pega al webhook desde internet y exige HTTPS con un certificado válido: el de desarrollo de `localhost` no le sirve. Por eso el AppHost puede levantar un [dev tunnel](https://aspire.dev/integrations/devtools/dev-tunnels/) de Microsoft. **Viene apagado**, así `aspire run` no le pide la CLI a quien no la usa.

1. **Una sola vez:** instalá la CLI con `winget install Microsoft.devtunnel`, abrí una terminal nueva (para que tome el `PATH`) e iniciá sesión con `devtunnel user login`. La sesión dura unos días: si el túnel no arranca, `devtunnel user show` dice si venció, y se renueva con el mismo `devtunnel user login`.
2. **Prendé el túnel** en los user-secrets del AppHost. Este valor no es secreto: va ahí para que cada uno lo prenda en su máquina sin tocar el repo.

   ```powershell
   dotnet user-secrets set "DevTunnel:Enabled" "true" --project src/ArquitecturaBase.AppHost
   ```

3. **`aspire run`.** En el dashboard aparece el recurso `tunnel` y, debajo, `tunnel-api-https`. La URL de este último es la dirección pública de la Api, del estilo `https://tunnel-xxxxxxxx-7180.brs.devtunnels.ms`. El enlace "Inspect" es el inspector del túnel y no se carga en Meta. En esta máquina la URL es siempre la misma, porque la región es fija y el id sale de la ruta del AppHost, y queda reservada 30 días aunque no se use. El id no está escrito en el repo porque forma parte de la dirección pública: es único entre todos los usuarios de Dev Tunnels y uno fijo sería fácil de adivinar. Si hace falta uno a mano (de 3 a 60 caracteres, minúsculas, números y guiones), va en `DevTunnel:TunnelId`, en los user-secrets del AppHost.
4. **En Meta**, en [Paso 2. Configuración de producción](https://developers.facebook.com/apps/4601782356805744/use_cases/customize/wa-configurations-v2/?use_case_enum=WHATSAPP_BUSINESS_MESSAGING) › Configurar webhooks:
   - la URL de devolución de llamada es `https://<la-url-del-túnel>/webhooks/whatsapp`;
   - la palabra de verificación es la misma de `WhatsApp:VerifyToken`;
   - tocá **Verificar y guardar** (Meta hace un GET y la Api le responde el `challenge`);
   - suscribí el campo `messages`.

   Como la URL no cambia, esto se hace una sola vez. No prendas **Meta Business Agent** (WhatsApp Manager) en este número:
   con él, lo que escribe la persona llega por el campo `standby`, que la Api no lee (`WhatsAppWebhookReader` sólo lee
   `messages`), y ni el chat ni el asistente lo ven.
5. **Al terminar, `aspire stop`.** El túnel expone solo el endpoint `https` de la Api (ni el front, ni Postgres), con acceso anónimo en ese puerto porque Meta no inicia sesión. Pero mientras está prendido **la Api entera queda en internet**, no solo el webhook: se prende para probar y se apaga al terminar.

   Con la Api apagada, la dirección del túnel sigue reservada y el servidor de Dev Tunnels responde **`200` con el cuerpo vacío**: a la Api no llega nada, pero Meta da el evento por entregado y no lo reintenta. Lo que se le escriba al WhatsApp mientras la Api está apagada se pierde.

Si instalaste la CLI con Visual Studio o una terminal ya abiertos, reinicialos antes de `aspire run`: el AppHost busca `devtunnel` en el `PATH` que tenían al abrirse.

Para que `aspire run` deje de levantar el túnel: `dotnet user-secrets remove "DevTunnel:Enabled" --project src/ArquitecturaBase.AppHost`.

## Las plantillas de Meta

Para escribir fuera de la ventana de 24 horas hace falta una plantilla aprobada. Se administran en [Administrador de WhatsApp](https://business.facebook.com/wa/manage/home/) › Plantillas, dentro de la cuenta de WhatsApp de cada instalación. Las dos de acceso existen en `es` y `en` (el panel las muestra como "Spanish" y "English") y se eligen por la cultura del perfil.

| Nombre | Categoría | Qué manda |
|---|---|---|
| `codigo_ingreso` | Autenticación | el código de 6 dígitos, con el aviso de seguridad, "Este código caduca en 10 minutos" y el botón "Copiar código". El código va **dos veces** en el JSON (cuerpo y botón `url`), como pide la doc de Meta |
| `invitacion_acceso` | **Marketing** | la invitación de un administrador, con el nombre de la persona y el del sistema, y el botón de respuesta rápida "Quiero entrar" |

**`invitacion_acceso` es Marketing a propósito.** Se intentó como Utilidad y Meta no la aceptó: Utilidad pide un mensaje que la persona haya pedido, y una invitación que manda un administrador no lo es. Dos consecuencias: cada invitación cuesta más, y Meta limita cuántos mensajes de marketing recibe cada persona, así que **una invitación puede no llegar**. El respaldo es reenviarla o invitar por correo.

La cuenta de prueba no necesita medio de pago para mandar plantillas. Al pasar a un número real se crea una cuenta de WhatsApp nueva, así que **las plantillas se cargan de nuevo ahí**.

### Plantillas del chat de atención

1. Elegí la cuenta que corresponde a `WhatsApp:WabaId` y contiene `WhatsApp:PhoneNumberId`. El token de la instalación necesita `whatsapp_business_management` para leer las plantillas y `whatsapp_business_messaging` para enviarlas. Configurá el webhook de `messages` para recibir el toque de **Continuar** y las respuestas de los formularios.
2. **Retomar conversación.** Creá `retomar_conversacion` en el idioma «Spanish» (`es`; «Spanish (ARG)» es `es_AR`), con un cuerpo fijo y un solo botón de respuesta rápida **Continuar**. Por ejemplo, «Hola. Te escribimos para dar seguimiento a tu consulta. Si querés continuar por acá, tocá Continuar». Si la instalación usa otro nombre o idioma, configurá `WhatsApp:Templates:Resume` y `WhatsApp:Templates:ResumeLanguage` y reiniciá la Api.
3. **Enviar un formulario desde un chat con la ventana cerrada.** Cada versión publicada tiene un Flow por idioma, con el nombre «formulario · vN · idioma · …». Para cada uno, creá `form_<id de Meta del Flow>` en el idioma de ese Flow: «Spanish» (`es`) o «English» (`en`), sin variante regional. Usá un cuerpo fijo y un único botón **Flow** hacia ese Flow, con acción `navigate` y primera pantalla `FORM`, que es la primera de todo Flow que compila la app. Una publicación nueva crea Flows nuevos, y la plantilla de cada uno necesita su propia aprobación. Los formularios que piden ubicación antes de abrirse no usan plantilla: siguen el envío dentro de la ventana.
4. Para ambas plantillas usá un cuerpo sin variables, un solo botón con título de hasta 20 caracteres y ninguna cabecera ni pie. Elegí la categoría que corresponda al propósito e iniciá la revisión en Meta. Una vez aprobada, el operador ve el texto real en el chat y confirma que el contacto autorizó el envío. [Política de mensajería de WhatsApp](https://whatsappbusiness.com/policy/)

Probalo con un número interno que tenga la ventana cerrada. **Retomar conversación** debe entregar la plantilla y mantener deshabilitado el texto libre hasta que el contacto toque **Continuar** o escriba. Para el formulario, verificá en el teléfono que el botón abra la versión elegida y que la respuesta quede en el mismo chat. La aprobación y los mensajes del piloto corresponden a la cuenta configurada en ese ambiente. La lista completa del piloto y de cada instalación está en el [plan de habilitación](../plans/2026-10-01-bandeja-whatsapp.md#habilitación-por-instalación).
