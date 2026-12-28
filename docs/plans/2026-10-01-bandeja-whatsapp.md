# WhatsApp después del chat: entregas pendientes

Estado: **propuesta** (Contactos, Plantillas, Conexión, el desvío del listado e instalaciones independientes). Contactos y
redactar plantillas desde la app quedan en espera, porque nadie los pidió (AB-53, cerrado el 2026-12-26). Los
[arreglos de la revisión de arquitectura](#arreglos-de-la-revisión-de-arquitectura) están programados y cubiertos por la
corrida completa del 2026-11-17; lo que queda de ellos está [al final de esa sección](#lo-que-queda-de-los-arreglos)
(barrido del 2026-11-18). Alcance compartido: `ArquitecturaBase` y `../ArquitecturaBaseFront`.

El chat de atención, sus permisos y la separación entre acceso y atención están implementados:
las reglas están en [WhatsApp](../features/whatsapp.md#chat-de-atención--2026-10-02) y en el
[ADR 0011](../decisions/0011-separacion-acceso-y-atencion-whatsapp.md). La IA asistida es el borrador
del operador de los [casos del asistente](../features/whatsapp.md#casos-del-asistente--2026-11-11) (AS4). Este plan
conserva solo lo que todavía no existe en el código. El inventario original se recupera desde Git
([procedencia](../history/README.md)).

## Condiciones comunes

- Una instalación atiende un negocio, con su administrador, datos, número de WhatsApp y conexión
  de IA. No hay multitenancy, Embedded Signup, superadministración ni claves por operador.
- Cada pantalla nueva arranca de su tablero elegido. Las maquetas de `design-lab/whatsapp-chat`
  (`?screen=contactos`, `plantillas`, `conexion`) son evidencia para discutir, no contrato
  ([ronda final](../../../ArquitecturaBaseFront/docs/design/whatsapp-chat-propuesta.md#ronda-final-para-revisar-2026-10-02)).
- Cada permiso nuevo va en `WhatsAppPermissions` y se compone con `IPermissionCatalogSource`
  ([ADR 0010](../decisions/0010-catalogo-de-permisos-extensible.md), [permiso nuevo](../guides/permiso-nuevo.md)).
- Todo vive en `Modules/WhatsApp` de cada capa; el núcleo no lo nombra y se puede quitar.

## Contactos

Propuesta, sin implementar. Listado **de solo lectura** de los contactos que llegaron por el
webhook: búsqueda, filtro por cuenta vinculada con conteos, ficha y «Abrir chat».

- No crea contactos ni cambia vínculos: vincular y soltar siguen en perfil y administración
  (`PhoneNumberLinker`, `WhatsAppContactLinker`).
- Permiso propuesto `whatsapp.contacts.read`, separado de atender un chat. Los datos de la cuenta
  vinculada se proyectan solo con `users.read`.
- Rutas propuestas: `GET /api/whatsapp/contacts` (paginado con `PagedRequest`, `ApplySort` y
  conteos por opción) y `GET /api/whatsapp/contacts/{id}`. En el front, listado con
  `usePagination`/`useFilters`.
- Cierre: tablero elegido, rutas en el inventario y en OpenAPI con sus 401/403, integración con
  Docker y front es/en a 1440/390/320 px.

## Plantillas de Meta

Propuesta, sin implementar. Redactar, mandar a revisión y consultar el estado desde la aplicación.

- Graph API crea con `POST /{WABA_ID}/message_templates`; también lista, edita y elimina. Crear
  deja la plantilla en revisión (PENDING): no la aprueba ni la envía. Referencias:
  [colección de Meta](https://www.postman.com/meta/whatsapp-business-platform/folder/lczy75a/templates).
- Usa `WabaId` y `AccessToken` de la conexión actual (hoy `WabaId` existe solo para Flows), nunca
  la clave del LLM ni el id del contacto. Un timeout al crear se consulta antes de reintentar: es
  un efecto externo ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
- Persistencia local solo si hacen falta borradores o sincronización; la aprobación es de Meta.
- Distinguí plantillas aprobadas, respuestas rápidas internas y texto sugerido por IA.
- Casos iniciales: `codigo_ingreso` e `invitacion_acceso` si la instalación las necesita, y las de
  atención que use el negocio; contenido y categoría se confirman con Meta.
- Gestionar plantillas no habilita campañas masivas. Mandar una plantilla desde el chat, fuera de
  la ventana de 24 horas, es otro recorrido con su autorización; hoy el chat solo avisa que la
  ventana se cerró.
- Permiso propuesto `whatsapp.templates.manage`. Cierre: tablero, contratos y cliente de gestión
  con Meta simulado, y prueba controlada en la cuenta real registrando qué estados se vieron.

### Retomar una conversación y enviar un formulario con plantilla

La app ya consume las plantillas aprobadas de ingreso e invitación. Los formularios publicados como Flows son otro recurso de Meta. La creación y aprobación de plantillas de atención se hace en WhatsApp Manager. El chat muestra el texto y el botón que Meta aprobó.

- Retomar desde el chat exige Atención manual, permiso de envío, un destino válido, la ventana vencida y confirmación del consentimiento del contacto. La revisión del texto aprobado viaja al encolar y se comprueba de nuevo antes de enviar, con el mismo historial y cola durable. Un mensaje entrante de la persona, incluido el toque de respuesta rápida «Continuar», vuelve a habilitar la escritura. La entrega de la plantilla por sí sola conserva la ventana cerrada.
- El envío directo por plantilla exige un Flow publicado, un botón Meta vinculado al ID, idioma y pantalla inicial de la versión seleccionada, y una cuenta vinculada activa con acceso al formulario. Se conservan la sesión sellada y su token, los catálogos y la captura de la respuesta. Un formulario que pide ubicación antes del Flow requiere el recorrido con la ventana abierta.
- La disponibilidad se decide con la cuenta aprobada de cada instalación. El seguimiento usa `WhatsApp:Templates:Resume` y `ResumeLanguage`, con `retomar_conversacion` y `es` como valores iniciales. Para cada Flow se busca `form_<ID de Flow>` en el idioma correspondiente. [Configurar y solicitar aprobación en Meta](../guides/whatsapp-en-local.md).

#### Habilitación por instalación

Plan operativo del 2026-12-12, revisado contra el código, la documentación de Meta y el estado real de cada instalación; se sigue en [AB-322](https://ezequielellena0003.atlassian.net/browse/AB-322). Este plan sólo ordena el trabajo: publicar, cargar plantillas en Meta y mandar mensajes se hace al ejecutarlo, cada paso con el sí del titular. El repo es público, así que acá no van los nombres de las empresas ni sus IDs de Meta ni sus números. Las instalaciones se nombran por su papel («cliente con WhatsApp», «cliente sin WhatsApp»), y cuál es cuál está en AB-322. Los datos de cada una están en los user-secrets, en las variables de cada Container App y en el Administrador de WhatsApp.

##### Antes de publicar

Había dos tests de este cambio que fallaban en suites que corre `deploy.yml`, así que la corrida de dev no armaba el paquete. Quedaron arreglados el 2026-12-12 y entraron junto con el cambio ([AB-324](https://ezequielellena0003.atlassian.net/browse/AB-324)).

1. **Back.** `ResumeWhatsAppChatRequestValidator` declaraba sus reglas sin texto del proyecto, y por eso fallaba `ValidationMessageTests`. Ahora usa `Required()` y los textos del módulo. Los tres textos de plantillas pasaron de los recursos del núcleo a `Modules/WhatsApp/Resources/TemplateValidation` (`WhatsAppTemplateValidationMessages`), y se sumó uno para el consentimiento. Lo cubre `ResumeWhatsAppChatRequestValidatorTests`.
2. **Front.** Cuando un envío quedaba incierto, el botón de respuesta del chat cambiaba de componente. React desmontaba el botón que tenía el foco, y `sonner` fallaba al querer devolvérselo. Ahora las tres variantes del botón van dentro de un solo `DisabledReason`, así React conserva el nodo y el foco. Lo cubre el test «keeps the focus on the reply button when a send becomes uncertain».

La verificación del arreglo se hizo sobre una copia del HEAD de ese momento más este cambio. Ese HEAD era `ac75c71c`, el commit de IA antes de rebasarse; hoy es `ed95c655`.
- **Back:** build sin advertencias; `Domain.UnitTests` y `Application.UnitTests` enteros en verde; integración de `WhatsAppChatTests`, `WhatsAppFormSendingTests` y `WhatsAppChatTemplatesTests`, 122 de 122.
- **`ArchitectureTests`:** 276 de 277. Falló `InstructionChainSizeTests` por la cadena de instrucciones de IA, que no es de este cambio; la sesión de IA la corrigió en `2fb08bbe`.
- **Front:** `tsc`, lint, la escena `chatForms.spec.ts` y el archivo del chat (47 de 47) en verde. `vitest related` da 3371 de 3372: falla `MissingFormsPage › recovers a throttled refresh…`. Ese test falla en el checkout del front y pasa en copias de HEAD con este cambio y sin él (4 de 4); ya figuraba como intermitente por tiempos.

La corrida 49020726866 de dev quedó en verde con el paquete que los lleva.

##### Qué está comprobado y qué falta

**Comprobado sin Meta real (2026-12-12).** Las corridas fueron sobre copias de HEAD con sólo los archivos de este cambio:
- Build sin advertencias; `Domain.UnitTests` y `Application.UnitTests` enteros en verde.
- `ArchitectureTests`: el estado después del arreglo está en [Antes de publicar](#antes-de-publicar).
- Integración con PostgreSQL, Redis y Meta simulado: `Modules.WhatsApp` entero, `ExplicitRouteInventoryTests` y `OpenApiTests`, 1143 de 1145.
  - Fallaron dos de `WhatsAppCreateUserWithPhoneTests` en el ingreso del admin por código de correo: el correo no llegó en 10 s y el código siguiente fue inválido. No tocan plantillas y, corridos solos, pasaron 2 de 2.
  - Después del arreglo pasaron las tres clases afectadas (122 de 122).
- Front: `tsc`, `npm run lint` (oxlint y los tests de arquitectura) y la escena `chatForms.spec.ts` en Chromium, en verde. Lo de `vitest`, en [Antes de publicar](#antes-de-publicar).
- Qué cubren: las rutas y sus 401 y 403; la lectura de plantillas (nombre e idioma únicos, `APPROVED`, forma del botón, Flow y pantalla); la salida durable con la revisión del texto antes de mandar; la ventana que sigue cerrada después de entregar; el toque de «Continuar» que la abre (por un webhook simulado); el formulario con la ventana cerrada, con su sesión sellada y la captura de la respuesta; y, en la interfaz, la vista previa, el consentimiento y el texto bloqueado.

**Comprobado contra Meta real, sólo lectura (2026-12-12).**
- La consulta exacta de la app (`GET /{WABA}/message_templates?name=…&language=["es"]&fields=name,language,status,category,components`) devuelve 200 con un único resultado en la cuenta de prueba (Dev) y en la del cliente con WhatsApp.
- Ninguna cuenta tenía todavía `retomar_conversacion` ni un `form_*`; Dev los tiene desde el paso B. La plantilla de seguimiento que ya existe en la cuenta de prueba no sirve: no tiene botón.
- Cada versión publicada de un formulario tiene un Flow por idioma, con el nombre «formulario · vN · idioma · 8 caracteres».
- El número de prueba no tiene webhook propio: lo que le escriben llega a Azure dev. El del cliente con WhatsApp tiene el suyo, hacia su instalación.
- La documentación de Meta confirma la forma del botón Flow (`flow_id`, `flow_action` y `navigate_screen`, obligatorio con `navigate`), el envío con `flow_token` y `flow_action_data`, y que el toque de una respuesta rápida llega como `type: "button"` con `payload` y `text`. Confirma también los códigos de idioma, el opt-in, el cobro por mensaje entregado, los límites de marketing y la pausa por calidad.

**Falta, con Meta real y envíos (lo hace el piloto).** En Dev ya están la aprobación (B) y la entrega, el toque y el texto libre (C), y las tres instalaciones sirven el back y el front nuevos (A). El detalle está en [Estado por instalación](#estado-por-instalación).
- Que Meta apruebe las plantillas con la forma que exige la app y que el GET devuelva el botón Flow con `flow_id`, `flow_action` y `navigate_screen`. Si el GET no trae alguno, la app no la acepta: se frena y se abre un ticket.
- La entrega real, el toque de «Continuar» por el webhook de la instalación y el texto libre después.
- Que el botón abra la versión elegida en `FORM` y que la respuesta quede en el chat y en Formularios.
- La categoría final y el costo de cada plantilla en Consumo.
- Que cada instalación sirva el back y el front nuevos.

##### Lo que fija el código

- **Rutas** (permiso `whatsapp.send`): `GET` y `POST api/whatsapp/chats/{id}/resume-template`, `GET api/whatsapp/chats/{id}/forms/{definitionId}/versions/{versionId}/template` y `POST api/whatsapp/chats/{id}/form-messages` con `templateConsent` y `expectedTemplateRevision`.
- **Opciones:** `WhatsApp:Templates:Resume` (por defecto `retomar_conversacion`) y `WhatsApp:Templates:ResumeLanguage` (por defecto `es`); en Azure, `WhatsApp__Templates__Resume` y `WhatsApp__Templates__ResumeLanguage`. Se leen al arrancar, así que cambiarlas crea una revisión nueva. La retomada usa ese único idioma, también para un contacto en inglés.
- **Interruptor:** sin `PhoneNumberId`, `AccessToken`, `WabaId`, `AppSecret` y `VerifyToken`, o si la cuenta no contiene el número, la app contesta que no hay plantilla. No existe otro interruptor.
- **Forma de la plantilla:** `APPROVED`; categoría `UTILITY` o `MARKETING`; sólo `BODY` y `BUTTONS`, sin cabecera ni pie; cuerpo fijo de hasta 1024 caracteres sin `{{ }}`; un único botón de hasta 20 caracteres (Meta acepta 25, la app no); un solo par de nombre e idioma en la cuenta.
- **Retomar:** botón `QUICK_REPLY`. Sale sólo en Atención manual, con la ventana cerrada, con número y sin otra salida sin resolver. El worker vuelve a consultar la plantilla antes de mandar; si la persona escribió mientras tanto, no sale (`WhatsApp.Chat.WindowOpen`). No tiene tope: si una retomada queda `Accepted` y la persona no contesta, otro operador puede mandar otra, y cada una se cobra. Hasta que se decida lo contrario, la regla es una retomada por contacto: no se repite sin acordarlo.
- **Formulario:** `form_<ID de Meta del Flow>`, en el idioma de ese Flow (`es` o `en` exactos; `es_AR` no sirve). El botón es `FLOW` con ese `flow_id`, `flow_action` `NAVIGATE` y `navigate_screen` `FORM`, que es la primera pantalla de todo Flow que compila la app. Cada versión y cada idioma son un Flow distinto, con su propia plantilla. Publicar una versión nueva cambia el ID, y la plantilla vieja deja de usarse.
- **Ubicación previa:** un formulario con pregunta de ubicación nunca usa plantilla. La app muestra el mismo aviso que si faltara la plantilla.
- **Cuándo se usa la plantilla:** el diálogo «Enviar formulario» la elige si la ventana estaba cerrada al abrirlo. Con la ventana abierta sale el Flow de siempre, sin costo de plantilla.
- **Revisión:** la vista previa entrega un hash de nombre, idioma, cuerpo y botón. Si se edita la plantilla en Meta, lo encolado falla con `WhatsApp.Template.Changed` y el operador vuelve a confirmar.
- **Errores:** `WhatsApp.Template.Unavailable` (409: no hay una compatible), `WhatsApp.Template.Changed` (409) y `WhatsApp.Template.LookupUnavailable` (503: Meta no contestó; el worker reintenta dos veces). `WhatsAppChatTemplatesClient` no registra cuál de sus reglas falló ni el código de Graph: un 409 se diagnostica comparando a mano el GET de Graph con la forma de arriba.
- **Sesión sellada:** un formulario mandado por plantilla guarda la plantilla aprobada en el payload sellado de su sesión (miembro `template`). La versión anterior no lo sabe leer.

##### Lista reutilizable por instalación

Se copia en el ticket de cada instalación y se tilda con su evidencia. Si un paso falla, se frena ahí ([criterios](#orden-criterios-y-reversión)).

**A. Publicación.** Aprueba el titular: un push a `main` publica en dev, y cada cliente pide su aprobación en `prod-<instalación>`.

- [ ] [Antes de publicar](#antes-de-publicar) está resuelto.
- [ ] Anotar el paquete que tiene hoy la instalación, que es la vuelta atrás: `az containerapp show -g <grupo> -n <app> --query "properties.template.containers[0].image"` devuelve `…/app:dev-<corrida>-<intento>`.
- [ ] Commit de back y front con sólo los archivos de este cambio, revisando el diff: el checkout se comparte con otro trabajo. Push primero del front y después del back, para que «Verificar y desplegar Azure dev» pruebe y empaquete los dos juntos y publique en dev.
- [ ] Anotar si el paquete trae migraciones, propias o de otro cambio que haya entrado a `main`. Este cambio no trae ninguna; si el paquete trae alguna, la vuelta atrás de imagen tiene que funcionar con el esquema migrado ([despliegue](../guides/despliegue.md)). El 2026-12-12 entró a `main` la migración `AddAiProviderEndpointAndChecks` (AB-323). Todavía no está en ningún cliente, así que el próximo paquete que se promueva la lleva.
- [ ] En un cliente: «Publicar un paquete probado» con `environment` `prod-<instalación>` y `package-run-id` de esa corrida.
- [ ] `az containerapp revision list -g <grupo> -n <app> --query "[?properties.active]"`: una sola revisión activa, `Healthy`, `RunningAtMaxScale`, con el 100 % del tráfico y el nombre `--gh<corrida>-a<intento>`.
- [ ] `az containerapp replica list -g <grupo> -n <app> --revision <revisión>`: todas en `Running`. Hoy cada instalación tiene una sola réplica (mínimo y máximo 1, modo Single).
- [ ] `/health`, la web y el discovery responden 200; el workflow ya los prueba.
- [ ] Los operadores recargan la página. `index.html` sale con `no-cache`, pero una pestaña abierta sigue con el front anterior. Con la ventana cerrada, el chat muestra «Retomar conversación».
- Evidencia: corrida, revisión, imagen y salida de los dos comandos.

**B. Plantillas en Meta.** Las carga el titular, el administrador de la empresa aprueba los textos y Meta las revisa: puede tardar hasta 24 horas y cambiar la categoría.

- [ ] En el Administrador de WhatsApp, elegir la cuenta cuyo ID es el `WhatsApp__WabaId` de la instalación. Comprobar que contiene el `WhatsApp__PhoneNumberId` (`GET /{WABA}/phone_numbers?fields=id`).
- [ ] `retomar_conversacion`: idioma «Spanish», que es `es`. «Spanish (ARG)» es `es_AR`, y la app sólo lo busca si `ResumeLanguage` vale `es_AR`. Categoría Utilidad, cuerpo fijo y un botón de respuesta rápida «Continuar».
- [ ] `form_<ID del Flow>` por cada formulario, versión e idioma que se vaya a mandar con la ventana cerrada:
  - El ID sale de Administrador de WhatsApp › Flows, por el nombre «formulario · v<versión> · <idioma> · …» de la versión publicada en la app, en estado Publicado (o de `GET /{WABA}/flows?fields=id,name,status`). La app no lo muestra.
  - El idioma de la plantilla es el del Flow: «Spanish» (`es`) o «English» (`en`). La app manda el Flow del idioma del perfil de la persona si el formulario está traducido a ese idioma, y si no el del idioma original. Un formulario que sale en los dos idiomas necesita dos plantillas.
  - El botón es de tipo Flow, con ese Flow, acción `navigate` y primera pantalla `FORM`. Si el Administrador no deja elegir la pantalla o la guarda distinta, se crea por Graph: `POST /{WABA}/message_templates` con `flow_id`, `flow_action` `navigate` y `navigate_screen` `FORM`.
  - Un formulario con ubicación previa no lleva plantilla.
- [ ] Ya aprobada, comprobar por Graph lo mismo que lee la app: `GET /{WABA}/message_templates?name=<nombre>&language=["<idioma>"]&fields=name,language,status,category,components`. Tiene que haber un resultado `APPROVED`, `UTILITY` o `MARKETING`, con sólo `BODY` y `BUTTONS`. Si es de un formulario, `flow_id` es el del Flow, `flow_action` es `NAVIGATE` y `navigate_screen` es `FORM`.
- [ ] Prueba de cierre en la app. Con la ventana cerrada, «Retomar conversación» muestra el mensaje aprobado y «Enviar formulario» muestra la plantilla de esa versión (las dos consultas `GET` dan 200). Un 409 indica que algo no coincide: nombre, idioma, forma, Flow o pantalla; se busca cuál comparando el GET de Graph con [lo que fija el código](#lo-que-fija-el-código). Un 503 indica que Meta no contestó o que el token no tiene `whatsapp_business_management`.
- Evidencia: nombre, idioma, categoría y estado de cada plantilla, y la captura de la vista previa en la app.
- No editar una plantilla aprobada mientras haya envíos encolados. Meta permite 10 ediciones en 30 días y una por día.

**C. Retomar con la ventana cerrada.** Lo hace el titular con un número interno.

- [ ] El webhook del número llega a la instalación del piloto: `GET /{PhoneNumberId}?fields=webhook_configuration`. En Dev se prueba en Azure dev, porque el número de prueba hoy no tiene webhook propio y la PC no recibe. Si alguien lo vuelve a apuntar al túnel, Azure dev deja de recibir el toque.
- [ ] La persona del número interno dio por escrito su consentimiento para recibir mensajes de ese negocio, con el nombre del negocio, y queda anotado quién y cuándo. Con el número de prueba, ese número tiene que estar entre sus destinatarios (hasta cinco).
- [ ] La persona escribió hace más de 24 horas, el chat está en Atención manual, el operador tiene `whatsapp.send` y no hay salidas pendientes.
- [ ] «Retomar conversación» muestra el texto y el botón aprobados; sin tildar el consentimiento no se manda.
- [ ] En el chat queda la salida con «Continuar» y llegan sus recibos; el texto libre sigue bloqueado.
- [ ] En el teléfono llega la plantilla con el nombre del negocio y el botón.
- [ ] Al tocar «Continuar», el chat muestra el toque como mensaje de la persona, se abre la ventana y un texto del operador llega.
- Evidencia: hora de cada paso, capturas del teléfono y del chat antes y después del toque, y el estado de entrega.

**D. Formulario directo con la ventana cerrada.** Lo hacen el titular y el número interno.

- [ ] El número interno está vinculado a una cuenta activa, con el perfil en `es` o `en` y acceso al formulario; sus catálogos se preparan sin bloqueo.
- [ ] Con la ventana cerrada, «Enviar formulario» muestra la plantilla aprobada, sin mensaje editable, y pide el consentimiento. Se manda.
- [ ] En el teléfono llega la plantilla con el botón del Flow. El botón abre la versión elegida en su primera pantalla, y se envía una respuesta.
- [ ] La respuesta queda en el mismo chat y en Formularios, con su cuenta y su versión, y la ventana queda abierta.
- [ ] Un formulario con ubicación previa: el diálogo dice que la versión no tiene plantilla. Se hace «Retomar conversación» y, cuando la persona toca «Continuar», se manda el formulario como siempre: primero el pedido de ubicación, después el Flow.
- Evidencia: capturas de la apertura y del envío en el teléfono, la respuesta en Formularios y el chat.

**E. Cierre de la instalación.** Aprueban el titular y el administrador de la empresa.

- [ ] A a D completos, o A y B más la C y la D que se hicieron en Dev con el mismo paquete.
- [ ] El administrador aprueba los textos y confirma cómo se obtiene el consentimiento. Meta exige un opt-in previo que nombre al negocio; la app sólo registra que el operador lo confirmó en cada envío.
- [ ] La categoría y el costo de los mensajes del piloto se ven en WhatsApp › Consumo. Meta cobra cada plantilla entregada según su categoría y el país del número.
- [ ] El ticket cierra con la evidencia y una línea en este plan.

##### Estado por instalación

Consultado el 2026-12-12 y el 2026-12-13 en Azure, GitHub y Meta, en solo lectura salvo los pasos B, C y D de Dev, y el 2026-12-28 para B y C del cliente con WhatsApp.

| Instalación | Confirmado | Falta verificar | Aprueba | Evidencia de cierre |
|---|---|---|---|---|
| Dev (`dev`) | **A**, el 2026-12-12 con la corrida 49020726866: paquete `dev-49020726866-1`, con este cambio y la migración de IA. Una revisión sana con el 100 % del tráfico, una réplica en `Running`, `/health`, la web y el discovery en 200, y la ruta `resume-template` publicada. Esa noche pasó a `dev-49031503935-2`, de la corrida 49031503935, y las mismas comprobaciones dieron igual. Es el paquete que después recibieron los clientes. **B**, en Meta: `retomar_conversacion` y la plantilla del formulario de prueba «Prueba de plantilla» (versión 1, `es`) están aprobadas como Utilidad, con la forma que pide la app, comprobadas con el mismo `GET` que usa ella. Con la ventana cerrada y en Atención manual, las dos vistas previas de la app responden 200 y muestran el mensaje aprobado y su botón. **C**, con el teléfono del titular: la retomada quedó entregada, el toque en «Continuar» llegó como mensaje de la persona y abrió la ventana, y el texto siguiente del operador también quedó entregado. **D**, el 2026-12-13 con el teléfono del titular y el paquete `dev-49150375477-2`: con la ventana cerrada, «Enviar formulario» mostró la plantilla aprobada, sin texto editable, y pidió el consentimiento. La plantilla quedó entregada sin abrir la ventana, el botón abrió la versión 1 y la respuesta quedó en el chat y en Formularios, con su cuenta y su versión; con ella se abrió la ventana. WhatsApp prendido con `WabaId` y los secretos del webhook. Usa el número y la cuenta de prueba de la PC, que también usa otro proyecto. El número no tiene webhook propio: lo que entra va a Azure dev. El contenedor tiene 0,25 vCPU y se quedó sin CPU unos 15 minutos mientras publicaba el Flow de ese formulario. | De D, el formulario con ubicación previa: en dev no hay ninguno por WhatsApp. Después, E. El chat de prueba quedó en Atención manual: volver al modo Asistente pide que la IA de dev esté habilitada. | El titular (el push a `main` publica sin revisor) y Meta, para las plantillas. | A a E con evidencia en AB-322. Es la única instalación donde C y D van primero. |
| Cliente con WhatsApp (`prod-<cliente>`) | **A**, el 2026-12-12, antes de D en Dev y a pedido del titular: paquete `dev-49031503935-2`, con este cambio. Una revisión sana con el 100 % del tráfico, una réplica en `Running`, `/health`, la web y el discovery en 200, y la ruta `resume-template` publicada. WhatsApp prendido con `WabaId`, que contiene su número. Webhook propio del número hacia su instalación, nombre visible aprobado y calidad GREEN. **B**, el 2026-12-28: `retomar_conversacion` aprobada como Utilidad, con el texto y el botón de Dev; la vista previa de la app da 200. **C**, el mismo día con el teléfono del titular: la retomada quedó entregada sin abrir la ventana, el toque en «Continuar» llegó como mensaje de la persona y la abrió, y el texto siguiente del operador quedó entregado. El número sigue en GREEN. Sin `form_*`, «Enviar formulario» con la ventana cerrada contesta 409 `WhatsApp.Template.Unavailable` y no manda nada. | D por cada formulario que se quiera mandar con la ventana cerrada, con su plantilla, y E. `WhatsApp__SendArgentineMobilesWithoutNine` queda en `true`, por decisión del titular del 2026-12-28: Meta cuenta 71 mensajes enviados y 71 entregados entre el 2026-11-30 y el 2026-12-21. | El titular (revisor de su `prod-<cliente>`), Meta y el administrador de la empresa (textos, uso y consentimiento). | Revisión sana con el paquete del piloto, B con su captura y una C en su número; D por cada formulario habilitado. |
| Cliente sin WhatsApp (`prod-<cliente>`) | **A**, el 2026-12-12: revisión sana con `dev-49031503935-2`, el 100 % del tráfico y `/health` en 200. `WhatsApp__PhoneNumberId` está vacío, así que WhatsApp está apagado y sus rutas, como `resume-template`, responden 404. | Todo lo de WhatsApp: número, cuenta, token y webhook propio. Recién después, B a D. | El titular, Meta y el administrador de la empresa. | Mientras no tenga WhatsApp, sólo A: la revisión nueva sana. |

##### Orden, criterios y reversión

**Orden.**
1. [Antes de publicar](#antes-de-publicar) y la verificación de cierre en verde.
2. Dev: A a D. Mientras Dev no esté en verde, no se crean plantillas en la cuenta de ningún cliente. El paquete llegó a los dos clientes el 2026-12-12, antes de D y a pedido del titular; sin plantillas, la app no manda nada.
3. El cliente con WhatsApp: A con la corrida de Dev, B y C con un número interno. El primer uso real es un «Retomar», todavía sin formularios, mirando la entrega y el toque.
4. Los formularios de ese cliente, de a uno: su plantilla (B) y una D con un número interno.
5. El cliente sin WhatsApp: A cuando le toque, y B a D cuando tenga WhatsApp.

**Avanzar.** A la instalación siguiente se pasa con la lista anterior completa, sin salidas fallidas pendientes, con la calidad del número en GREEN y con las plantillas en `APPROVED`.

**Detenerse.** No se mandan más plantillas si pasa cualquiera de estas cosas:
- la revisión no queda `Healthy`, o atiende otra revisión;
- la app contesta 409 por una plantilla que Graph muestra `APPROVED` y con la forma correcta, o 503 una y otra vez;
- una salida queda Failed o Uncertain, o Meta la rechaza: 132015 (plantilla pausada), 131049 (límite de marketing por persona) o 131030 (destinatario no habilitado del número de prueba);
- «Continuar» llega pero la ventana no se abre, el Flow abre otra versión u otra pantalla, o la respuesta no queda guardada;
- la calidad del número baja de GREEN, o Meta pausa o recategoriza una plantilla.

**Revertir.** Con la infraestructura de hoy, de lo más chico a lo más grande:
1. **Apagar el uso sin publicar.** En el Administrador de WhatsApp se archiva la plantilla. Una archivada no se manda, y se desarchiva dentro de los 28 días a su estado anterior. La app consulta Graph en cada vista previa y antes de cada envío, así que deja de ofrecerla enseguida, y lo encolado falla sin salir. No conviene borrarla: el nombre queda bloqueado 30 días, y borrar por nombre borra todos los idiomas. Para la retomada hay además una opción sin Meta: `az containerapp update -g <grupo> -n <app> --set-env-vars WhatsApp__Templates__Resume=<nombre inexistente>`, que crea una revisión nueva. Los formularios no tienen opción equivalente.
2. **Volver al paquete anterior.** «Publicar un paquete probado» con el `environment` de la instalación (también `dev`) y el `package-run-id` anotado en A. Los paquetes se guardan 30 días, y `deploy-production.yml` acepta uno anterior (`skip-superseded: false`). La publicación comprueba la compatibilidad del turno de WhatsApp ([corte](../guides/despliegue.md#cambio-de-clave-de-los-turnos-de-whatsapp)). Antes, dos condiciones:
   - **Sin formularios mandados por plantilla esperando respuesta.** La versión anterior no lee el miembro `template` del payload sellado, así que la respuesta queda como no reconocida y no se guarda. Se espera a que venzan esas sesiones (el tiempo para contestar de Configuración › WhatsApp), o se asume esa pérdida.
   - **Esquema:** si el paquete trajo migraciones de otro cambio, la imagen anterior tiene que funcionar con ellas.
   Con la versión anterior, una salida de plantilla pendiente espera hasta 10 minutos a una copia que la conozca (H25) y falla como no enviada. Lo ya enviado queda en el historial. En dev, el próximo push a `main` vuelve a publicar `main`.
3. Lo que ya llegó al teléfono no se retira.

##### Hallazgos de la revisión del 2026-12-12

Quedan fuera de este plan y no frenan el piloto. AB-325 se cerró el 2026-12-26: decir el motivo real de un formulario con ubicación y registrar por qué falla Meta pasaron a [AB-322](https://ezequielellena0003.atlassian.net/browse/AB-322); lo demás no se hace, porque son casos raros. Antes de crear la plantilla de un formulario en un cliente conviene decidir si se acepta la condición de la vuelta atrás (las respuestas de formularios mandados por plantilla) o si la plantilla se sella fuera del payload.
- Un formulario con ubicación previa muestra «no tiene una plantilla aprobada» aunque exista una. El motivo real es la ubicación, y el administrador puede pedir una plantilla que nunca se va a usar.
- La app no muestra el ID del Flow de cada versión e idioma ni el nombre de la plantilla que busca. Hoy se sacan del Administrador de WhatsApp.
- La retomada sale en un solo idioma para todos los contactos.
- El diálogo de formulario elige la plantilla al abrirse. Si la persona escribe con el diálogo abierto, igual sale una plantilla, que se cobra.
- Una plantilla sin envíos durante 12 meses se archiva sola, y la app la da por inexistente hasta que alguien la desarchive.
- Retomar no tiene tope mientras la persona no conteste ([regla operativa](#lo-que-fija-el-código)), y el backend acepta un formulario por plantilla con la ventana abierta, cosa que «Retomar» rechaza con `WhatsApp.Chat.WindowOpen`.
- `WhatsAppChatTemplatesClient` no registra el motivo de un 409 ni el código de Graph de un 503.
- Una respuesta con archivos que Meta no entrega (131052) no se reenvía si la ventana está cerrada (W3 y O49 lo hacen con el Flow interactivo). Con plantilla, ése pasa a ser el caso común.
- El asistente no cuenta como ofrecido un formulario mandado por plantilla (`WhatsAppAssistantReader` filtra `Kind == Flow`), así que puede volver a ofrecerlo dentro de las 24 horas.

Fuentes: [plantillas con Flows](https://developers.facebook.com/documentation/business-messaging/whatsapp/flows/guides/flows-templates), [administración de plantillas](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/template-management), [archivo](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/template-archival), [idiomas](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/supported-languages), [toque de un botón](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/reference/messages/button), [opt-in](https://developers.facebook.com/documentation/business-messaging/whatsapp/getting-opt-in), [precios](https://developers.facebook.com/documentation/business-messaging/whatsapp/pricing), [límites de marketing](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/marketing-templates/per-user-limits), [pausas](https://developers.facebook.com/documentation/business-messaging/whatsapp/templates/template-pausing), [política de mensajería](https://whatsappbusiness.com/policy/) y [revisiones de Container Apps](https://learn.microsoft.com/en-us/azure/container-apps/revisions).

## Conexión del canal en pantalla

Propuesta. Hoy `WhatsAppOptions` se lee al arrancar y los secretos van en user-secrets o variables
de entorno ([configuración](../features/whatsapp.md#configuración)). Una pantalla de diagnóstico
mostraría número, estado y configuración asistida sin devolver secretos; no se promete edición en
caliente. Permiso reservado `whatsapp.configure`, sin endpoint hasta definir la entrega.

## Desvío registrado: estado del listado del chat

Al 2026-11-18, `WhatsAppChatPage` lleva la conversación elegida en `?conversacion=` y la búsqueda con `SearchInput`,
pero la búsqueda, el filtro (Todos, Sin leer o Necesita una persona) y la página siguen en `useState`
(`src/features/whatsapp/pages/WhatsAppChatPage.tsx`). Las
[premisas del front](../../../ArquitecturaBaseFront/docs/guides/premisas-de-desarrollo.md#filtros-y-búsqueda)
piden búsqueda, página y filtros en la URL con `usePagination`/`useFilters`
([listados](../../../ArquitecturaBaseFront/docs/architecture.md#listados)). Decidí si el chat
adopta esos hooks o se documenta como excepción; el borrador sigue en memoria en ambos casos.
Cierre: decisión registrada en la feature del front y test que la cubra.

## Instalaciones independientes y proyectos derivados

Ya vigente: otra empresa usa otra instalación con datos, recursos, secretos y administrador
inicial propios ([seed](../guides/despliegue.md#qué-hace-el-seed-en-cada-arranque)); la
separación de user-secrets, base, prefijo Redis, anillo e `InstallationId` de IA está en
[configurar IA](../guides/configurar-ia.md#backups-restauración-y-clones). Falta:

1. **Guía `docs/guides/crear-proyecto-desde-la-base.md`.** Partir de una versión identificada de
   la base y registrarla; `UserSecretsId`, base, Redis y prefijo, puertos, origen e issuer,
   certificados, Data Protection, anillo de IA e `InstallationId` propios. Administrador inicial
   propio, sin cuentas de soporte ni credenciales heredadas. Meta propio: número y
   `PhoneNumberId`, WABA, token, plantillas, app y callback del webhook (no reutilizar el destino
   anterior por copiar opciones). Marca, correo, idioma, zona, observabilidad y política de
   privacidad del negocio. Migraciones desde base vacía y comprobación de login, webhook, chat e IA.
   Las funciones del negocio van en áreas o módulos del derivado; las reglas de un cliente no
   entran en identidad, en el transporte de WhatsApp ni en la IA común.
2. **Traslado de mejoras comunes.** Las correcciones de chat, permisos, transporte y componentes
   genéricos se hacen en la base y se llevan a cada derivado revisando diff, conflictos,
   migraciones y pruebas, con la versión adoptada registrada. Automatizarlo solo ante una
   necesidad concreta.
3. **Prueba con dos instalaciones.** Dos despliegues con base, Redis y configuración separados:
   usuarios, roles, contactos repetidos y mensajes de uno no aparecen en el otro; cambiar una
   clave, configuración o permiso no afecta al otro; webhooks y envíos usan el número correcto;
   migraciones y seed funcionan desde cero sin datos ni credenciales heredados. Integración con
   Meta y LLM simulados; cada conexión real se comprueba aparte, de forma controlada. Esta prueba
   cubre también la segunda instalación pendiente de la conexión de IA.

Cierre: la guía escrita y ejecutada en una segunda instalación, con evidencia fechada de qué se
comprobó con servicios reales y qué con dobles. Clonar el código no acredita una instalación.

## Arreglos de la revisión de arquitectura

Decididos el 2026-11-13 y programados, etapa por etapa, el 2026-11-13 y el 2026-11-14 (lo hecho, al pie de cada etapa), con
los tres avisos del reporte final arreglados el 2026-11-15 (7601b1e5). La corrida completa del cierre de Formularios, el
2026-11-17 sobre `02c60e91`, ya los incluye (11.656/11.656). Salen de la
[revisión de arquitectura de WhatsApp](../reviews/2026-11-12-arquitectura-whatsapp.md), que tiene el
escenario, la evidencia (archivo y línea en `9c0eb048`) y el esfuerzo de cada hallazgo, y de las
[decisiones del usuario](../reviews/2026-11-12-arquitectura-whatsapp.md#decisiones-del-2026-11-13),
que no se vuelven a preguntar.

- **Alcance:** los hallazgos de «Hoy» (H2 a H22), menos H14 y el ensayo de H15, que ya están en
  [verificación y producción](verificacion-y-produccion.md); además H25, H33 y la prioridad de H31.
- **Fuera:** H23, H24 y H26 van antes de pasar de una réplica; el resto de gran escala, cuando haya
  volumen real que medir.
- **Al día:** el 2026-11-13 se contrastó lo que cambió desde `9c0eb048` y ningún hallazgo quedó
  arreglado. W3 ya cifra y hace vencer lo que la persona comparte, pero no la ubicación del envío ni
  su texto (H13). Cada tarea vuelve a leer sus archivos antes de empezar.

**Cómo se trabaja.** Cada tarea sigue [validar un cambio](../guides/validar-un-cambio.md): el test en
rojo primero y las suites rápidas del área; si toca datos, permisos, la cola de salida o Meta, una
revisión adversarial antes del commit. Cada etapa cierra con los unitarios y `ArchitectureTests`
enteros y la integración de lo que cambió; la suite completa con Docker la corre la coordinadora una
sola vez, al final de la tanda (decidido el 2026-11-13). Además:

- una regla escrita que cambia se corrige con su arreglo, no antes, en [WhatsApp](../features/whatsapp.md),
  en sus [servicios](../features/whatsapp-servicios.md) y en los `AGENTS.md` que la repiten. La cadena
  de guías de `Infrastructure/Modules/WhatsApp/Persistence` está casi en el tope de
  `InstructionChainSizeTests`: lo que se cambie en esa cadena no puede crecer;
- un error nuevo se declara en Domain, con su código estable y su texto en `Errors.resx` y `.en.resx`;
- un cambio de un contrato publicado es aditivo, un campo o una ruta nuevos, y se revisa con el front
  ([ADR 0005](../decisions/0005-sin-versionado-de-api-por-ahora.md));
- los logs van con `[LoggerMessage]`, sin cuerpos, códigos de ingreso, tokens ni teléfonos enteros.

Las etapas van en orden. Dentro de una etapa, las tareas pueden ir en cualquier orden, salvo las
dependencias que se nombran.

### Etapa 1: lo trivial y la documentación

1. **H17. La paridad de todos los `.resx`.** Un test que recorra cada `.resx` de Application con su
   `.en.resx`, en lugar de las listas a mano que hoy dejan afuera `AssistantTexts`,
   `AssistantTerminalTexts` y `AssistantAgentValidation`. Trivial.
2. **H22. La guía para quitar WhatsApp.** Sumar `WhatsAppAssistantAgents` y unificar la cuenta en
   diez tablas: hoy dice «ocho» en dos lugares y «nueve» en otros dos. La exportación también guarda
   la configuración del asistente. Trivial.
3. **H15. El plazo del respaldo.** Sólo documentación en [desplegar a Azure](../deploy/azure-setup.md):
   fijar el plazo de restauración a un momento dado (7 días por defecto, hasta 35) y la redundancia al
   crear el servidor, y levantar una copia restaurada con `WhatsApp:ProcessOutgoingInBackground=false`
   y `WhatsApp:ProcessFlowsInBackground=false` hasta revisar lo pendiente. La guía avisa que la cola de
   acceso no tiene interruptor y manda igual lo que quedó pendiente.
4. **H18. El idioma y la región de quien recibe.** La ayuda decimal en español (`DecimalHelp` de
   `FlowTexts.resx`) pide punto, cuando en es-AR va coma y el formulario ya la acepta. Como el texto
   queda sellado en el JSON de cada Flow, el nuevo va en una revisión nueva del perfil de Flows, con su
   fixture, y los Flows ya publicados conservan el de hoy. Además, el id del botón de las invitaciones
   nuevas lleva el idioma, para que el texto con el enlace salga en el de la invitación sin leer cuentas
   ([ADR 0011](../decisions/0011-separacion-acceso-y-atencion-whatsapp.md)); los botones ya enviados se
   siguen aceptando. Chico.

**Hecha el 2026-11-13:** H17 en 64d878a0, H22 en ac5403bc, H15 en 54b213a4 y H18 en 5372b7b4 (con c0caf0ad). H18 pide en
la ayuda decimal, además, no separar los miles en los dos idiomas, porque el codec toma cualquiera de las dos marcas como la
decimal. En la prueba integral WhatsApp no dejó escribir la coma (O29, 2026-11-21): lo arregla r16. La suite
completa con Docker sobre una copia de c0caf0ad dio 10.569 de 10.582, con el build sin advertencias; las 13 fallas son ajenas: 12
ya fallaban en be294cdb (`FormSpreadsheetPhysicalLimitsTests`, cuyo fixture no siguió a c9db1571, y una de planillas de la IA) y
una de cargas por WhatsApp pasa sola.

### Etapa 2: acceso y abuso

5. **H4. «Probar» con los permisos de quien prueba.** El contexto de «Probar» exige también
   `whatsapp.read` para leer el historial real; sin lectura de registros, la prueba no devuelve motivo
   ni campos, y el correo se busca y se muestra sólo con `users.read`. El front muestra la prueba sin
   esos datos. Test: buscar por correo con un rol sin `users.read`. Chico.
6. **H20. «Crear» revisa el vínculo antes de crear.** Antes de crear el borrador se comparan el modo, la
   cuenta y la revisión del vínculo, y se repite en la transacción, como en los botones de los casos.
   Test: un toque en «Crear» después de desvincular el número. Chico.
7. **H10. El cupo de códigos.** Un tope diario por cuenta para los códigos del perfil (las filas ya
   guardan quién los pidió) y, con el registro abierto, un tope diario por IP en el pedido anónimo.
   El pedido que cruza el 80 % del cupo diario deja un aviso en el log. Chico.

**Hecha el 2026-11-13:** H20 en c7798d5d, H4 en 61de6935 (front b2ea62b7) y H10 en ac5b5ca8. La suite completa con Docker
sobre una copia de ac5b5ca8 dio 10.613 de 10.626, con el build sin advertencias; las 13 fallas son ajenas: las 12 de la etapa
1 y una de formularios con condiciones que pasa sola (un timeout de Redis al sembrar, con la máquina cargada). En el front,
tsc y oxlint sin errores y vitest del área de WhatsApp en verde (925 tests en 62 archivos, en tandas).

### Etapa 3: el chat no se traba y sale en orden

8. **H2. Revisa cualquiera con `whatsapp.send`.** Una ruta nueva revisa un envío incierto por el id de
   la salida, porque el `requestId` es de cada operador. Va con su test y en
   `ExplicitRouteInventoryTests`, y la de hoy, que recibe el `requestId` de quien envió, se queda. Quién
   y cuándo se guardan en `DeliveryReviewedByUserId` y `DeliveryReviewedAtUtc`, como en la revisión de
   los avisos; hoy `Review()` no los llena. Revisar no reenvía ni afirma que llegó, y la consulta por
   `requestId` sigue siendo de quien envió. El front ofrece «Revisar» en los inciertos de cualquier
   operador y muestra quién lo revisó. Test: dos operadores con un envío incierto en el mismo chat.
   Chico.
9. **H6. Las acciones de una respuesta salen en orden.** Cada acción suma su lugar, en milisegundos, a
   `RequestedAtUtc`, como ya hace `SkipRequestedAt`. Test con PostgreSQL: una respuesta de tres
   acciones sale en orden. Con el mismo andamiaje va una prueba pendiente de B1, fuera de los
   hallazgos: despachar de punta a punta una pregunta de caso de un botón y otra de tres. Chico.
10. **H12 y la prioridad de H31: cómo se elige el próximo chat.** Van juntos porque cambian la misma
    consulta (`GetNextPendingAsync`):
    - se saltean los contactos con una salida en curso o en su espera de 6 s, con la hora del último
      envío guardada en PostgreSQL. Es la misma condición que pide H23: queda programada acá, y su
      prueba con dos hosts va con varias copias;
    - entre los chats que pueden salir, primero los que tienen una respuesta pendiente (del operador,
      del asistente o la confirmación de un toque) y después los avisos de las reglas. Avisos y
      confirmaciones comparten el origen `FormAction`, así que la prioridad lleva su propia marca en la
      fila, con su índice;
    - dentro de un chat se mantiene el orden.

    Tests con PostgreSQL: con un aviso a un rol grande en la fila, la respuesta de un operador a otro
    chat sale antes; dos mensajes a una misma persona no frenan a las demás. La FIFO única figura dos
    veces en [WhatsApp](../features/whatsapp.md) y en los `AGENTS.md` del módulo en Application e
    Infrastructure. Mediano.
11. **H8. Apagar sin cortar envíos.** Con el apagado pedido, no se toma trabajo nuevo, la llamada en
    curso termina con su plazo y se confirma con un token acotado en todos los orígenes, como ya hacen
    los Flows. Lo que esperaba su turno para escribirle a esa persona vuelve a pendiente sin llamar a
    Meta: para el chat manual es una transición nueva del dominio, que después usa la tarea 13. Un
    código que esperaba su reintento no queda tomado por la copia que se apaga. Test: apagar la copia
    en medio de un envío manual. Chico.

**Hecha el 2026-11-13:** H2 en 3e750848 (front a202c056), H6 en 7bf19995, H12 y H31 en b3c2fb5e y H8 en 79925e34. La suite
completa con Docker sobre una copia de 79925e34 dio 10.643 de 10.645, con el build sin advertencias: las dos fallas eran tests
de migración que la migración de H12 rompía (después de un downgrade rechazado leían columnas posteriores), arreglados en
4d7f1e9b y corridos solos en verde. Desde acá no hay suite completa por etapa: la corre la coordinadora una vez, al final de la tanda. Quedan como avisos los
mensajes de BusinessForms que contestan por el canal neutral (ver H31 en la revisión).

### Etapa 4: Meta y Redis fallan sin perder mensajes

12. **H7. «No salió» o «no se sabe».** El cliente de mensajes separa los dos casos:
    - «No salió»: 131056, 130429, circuito abierto o límite, error de conexión, DNS o TLS, y un 5xx con
      un código que Meta manda reintentar (131000, 131016). Se reintenta con espera.
    - «No se sabe»: timeout, respuesta cortada o 5xx sin código. Queda incierto.

    En la cola de acceso, un timeout ya no se manda hasta tres veces, y una invitación incierta deja de
    figurar como fallida: es un estado nuevo, revisado con el front, que el administrador ve antes de
    reenviar. En la salida durable, una columna de próximo intento, que entra en la consulta de la
    tarea 10: un chat cuya primera salida espera su próximo intento no sale, para no romper el orden.
    Cambian los tests que fijan lo de hoy (`Network_failures_and_timeouts_are_transient` y
    `Transient_failures_wait_the_configured_delay_before_retrying`). Chico en la cola de acceso;
    mediano en la salida durable.
13. **H3. Con Redis caído no se pierden mensajes.** Si no se llamó al proveedor, la salida vuelve a
    pendiente con una espera, con la columna de la tarea 12. El dominio ya sabe devolver la reserva de
    avisos y asistente; la del chat manual la suma la tarea 11. La cola de acceso reintenta el turno en
    vez de descartar el mensaje. Test: apagar Redis con mensajes en cola. Mediano; depende de las tareas
    11 y 12.
14. **H11. Lo recibido con archivos aguanta una caída larga.** La ventana de reintentos pasa de unos 15
    minutos a un día en los cuatro casos: respuestas de Flow, audios, planillas y documentos recibidos.
    Después de la escala de hoy, la espera sigue creciendo hasta una hora entre intentos, para no volver
    a Meta en cada vuelta del procesador; la respuesta cifrada ya queda guardada. La regla de WhatsApp
    pasa a decir un día. El cliente de medios separa 401 y 403; el aviso a `/health` es de la tarea 16.
    Chico.
15. **H33. «Enviar» un formulario no consulta a Meta.** La consulta de los números de la cuenta sale del
    pedido y de la propuesta (`WhatsAppFormSendPolicy`), que comparan el manifiesto con la cuenta
    configurada sin llamar a Meta; queda sólo la del worker, que está documentada. Chico.
16. **H9. Un envío fallido dice por qué.**
    - Un código estable por tipo de rechazo, declarado en Domain y traducido, con su campo en el DTO y
      su texto en el front, que hoy no usa el `errorCode` de los estados.
    - El log lleva el id del envío, el código de error de Meta y la excepción, también cuando algo
      explota antes de llamar.
    - Todos los clientes de Meta avisan a `/health` (`WhatsAppHealth`) cuando el token falla, y una
      llamada que vuelve a andar lo limpia; hoy sólo lo limpia un envío aceptado.
    - Métricas de pendientes, inciertos y fallidos con su `AddMeter`, como la IA.

    Chico a mediano. Va después de las tareas 12 y 14: los códigos dependen de qué se reintenta, y el
    aviso de medios, de la separación de 401 y 403.

**Hecha el 2026-11-13:** H7 en 83e53357 (front 85fa7666), H11 en 4f2df684, H33 en 2232dfe7, H3 en 8303e7d4 y H9 en 0097643b
(front 9cb1f971). Sin suite completa por etapa (la corre la coordinadora al final): el build sin advertencias,
Domain, Application y ArchitectureTests enteros y la integración de cada cambio; en el front, tsc, oxlint y vitest del área.
Quedan para el reporte final: `WhatsAppAssistantSpreadsheetLoadTests.The_flow_that_follows_the_location_request_of_a_load_carries_its_footer`
falla a veces bajo carga (cargas a 1 µs y «Seguir sin ubicación» a 1 ms), y con `MessageRetentionDays` en 1 un archivo que
reintenta sale de la retención antes de abandonarse.

### Etapa 5: el asistente y los toques

17. **H5. Una falla del motor deriva.** Cuando un pedido automático termina bloqueado, porque el motor
    falló o venció sin respuesta, se deriva con `WhatsAppAssistantHandoffPolicy` en la misma unidad, con
    un motivo y un código estable nuevos («El asistente no pudo responder»). Sale el mensaje fijo de
    derivar si el agente lo tiene y la ventana de 24 horas sigue abierta. Lo pendiente o reintentable no
    deriva. Test: el motor falla en modo Asistente y el chat queda en Atención manual, con la marca y el
    mensaje. Chico a mediano.
18. **H21. El mismo toque, la misma respuesta.** El puerto `IStructuredRecordActionReplySink` recibe el
    id del toque. El dueño lo guarda con su decisión y, ante el mismo toque, contesta Applied con el
    mismo texto; un segundo toque, con otro id, se sigue ignorando. Cada confirmación se encola apenas
    vuelve su dueño, sin esperar a los otros toques de la vuelta. Test: un corte entre la decisión del
    dueño y la confirmación. Chico.

**Hecha el 2026-11-14:** H5 en 8c357060 (front 7b95095b) y H21 en 852857fa, cada una con su revisión adversarial
aplicada: H5 también deriva el pedido que vence la ventana esperando al motor, y H21 corta la vuelta en el toque que falla.
Se corrió el build sin advertencias, Domain, Application y ArchitectureTests enteros y la integración del asistente y de los
toques; en el front, tsc, oxlint y vitest de WhatsApp. Quedan para el reporte final un sticker después del pedido, que evita
derivar, el `NotFound` de `Submit` en una continuación y el botón viejo después de «Volver a probar»; los tres se arreglaron el
2026-11-15 en 7601b1e5.

### Etapa 6: datos y privacidad

19. **H13. La ubicación y el texto del envío vencen.** La ubicación que guarda el envío y su texto
    (`FlowBody`) se vacían al capturar o al vencer, por lotes dentro de una unidad (la sesión es
    auditable y no admite `ExecuteUpdate`), como ya hace W3 con lo compartido. Al vencer se espera a que
    no quede una respuesta pendiente (el predicado de `WhatsAppFlowSessionQuery`), porque la captura lee
    esa ubicación. Se conserva el estado de la ubicación. Chico.
20. **H16. El contenido del chat se cifra, con su ADR.**
    - **El ADR:** la amenaza es una copia de la base, como en el
      [ADR 0015](../decisions/0015-colas-transaccionales-cifradas.md). Las claves de Data Protection
      viven en la base, pero un despliegue exige protegerlas con un certificado externo; por eso una
      copia sola no alcanza para leer. El ADR enumera las columnas.
    - **Qué se cifra:** todo el contenido, en todas las tablas del módulo. Por ejemplo, los cuerpos de
      mensajes y salidas (textos y transcripciones), las planillas, las ubicaciones, los contactos
      compartidos, lo leído de documentos, los títulos de los botones, lo que guarda el asistente y el
      texto del envío. El nombre y el número de cada chat quedan en claro para la bandeja.
    - **Lo que cambia:** las consultas que preguntan si el cuerpo está vacío pasan a guardar `null` en
      lugar de vacío. La migración cambia el tipo de esas columnas y deja vacío lo que ya hay, como la
      retención a los 90 días: los chats y sus mensajes siguen, sin el texto. Hoy sólo hay datos de
      desarrollo (decidido el 2026-11-13), y el traspaso al multitenant avisa que una instalación con
      chats reales necesita convertirlos.
    - **Tests:** lo guardado no se lee en SQL, el chat se lee igual, y la retención y la búsqueda siguen
      andando.

    Mediano. Va después de la tarea 19, que define cuándo se vacían la ubicación y el texto del envío.
21. **H19. Quién cambió el modo, y una traza.** Se guarda quién cambió el modo y cuándo, también al
    derivar; no sirve `IAuditable`, porque cada mensaje entrante modifica el contacto. Además, la fila
    de cada mensaje y de cada salida guarda el contexto de traza, y un `ActivitySource` del módulo une
    el webhook, el worker y Meta. Chico la auditoría; mediano la traza.

**Hecha el 2026-11-14:** H13 en 379b38fc, H19 en dbc81d12 y H16 en tres partes, cada una con su revisión adversarial aplicada.
La integración de H13 mostró que el predicado de respuestas pendientes llevaba `AsNoTracking` y la retención no guardaba lo
vaciado; la revisión de H19 llevó la auditoría del modo a un historial. H16 no entraba en el cupo de esta semana y el usuario
pidió hacerlo igual, en partes en verde, con el [ADR 0030](../decisions/0030-contenido-del-chat-cifrado.md); confirmó vaciar el
contenido existente en las tres:

- **Parte 1, en 1a538093:** el conversor (`WhatsAppChatContent`, protector fijado al arrancar), las sesiones de envío
  (`FlowBody`, `LocationLatitude`, `LocationLongitude`) y el porqué de las referencias (`OutcomeJson`), con su migración
  (`EncryptWhatsAppSendContent`) y su prueba.
- **Parte 2, en e8f91535:** las salidas (`Body`, `QuickRepliesJson`, `AssistantReplyJson`, `ListButton`, `Footer`,
  `SpreadsheetRowsJson`, `DocumentName`), con `EncryptWhatsAppOutgoingContent`; los botones que ya no se abren se leen como sin
  opciones.
- **Parte 3, en e355c639:** los mensajes (las trece columnas del ADR), con `EncryptWhatsAppMessageContent`. Las consultas
  preguntan sólo si el cuerpo es nulo (un cuerpo recibido en blanco se guarda como nulo) y completan el texto de una fuente y los
  nombres de archivo con lo leído; la vista previa del chat sigue en SQL, porque el conversor descifra lo que devuelve.

Se corrió el build sin advertencias, Domain, Application y ArchitectureTests enteros y la integración de lo que cambió, clase por
clase (en H16, todos los tests de migración del módulo y los lectores de mensajes), y compila el arnés de calificación. La corrida
completa va una sola vez, al cierre del desarrollo.

### Etapa 7: despliegues sin romper

22. **H25. La versión vieja deja lo que no entiende.** Una copia deja para otra, con un tope, lo que su
    versión no sabe leer:
    - una respuesta de Flow de un formulario que no entiende queda pendiente, sin cerrar la sesión;
    - un formulario que otra versión dejó listo con otro perfil de Flows no se publica ni queda
      fallido: espera a una copia que lo sepa compilar;
    - una salida de un tipo desconocido vuelve a pendiente, en lugar de salir como texto o quedar
      fallida;
    - un mensaje de un tipo nuevo no rompe el historial;
    - una entrega de acceso que no se decodifica no se borra.

    Además, la [guía de despliegue](../guides/despliegue.md) y la de [migraciones](../guides/migracion.md)
    piden escribir cada campo o valor nuevo un despliegue después del que ya sabe leerlo. Test: una fila
    con un tipo o un campo que la versión no conoce. Chico a mediano.

**Hecha el 2026-11-14:** H25 en 42d8f47f, con N27 de la revisión del núcleo (una sola regla de versiones para la cola durable, el
correo y WhatsApp), cada una con su revisión adversarial aplicada. Se corrió el build sin advertencias, Domain, Application y
ArchitectureTests enteros y la integración de lo que cambió (chat, colas del correo y de acceso, entrantes, documentos, migraciones
y envío de formularios), y compila el arnés de calificación. Quedan escritos en [WhatsApp](../features/whatsapp.md) la publicación
con otro perfil de Flows, una respuesta cuyo envío escribió otra versión, un Flow que preparó otra versión y otros enums guardados
como texto.

**Cierre.** Cada regla que cambió queda en [WhatsApp](../features/whatsapp.md), la de H16 también en su
ADR, y la revisión anota qué commit arregló cada hallazgo. Las decisiones van a las fuentes de las
[premisas](../architecture/premisas-de-la-plantilla.md) y la sección se retira con la
[auditoría documental](../guides/auditar-documentacion.md). Lo programado entra en el próximo traspaso
al multitenant, que avisa el paso de datos de H16.

### Lo que queda de los arreglos

Barrido del 2026-11-18, contra el código. Lo hecho tiene su regla en [WhatsApp](../features/whatsapp.md), H16 su ADR, la
revisión anota el commit de cada hallazgo y el traspaso del 2026-11-16 ([retirado](../history/README.md#traspasos-2-a-18-al-multitenant-2026-12-04)) lo
lleva al multitenant. El test intermitente de la etapa 4 dependía del orden de las cargas, arreglado en 9cbf0ad0. Queda:

- **H25, lo que todavía no espera a otra copia:** un Flow preparado con otro perfil, una respuesta cuyo envío escribió otra
  versión, un Flow que preparó otra versión y los enums guardados como texto ([la lista](../features/whatsapp.md#configuración)).
  Sigue la decisión del 2026-11-13; va antes de desplegar con dos versiones a la vez.
- **H19, la traza:** la captura de los Flows (con su rechazo y su reenvío) y la cola de acceso no la continúan; `WhatsAppTelemetry`
  sólo lo usan el procesador entrante y la salida.
- **Varias copias, antes de pasar de una réplica:** H23 (su condición ya va en H12; falta la prueba con dos hosts), H24 (las
  respuestas de Flow se toman sin reserva ni `SKIP LOCKED`) y H26 (los límites y la salud son de cada copia).
- **Gran escala, con volumen real que medir:** H27 a H30, H32, H34 y, de H31, subir el PDF una vez y mandar varios a la vez.
- **Heredado por confirmar:** con `MessageRetentionDays` en 1, el mínimo, un archivo que reintenta puede salir de la retención
  antes de rendirse (aviso de la etapa 4).
- **En la prueba integral:** la coma decimal en el celular; con r16 ya pasa en WhatsApp Web (O29,
  [r16](../features/whatsapp.md#selección-múltiple-y-perfil-r9)).
