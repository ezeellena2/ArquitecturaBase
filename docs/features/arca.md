# ARCA: la conexión con los web services

Regla vigente desde la etapa 1 (2026-11-05). Una instalación se conecta con ARCA con el certificado de la empresa o, desde
el backend de la etapa 5 (2026-11-09), delegando los servicios de la empresa en la CUIT de la plataforma. Prueba la
conexión, trae del padrón los datos de la empresa y elige el punto de venta. Desde la etapa 3 emite la factura C y su nota de
crédito, y desde la etapa 4 la A y la B (ver [Emisión de comprobantes](#emisión-de-comprobantes-etapas-3-y-4)), con efecto
legal en producción; hasta homologar con la CUIT del usuario se prueba contra el ARCA simulado. Las decisiones están en el [ADR 0023](../decisions/0023-arca-como-modulo-opcional.md) (módulo y credenciales), el
[ADR 0025](../decisions/0025-familias-de-servicios-arca.md) (familias) y el
[ADR 0027](../decisions/0027-delegacion-guiada-arca.md) (delegación guiada); la operación, en
[configurar ARCA](../guides/configurar-arca.md), y la retirada, en [quitar ARCA](../guides/quitar-arca.md). Las familias
que siguen están en la [hoja de ruta](../plans/2026-10-31-arca-formularios-estandar.md#lo-que-sigue).

## Módulo y familias

- **Módulo opcional** en `Modules/Arca` de Domain, Application, Infrastructure y Api, con un `Arca<Capa>Registration`
  por capa que compone `Program.cs`. El núcleo no lo nombra.
- **Una carpeta por familia de servicios** debajo de cada carpeta de capa: `Connection` (conexión, certificado y ticket),
  `Registry` (padrón y datos de la empresa) e `Invoicing` (`FEDummy` y punto de venta). Una familia usa sólo
  `Connection`; `Connection` conoce a las demás sólo por `IArcaServiceDefinition` (sus servicios, su prueba y si su
  configuración está completa). `ArcaFamilyBoundaryTests` lo controla. Cada familia se quita sola.
- **Cada empresa elige qué servicios usa** entre los instalados. La constancia de inscripción es obligatoria, porque
  trae los datos de la empresa. Sólo los elegidos se prueban y muestran su zona.
- **Un ambiente por vez:** la conexión es de homologación o de producción. Pasar a producción es configurarla de nuevo.
- **Sólo certificados nuevos**, generados en la app. No se importa uno existente.
- **Tres modos:** con el certificado de la empresa, en delegación guiada o en delegación con robot (abajo). El tercero se
  ofrece sólo con el robot prendido; apagado, el alta lo rechaza con `Arca.Connection.ModeUnavailable`. Pasar de uno a otro
  es empezar de nuevo.

## Permisos y pantalla

- `arca.read` lee; cambiar algo o llamar a ARCA pide también `arca.manage` (`ArcaPermissions`, por
  `IPermissionCatalogSource`). Sin `arca.read`, «ARCA» no aparece en el menú. `arca.manage` incluye `arca.read` (desde el
  2026-11-19, [administración](administracion.md)); `arca.issue` no.
- `arca.issue` decide sobre una emisión en revisión y anula una respuesta con factura (la nota de crédito), además de los
  permisos de formularios. También lo pide poner a emitir un formulario: agregar «Factura» de la biblioteca, con
  `formrules.manage`, o guardar una regla que emite (H6). Cargar la «Factura» no lo pide.
- La pantalla es `/configuracion/arca`, en Administración → Configuración, sin estado en la URL. El alta va por zonas que
  se habilitan de a una y la conexión activa, por zonas con su acción en la banda. Los tableros y lo que se fijó al
  programar están en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/arca-conexion.md).

## Estados

Sin conexión → esperando el certificado → sin verificar → activa ⇄ requiere atención.

- Subir el primer certificado lo prueba y deja la conexión sin verificar, o activa si todo salió bien.
- Una prueba en verde con el certificado vigente y las familias elegidas completas lleva a «activa».
- Una prueba fallida, un certificado vencido o una familia elegida sin su configuración llevan una conexión activa a
  «requiere atención»; en el alta, la dejan sin verificar. El vencimiento se calcula al leer, y con el certificado vencido
  nadie llama a ARCA: las familias reciben `Arca.Connection.CertificateExpired`, la cola espera por la conexión y «Probar»
  responde ese código (B4).
- El servidor guarda el resultado general de la última prueba y su hora, no el de cada servicio. Elegir servicios guarda la
  elección; sumar uno a una conexión activa la deja «requiere atención» hasta que una prueba dé verde, porque antes hay que
  autorizarlo en ARCA, y la pantalla no prueba sola (B4).

## Contrato HTTP

Rutas MVC, todas con `arca.read`; las que escriben o llaman a ARCA, y la descarga del pedido, también con `arca.manage`.
Las escrituras llevan la revisión esperada y responden 409 con `Arca.Connection.RevisionConflict` si cambió. Una conexión nueva empieza su revisión en
el instante del alta (milisegundos), así una pantalla de una conexión que alguien desconectó no escribe sobre la que se
empezó después, aunque esté en el mismo paso: la revisión dice también qué conexión se leyó (H15). La prueba y el punto de
venta, que llaman a ARCA antes de guardar, confirman bajo el lock la conexión y los servicios con que llamaron (409 si
cambiaron), y el estado se recalcula en el mismo guardado.

| Verbo y ruta | Qué hace |
| --- | --- |
| `GET api/arca/connection` | Estado, modo, ambiente, CUIT, la CUIT de la plataforma (en delegación), la plataforma configurada, servicios instalados (con su familia y si se delegan) y elegidos, certificados sin secretos, última prueba, revisión y los días del aviso de vencimiento (`certificateNoticeDays`; sin conexión, 30) |
| `POST api/arca/connection/certificate-requests` | Con CUIT, ambiente, alias, servicios y modo (por defecto, el certificado de la empresa) genera la clave y el pedido. Sin conexión la crea; con conexión pide otro certificado para ella (renovación, o un pedido nuevo en el alta), con su modo, y reemplaza el pendiente |
| `GET api/arca/connection/certificate-requests/current` | Descarga el `.csr` pendiente (`application/pkcs10`, `arca-<alias>.csr`) |
| `DELETE api/arca/connection/certificate-requests/current` | Cancela la renovación (revisión en la query) |
| `PUT api/arca/connection/services` | Elige los servicios que usa la empresa |
| `PUT api/arca/connection/certificate-notice` | «Avisar N días antes» del vencimiento del certificado (`days`, de 1 a 365) con la revisión leída. Fuera de rango, 400 `Arca.Connection.CertificateNoticeInvalid` sin abrir la transacción; sin conexión, `Arca.Connection.NotConnected` (RC7-B) |
| `PUT api/arca/connection/certificate` | Sube el `.crt` en PEM, lo valida y prueba; responde el resultado de la prueba. En una renovación, el nuevo reemplaza al activo sólo con la prueba en verde |
| `POST api/arca/connection/test` | Prueba los servicios elegidos con la prueba de cada familia |
| `PUT api/arca/connection` | Cambia CUIT, ambiente o modo en el alta (H30): con los datos del alta y la revisión leída, borra la conexión con todo lo suyo y crea la nueva con su pedido, en un solo guardado. Sin conexión responde `Arca.Connection.NotConnected` |
| `DELETE api/arca/connection` | Desconecta (revisión en la query) |
| `GET api/arca/registry/company` | Razón social, condición frente al IVA y domicilio fiscal que trajo el padrón |
| `GET api/arca/invoicing/settings` | El punto de venta elegido, ingresos brutos e inicio de actividades (cada uno null mientras no se cargó) y la revisión de la configuración (0 mientras no se guardó nada) |
| `GET api/arca/invoicing/points-of-sale` | Consulta a ARCA los puntos de venta de web service |
| `PUT api/arca/invoicing/point-of-sale` | Elige el punto de venta con la revisión leída (`expectedRevision`); la conexión se activa si la prueba salió bien y las demás familias están completas |
| `PUT api/arca/invoicing/voucher-data` | Guarda ingresos brutos (hasta 30 caracteres, sin espacios a los costados) e inicio de actividades (un día), con la revisión leída. No llama a ARCA ni cambia el estado de la conexión; responde la configuración de Facturación |

- **Límites por operador** (`Arca:RateLimiting`): lectura, escritura y `arca-remote`, que cubre lo que llama a ARCA
  (subir, probar, listar y elegir el punto de venta). Los cuerpos tienen 16 KiB como mucho. El padrón de un tercero, que se
  pide desde formularios, tiene su propio cupo por persona (`Arca:Registry`, en «Completar con ARCA»).
- **Contratos:** el `ToString` de los pedidos enmascara la CUIT y oculta el certificado. Toda CUIT del módulo (la de la conexión, la de
  la plataforma, la de quien entra con el robot, la del padrón y la del receptor) se valida con el `CuitNumber` del núcleo
  (`Domain/ValueObjects`): once dígitos con su verificador, cualquier espacio o guion como separador y nunca once ceros.

## Certificado y credenciales

- **El pedido:** clave RSA de 2048 bits generada en el servidor y PKCS#10 con SHA-256, con `C=AR`, `O` y `CN` con el alias
  y `serialNumber` «CUIT …». No llama a ARCA. El alias va de 3 a 30 minúsculas, dígitos o guiones, y empieza con una letra.
- **Al subir el certificado** se comprueba que corresponda a la clave generada, que tenga la CUIT de la conexión, que el
  emisor sea el del ambiente elegido (`IssuerCommonName`) y que no esté vencido. Cada caso tiene su error.
- **A lo sumo un certificado activo y uno pendiente.** Renovar genera un pedido nuevo mientras el actual sigue andando.
- **Cifrado:** la clave privada y el ticket van cifrados con el anillo propio `Arca:SecretProtection` (AES-GCM, como el
  de IA), con un AAD atado a la instalación, la clave del anillo, el propósito, la conexión y el certificado. La Api no
  arranca sin el anillo. Si la clave guardada no se descifra, es una falla del anillo, no de la persona.
- **Desconectar** borra de verdad la conexión, los certificados, los tickets y los datos de cada familia: hay secretos.

### Aviso de vencimiento (RC7-B, 2026-11-22)

- **«Avisar N días antes»** es de la conexión (`CertificateNoticeDays`): de 1 a 365 y 30 mientras nadie lo cambie, también lo
  guardado antes y lo que escriba la versión anterior mientras conviven (la columna tiene ese valor por defecto). Se cambia
  en el renglón «Aviso de vencimiento» de la zona «Certificado» (AC5-A, en el
  [diseño del front](../../../ArquitecturaBaseFront/docs/design/arca-conexion.md)), con la revisión de la conexión y el 409 de
  siempre; desconectar se lo lleva y una conexión nueva vuelve a 30. Desde ese día la pantalla muestra el aviso amarillo.
- **El correo:** el job horario de Hangfire (`ArcaCertificateNoticeJob`, [ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), MW6) mira el certificado activo y, cuando entra en
  esos días y todavía no venció, encola un correo para cada cuenta activa cuyos roles dan `arca.manage` y que tiene el
  correo confirmado (los administradores lo tienen), en su idioma y con la fecha sólo con números en su zona, y marca el
  certificado (`ExpiryNoticeSentAtUtc`): uno por certificado. El certificado de una renovación trae su propio aviso.
- **Una vez y entero:** corre con el lock de la conexión, y los correos van por la cola transaccional en la misma transacción
  que marca el certificado: si la cola no toma uno, no queda ninguno y la vuelta siguiente vuelve a probar. Sin nadie a quien
  avisar queda un log de advertencia y el certificado sin marcar, así le llega a quien reciba el permiso después.

## Ticket de acceso (WSAA)

- El pedido (TRA) lleva las horas con el huso explícito y un `uniqueId` al azar, y se firma en CMS (`SignedCms`).
- El ticket confirmado se guarda en PostgreSQL, uno por certificado y servicio. Redis conserva el sobre cifrado y los
  vencimientos con la clave `arca:ticket:{certificateId:N}:{service}:v1`. La entrada dura hasta el margen de renovación
  (`TicketMargin`) o hasta el fin de un bloqueo activo, con un máximo de 30 minutos. Si Redis no responde, la lectura en
  PostgreSQL usa `AsNoTracking`. Un ticket que sirve o un bloqueo vigente se resuelven antes de tomar la reserva.
- Guardar, bloquear o soltar la reserva descarta la entrada después del commit, con un plazo independiente del pedido.
  Al reemplazar o desconectar, se descartan los tickets que tenía la conexión, incluidos los de servicios que ya no
  están elegidos. Al retirar o reemplazar un certificado, el descarte se limita a sus tickets. Al cambiar los servicios
  elegidos, se descartan los de los servicios agregados o retirados. Si Redis no responde, se conserva el resultado
  confirmado y se registra hasta un Warning por minuto.
- **Renovar, un host por vez:** una transacción corta toma la reserva de la fila con dueño y vencimiento
  (`TicketLease`); el pedido al WSAA va fuera de la transacción, y otra transacción guarda el ticket sólo si la reserva
  sigue siendo propia. Quien encuentra la reserva de otro espera de a medio segundo y vuelve a leer. El pedido al WSAA
  tiene su propio plazo (`RequestTimeout`), sin el token de quien pidió ni el del apagado, y guardar no se cancela: quien
  abandona (una vista previa cerrada) no pierde el ticket que ARCA pudo dar; la reserva se suelta igual si algo falla (H8).
- **«Ya posee un TA válido»:** la fila guarda hasta cuándo no se puede pedir otro (la ventana del ambiente:
  `TicketRetryWindow`) y la prueba lo informa con ese plazo. Ningún pedido HTTP espera minutos. El ticket guardado se sigue
  entregando mientras no venza, también con la renovación bloqueada o sin respuesta (H8).
- Las fallas del WSAA se traducen a un motivo estable: servicio sin autorizar, reloj desfasado, bloqueado o sin respuesta.
- **En delegación,** el ticket de un servicio que la empresa delega tiene que incluirla en sus `relations` (abajo).

## La prueba

- Pide un ticket para cada servicio elegido y corre la prueba de su familia. Lo que contesta ARCA no es un error del
  pedido: es el resultado de cada servicio, con su estado y un motivo estable.
- Corre fuera de la transacción; el resultado se guarda sólo si el certificado probado sigue siendo el activo. Si cambió
  mientras corría, da `RevisionConflict`. La prueba de una renovación en rojo no guarda su resultado ni toca el certificado
  activo; quedan, inocuos, los datos de la empresa que trajo el padrón y los tickets del certificado nuevo (O4).

## Familias

### Registry: padrón y datos de la empresa

- `ws_sr_constancia_inscripcion`, `getPersona_v2` sobre la CUIT de la conexión (`idPersona`), con la CUIT de quien firma
  en `cuitRepresentada`: la de la empresa en el modo 1 y la de la plataforma en delegación. Es una consulta: no se delega.
- La prueba guarda razón social, condición frente al IVA y domicilio fiscal con `IArcaRegistryCompanyService`, en su
  transacción y con el lock de la conexión. Una CUIT sin nombre no guarda nada. Una constancia con errores en el régimen
  general o el monotributo tampoco: la prueba falla con `Arca.Registry.VatConditionUnclear`, como con un tercero (B3), y la
  conexión no se activa con una condición inferida (NV-01, 2026-12-20).
- La condición frente al IVA: el monotributo manda; si no, el impuesto 30 es responsable inscripto y el 32, exento. Una
  persona humana se nombra «nombre apellido».

### Invoicing: facturación electrónica

- `wsfe` (WSFEv1). La prueba responde a `FEDummy`: una parte distinta de «OK» la deja sin respuesta.
- Los puntos de venta salen de `FEParamGetPtosVenta`. Las respuestas válidas se comparten por conexión durante tres minutos entre el listado y la elección. Si Redis no responde, se consulta WSFEv1. Si la espera vence mientras otra lectura consulta WSFEv1, o corta la propia, responde no disponible sin volver a consultarlo (M12).
  En el listado, quedan afuera los dados de baja y se marcan los bloqueados. Elegir
  uno bloqueado, dado de baja o que ARCA ya no devuelve da `Arca.Invoicing.PointOfSaleUnavailable`.
- La configuración de la familia está completa con el punto de venta elegido. Guarda además ingresos brutos e inicio de
  actividades, que el PDF fiscal muestra y el padrón no trae. Se cargan en la zona «Facturación · Datos del comprobante»
  de la conexión activa (AC4) con `PUT api/arca/invoicing/voucher-data`; no completan la familia ni frenan la activación.
- Es configuración interna ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)): cada cambio guardado avanza
  su revisión, y los dos `PUT` traen la que se leyó (0 si todavía no había). Otra da 409
  `Arca.Invoicing.SettingsRevisionConflict` sin guardar nada. Los pedidos se validan antes de abrir la transacción, y en
  el punto de venta, antes de consultar a ARCA: un número vacío o de más de 30 caracteres, una fecha vacía, un punto de
  venta fuera de 1 a 99998 o una revisión negativa dan 400 `Validation.Failed` con `errors` por campo
  (`grossIncomeNumber`, `activityStartOn`, `pointOfSale`, `expectedRevision`). El número de ingresos brutos no se imprime
  en los logs.

### Emisión de comprobantes (etapas 3 y 4)

La cola del [ADR 0028](../decisions/0028-emision-de-comprobantes-arca.md) está programada y la pide la acción de
formularios «Emitir comprobante», con el estándar «Factura» y la anulación con nota de crédito, en backend y front
(2026-11-09 a 2026-11-11). La A y la B, programadas en backend y front el 2026-11-11, usan la
misma cola. Lo que falta probar con ARCA real está en [verificación y producción](../plans/verificacion-y-produccion.md#arca-homologación-y-cuentas-reales). Lo que se ve en la app y en WhatsApp está en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/arca-factura-a-y-b.md).

- **Las tablas como catálogos** (`ArcaStructuredCatalogFeed`): condición frente al IVA, tipos de documento, conceptos (con el
  código como valor), monedas y alícuotas de IVA (con el porcentaje como valor, más «Exento» y «No gravado», códigos `exempt` y
  `not-taxed`) llegan a formularios como catálogos `External` en la carpeta «ARCA», sólo con las filas vigentes. Se leen con el
  ticket de `wsfe`; sin conexión o sin respuesta devuelven el código del motivo y formularios conserva lo que tenía. Sin
  Facturación elegida o con la conexión que no está activa (también la que espera una prueba después de sumar un servicio),
  devuelven `Arca.Connection.ServiceNotChosen` o `Arca.Connection.NotActive` sin pedir un ticket a ARCA (H4). Una
  descripción de más de 30 caracteres, lo que admite una opción, se corta con «…»; una clave que ARCA no mantiene devuelve
  `Arca.Invoicing.CatalogUnknown`. Las tablas respondidas con éxito se comparten en Redis durante seis horas por conexión,
  catálogo y día de negocio. Cada lectura valida la sesión de la conexión, incluso si la tabla está cacheada. Cuando Redis
  no responde, se lee WSFEv1 con una sesión del scope de respaldo. Si la espera vence mientras otra lectura consulta la
  tabla, o corta la propia, responde `Arca.Connection.Unavailable` sin volver a leerla (M12).
- **El emisor de formularios** (`ArcaStructuredRecordIssuer`): la fuente y la clave del estándar son `arca.invoice`. Lee los
  datos atados de la «Factura» (el cliente de «Clientes» con `tax_id`, `legal_name`, `vat_condition` y `address`, o consumidor
  final sin CUIT; el nombre del receptor es `legal_name` cuando viene y no está vacío y, si no, el texto de la opción, así que un
  «Clientes» creado antes del campo sigue andando; el concepto por su código de ARCA; la fecha, o la de hoy; el período, el vencimiento, los renglones, cada uno con su alícuota, que vacía vale 21 %, y el total) y
  encola con el run como clave. La vista previa del «¿La emito?» arma el mismo pedido y responde la clase que decide el
  sistema con su porqué («Lo decide el sistema: sos monotributista», o en la A y la B, la condición del cliente), el receptor,
  la fecha, los importes que discrimina (en la A, el neto gravado, el IVA de cada alícuota, lo exento y lo no gravado; en la B
  a un consumidor final, exento o no alcanzado, el IVA contenido) y el total recalculado, sin encolar; un pedido que no se
  encolaría responde su código. Está emitida cuando ARCA la autorizó y su PDF fiscal está guardado, con comprobante,
  número, fecha, CAE, vencimiento del CAE, cliente (el nombre del receptor del pedido), su documento («CUIT 30-50001091-2»,
  «DNI …» o «Sin identificar»), su condición frente al IVA y total como resultado (`voucher`, `number`, `issuedOn`, `cae`,
  `caeDueOn`, `customer`, `customerDocument`, `customerVatCondition` y `total`), también en la nota de crédito. Es la zona
  «Comprobante» del detalle y los datos `{result:arca.invoice.<clave>}` de los avisos; el documento y la condición se escriben
  con `ArcaFiscalDocumentPolicy`, como en el PDF fiscal. Los nombres fiscales (el comprobante, el documento y la condición
  frente al IVA) van en español en todos los idiomas, también en la vista previa (H28, decisión 7). En revisión responde `arca.invoice.<motivo>` y sus textos en los dos
  idiomas (`ReviewText`: por qué espera, qué significa, «Emitir con el número siguiente» o «Emitir con la fecha de hoy» y,
  por el número, «Antes de decidir, mirá «Mis comprobantes» en ARCA.»), así formularios no nombra a ARCA; seguir es otro
  número o la fecha de hoy, y decidirlo pide `arca.issue`. Anular la respuesta cancela la emisión que todavía no
  tiene número o pide la nota de crédito por el total (`EnqueueCreditNoteAsync`), las dos por el mismo puerto. Mientras espera,
  el aviso dice de quién es la espera (H7): por ARCA, «ARCA no responde. Tu factura sale apenas vuelva.» (o «Tu nota de
  crédito»); por la conexión (sin conexión activa, un servicio sin autorizar, sin delegar o bloqueado, o el reloj),
  «La conexión con ARCA necesita atención. El comprobante sale cuando se resuelva.»; y por otra versión de la app, «La app se
  está actualizando. El comprobante sale en unos minutos.». La respuesta trae cuándo vuelve a probar la cola (`NextCheckAtUtc`) y
  cuántas veces seguidas no salió (`Attempts`, la columna `Failures` del comprobante, que vuelve a cero al emitir o al seguir
  después de una revisión). Los motivos que la cola pone sin un mensaje de ARCA están declarados en `ArcaInvoicingErrors`, con
  su texto: `Arca.Invoicing.ArcaNoAnswer` (no respondió), `ArcaFailed` (respondió con un error), `AnswerIncomplete` (tiene el
  comprobante sin CAE), `AnswerUnclear` (la respuesta no dice si se emitió) y `RejectedWithoutReason`. Un rechazo trae el
  código estable (`wsfe.<código>`) y, en `FailureDetail`, el primer mensaje que
  guardó ARCA (los errores antes que las observaciones) como lo mandó: «10015 · El número de documento del receptor no es
  válido.», también en la nota de crédito.
- **El estándar «Factura»** (`ArcaInvoiceStandardSource`, `arca.invoice`, prefijo FAC): Cliente (de «Clientes»), CUIT del
  cliente (sólo con «Otro: escribir la CUIT»), Concepto (tabla de ARCA), Fecha (vacía, la de hoy), Período desde y hasta y
  Vencimiento del pago (opcionales y siempre a la vista: WhatsApp no muestra una pregunta por varias opciones de un catálogo,
  y la cola los exige con servicios), el bloque de ítems (Descripción, Cantidad, Precio unitario, Alícuota
  e Importe calculado), el Total calculado y «Mandar copia al cliente» (sí o no, no obligatoria), cada pregunta atada a su dato. Trae «Clientes» (`arca.customers`: CUIT, Razón social, Condición
  frente al IVA sobre la tabla de ARCA, Domicilio, Correo e Inicial) con «Consumidor final» y «Otro: escribir la CUIT», y va con su copia
  a la carpeta «ARCA». El texto de una opción admite 30 caracteres y es lo que se ve en las listas y en WhatsApp; la razón
  social entera va en «Razón social» (`legal_name`, texto de hasta 200, el mismo tope que la cola pone al nombre del receptor), y
  de ahí sale el nombre del receptor. Desde la versión 2 (B5), «Cliente» elige primero por la «Inicial»
  ([LD1-A](formularios.md#elegir-primero-por-un-campo--ld1-a-2026-11-07)) porque un Flow de WhatsApp ofrece hasta 200 opciones
  para elegir una: el tope vale para cada inicial, y con más de 200 clientes en una misma inicial la «Factura» deja de poder
  mandarse por WhatsApp (`Forms.Record.CatalogTooLarge`). La inicial es la primera letra o cifra de la razón social, en
  mayúscula y sin tilde (la Ñ es una letra propia); la escriben el emisor y «Completar con ARCA», se corrige a mano, y
  «Consumidor final» y «Otro» traen la C y la O. El asistente no prellena esa pregunta. Un «Clientes» creado por la versión 1
  no tiene «Inicial»: agregar la «Factura» frena con `Forms.Library.CatalogUnavailable`. Necesita las tablas de ARCA (se crean cuando la conexión responde). Con «Otro», el emisor completa el
  cliente con el padrón antes de la vista previa y de encolar; sin la CUIT, `Arca.Invoicing.ReceiverInvalid`. Al encolar guarda
  el tipo de persona del padrón, y recién con la factura emitida (H31) devuelve el cliente de toda CUIT (`CatalogItem`: la CUIT
  como código, la razón social y los campos del padrón, con la razón social entera en `legal_name`, y sin el domicilio de una
  persona humana), en cada respuesta de la emitida, así se suma también si la acción se retoma después de un corte; una factura
  que no llega a emitirse no suma a nadie. Formularios lo suma a «Clientes» si todavía no está: la opción lleva los primeros 30
  caracteres como texto y el campo, el nombre entero. La copia al cliente es la acción «Mandar copia por correo» de
  formularios (`SendCopy`, después de «Emitir comprobante en ARCA»): el emisor responde el correo del cliente de «Clientes»
  (`email`) sólo si se marcó «Mandar copia al cliente» y es una dirección válida (`ArcaInvoiceIssuePolicy.CopyRecipient`); con
  consumidor final, un cliente escrito por su CUIT o sin correo, la copia queda «No aplica», porque el borrador no puede ocultar
  la pregunta según un campo del cliente. La copia del estándar llega con su regla «Cuando llega»: «Emitir comprobante en
  ARCA», «Avisar a quien cargó» con el PDF fiscal («Listo: emitimos la {result:arca.invoice.voucher}
  {result:arca.invoice.number}.») y «Mandar copia por correo» («Te mandamos la … en el PDF adjunto.»). Con aprobación, se
  pasa a mano a «Cuando se aprueba» en el editor.
- **«Completar con ARCA»** (`ArcaStructuredPartyLookup`, en Facturación, con el padrón por `IArcaPartySource`): la constancia de un tercero completa los
  «Clientes» de la «Factura» (`arca.customers`) desde su CUIT, con la razón social (entera también en `legal_name`), la
  condición frente al IVA como receptor (1, 4, 5 o 6) y el domicilio fiscal. Una CUIT inválida da `Arca.Registry.CuitInvalid` sin llamar a ARCA y una que el padrón no
  tiene, `Arca.Registry.PersonNotFound`: se reconoce por el texto de la falla («No existe persona…»); otra falla del padrón es
  `Arca.Connection.ServiceRejected` y una espera que se corta (también la de otra consulta de la misma CUIT en la caché),
  `Arca.Connection.Unavailable` (H13 y H14). Una constancia con errores en lo que decide la condición frente al IVA (el régimen
  general o el monotributo) no la infiere, porque sería una B en vez de una A guardada en «Clientes»: responde
  `Arca.Registry.VatConditionUnclear` y pide revisarla en ARCA (B3). Consulta en nombre de quien firma: en delegación, la plataforma con su CUIT, sin que la
  empresa delegue la constancia. Cada persona consulta hasta 6 CUIT distintas por minuto de forma predeterminada
  (`Arca:Registry:LookupsPerMinute`). Repetir una CUIT conserva su lugar. Al pasar el cupo, recibe
  `Arca.Registry.TooManyLookups`. Cada host usa el mismo valor para un cupo independiente de llamadas SOAP de fondo.
  Un acierto de Redis conserva el cupo. Si una emisión de fondo necesita consultar y no queda turno, queda pendiente
  hasta la hora del próximo turno (`nextCheckAtUtc`). Una constancia con datos queda diez minutos en Redis como
  un sobre cifrado con el anillo de ARCA, autenticado para su instalación, conexión y CUIT. La clave combina la conexión y el HMAC
  de la CUIT. La vista previa de «¿La emito?», «Completar con ARCA» y la emisión reutilizan la constancia que se pudo autenticar.
  Una lectura de la conexión y de la vigencia del certificado activo habilita la consulta al caché. Un acierto evita pedir
  el ticket WSAA o tomar su lock. Si falta la entrada, el sobre no se puede abrir o Redis falla, un scope propio abre la sesión
  de quien firma y consulta el padrón. Si Redis falla al publicar una respuesta ya recibida, se devuelve esa respuesta.
  La espera agotada por otro llenado devuelve `Arca.Connection.Unavailable`. Una falla de ARCA se vuelve a consultar
  ante el próximo pedido.
- **Encolar** (`IArcaVoucherService`) valida el receptor (CUIT con su dígito, DNI, o consumidor final sin identificar),
  el concepto, el período y el vencimiento del pago de un servicio, la fecha que ARCA acepta hoy y los renglones, y
  recalcula cada importe con half-even. Cada cantidad, precio, renglón y el total, con el IVA de la A o la B, llegan hasta
  9.999.999.999.999,99, lo que aceptan ARCA y la columna; más da `Arca.Invoicing.AmountTooLarge` (H9). El total del pedido
  es el «Total» del formulario, la suma de los importes de los
  renglones: si no coincide, no se encola; con precios sin IVA, el de la A o la B es mayor, porque suma el IVA, y sale en el
  resultado. Una fecha anterior a la del último comprobante autorizado que la base conoce de la secuencia tampoco se encola
  (`Arca.Invoicing.IssueDateBeforeLast`, también en «¿La emito?»), porque ARCA la rechaza
  ([ADR 0031](../decisions/0031-fecha-rechazada-y-numero-adelantado-arca.md)). La clase la decide el sistema con la
  condición frente al IVA de la empresa (`IArcaCompanyProfileSource`, del padrón) y la del receptor: monotributo o exento,
  C; responsable inscripto, A al responsable inscripto y a los monotributistas (1, 6, 13 y 16) y B a los demás. Fija lo que
  va a emitir ya armado para su clase, con la versión de su forma (H2): los renglones, los importes (con el IVA de cada
  alícuota en la A y la B), las fechas, los códigos y los datos del emisor de ese momento. El worker sólo le pone el número,
  y la reconciliación y el PDF usan esos importes. La clave del pedido la hace idempotente. La nota de crédito anula por el
  total una factura autorizada, una sola vez, de su misma clase, con los renglones y los importes que fijó la factura, la
  factura en `CbtesAsoc` y la fecha de hoy.
- **Versiones (H2):** cada versión de la app lee sólo la forma de lo fijado que conoce, y de forma estricta: una versión, un
  dato o un valor que no conoce no se lee ni se arma de nuevo. Lo que encoló otra versión espera
  (`Arca.Invoicing.VersionUnknown`) hasta que lo tome una que lo entienda; mientras tanto la respuesta va sin el receptor, el
  PDF fiscal espera, y revisarlo o anularlo con una nota de crédito da 409 con ese código.
- **A y B (etapa 4):** cada renglón trae su IVA: una alícuota de ARCA por su código (3, 4, 5, 6, 8 y 9; el porcentaje lo
  pone el servidor), «Exento» o «No gravado». El pedido dice si los precios incluyen el IVA. El IVA se calcula por alícuota
  sobre la suma de sus renglones, con half-even; con precios con IVA, la base es la suma dividida por (1 + alícuota) y el
  IVA, lo que falta. Al pedido van `ImpNeto`, `ImpIVA`, `ImpOpEx` (exento), `ImpTotConc` (no gravado) y el array `Iva`,
  una entrada por alícuota. La A exige CUIT; un renglón sin IVA en la A o la B no se encola (`Arca.Invoicing.ItemsInvalid`).
  La C descarta el IVA que llegue.
- **Normas (manuales de WSFEv1 4.7 y 4.8, confirmadas el 2026-11-09):** la condición frente al IVA del receptor va en
  todo comprobante, también en la C y en las notas de crédito, porque desde el 1/12/2026 ARCA rechaza el pedido sin ella
  (RG 5616) y ya rechaza un código que no existe o que no es de la clase (10242 y 10243). Un consumidor final sin
  identificar (`DocTipo` 99) vale hasta $10.000.000 (RG 5866/2026): más, lo rechaza ARCA y vuelve con su código, porque
  la app no lo controla antes. La A con leyenda (tipos 51 a 54, RG 5762/2025) la decide ARCA por los datos del emisor: si
  no lo autoriza a la A, rechaza con el 10000.
- **Seguimiento (H26):** los logs del worker llevan el id del comprobante, su clave de pedido y el código de cada espera,
  también las que antes esperaban calladas (el ticket, la numeración y la conciliación sin respuesta), y el PDF fiscal que
  espera dice su código. De una excepción propia va el mensaje, que está en inglés y sin datos personales; de una ajena, sólo
  el tipo.
  El certificado y la configuración de Facturación son auditables, como la conexión: guardan quién y cuándo los creó o
  los cambió (`IAuditable`). Desconectar borra la fila, así que deja un log con la conexión y quién la desconectó. La métrica
  `ArquitecturaBase.Arca.Invoicing` dice los comprobantes por emitir, los que esperan una revisión y la antigüedad del más
  viejo por emitir (`arca.vouchers.pending`, `arca.vouchers.review` y `arca.vouchers.pending.oldest.age`); la actualiza el
  worker, como mucho una vez por `PollInterval`.
- **Numeración:** `ArcaVoucherSequences` tiene una fila por ambiente, CUIT, punto de venta y tipo, con una reserva corta y
  el comprobante pendiente. Al encolar o revisar un comprobante se publica `ArcaVouchersPending` en el outbox transaccional
  ([ADR 0039](../decisions/0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md), MW5), y la cola secuencial `arca-vouchers`
  (`ArcaVouchersPendingHandler`, `ArcaVoucherStartup` y `ArcaVoucherProcessor`, bajo `Arca:Invoicing:Worker:ProcessInBackground`)
  drena una secuencia por vez con su comprobante más viejo sin resolver y genera el PDF enseguida después de confirmar el CAE;
  nadie toma otro número mientras haya un pendiente. El número (último autorizado más 1) y la huella SHA-256 se
  guardan antes de `FECAESolicitar`. Antes de mandar otra vez el mismo número, la huella de lo que saldría se compara con la
  guardada: si no coincide, no se manda y va a revisión con su número, que frena la secuencia, con «El comprobante ya no
  coincide con lo que se guardó al darle el número»: «Emitir con el número siguiente» o «No emitir» (H2). Al numerar, si ARCA
  tiene un último autorizado mayor que el último número que la base conoce de la secuencia (una restauración u otro sistema
  en el punto de venta), no numera: va a revisión sin número y sin frenar la secuencia, con «ARCA tiene comprobantes que la
  app no conoce», salvo que la base no conozca ningún número de la secuencia. «Emitir con el número siguiente» vale para el
  último que vio la revisión: si ARCA siguió avanzando, vuelve a preguntar. Lo mismo vale después de un número tomado o que
  falta (H3, [ADR 0031](../decisions/0031-fecha-rechazada-y-numero-adelantado-arca.md)).
- **Reconciliación:** ante un 10016, una respuesta que no llega, un 500, un 501, un 502 o una falla SOAP, el comprobante
  queda incierto y el próximo intento consulta `FECompConsultar`: si ARCA lo tiene con el mismo documento, fecha, concepto
  y total, queda autorizado con ese CAE; si no lo tiene y el número sigue siendo el siguiente, se manda otra vez con el
  mismo número, salvo que ARCA no pueda aceptar su fecha: antes de reenviarlo se consulta la del último autorizado, y si la
  nuestra es anterior o salió de la ventana, va a revisión sin el número, que queda libre (ADR 0031). Un 10016 solo no suelta
  el número: puede ser nuestro, autorizado tarde y todavía sin mostrarse. Un número tomado con otros datos o que falta va a
  revisión humana y frena su secuencia.
- **Espera creciente:** 30 s, 1, 2, 5, 10 y 30 minutos y después cada hora, sin tope; sin ticket o sin conexión, espera sin
  número. Una fecha que salió de la ventana (con productos, 5 días y sin pasar al mes siguiente; con servicios, 10; en hora de la Argentina), o que ARCA
  rechazó por anterior a la del último comprobante, va a revisión: «Emitir con la fecha de hoy» o «No emitir». Emitir toma la
  de hoy o, si el último comprobante que conoce la base es posterior, la suya, y corre a esa fecha un vencimiento del pago
  anterior. Revisar exige la revisión esperada; cancelar, que no tenga número. Límites conocidos (ADR 0031): después de un
  corte largo, la espera tras un 10016 sigue la acumulada, hasta una hora, con la secuencia frenada; y un servicio con fecha
  futura en la misma secuencia que productos puede dejar una venta sin fecha posible hasta que pase el tiempo.
- **PDF fiscal:** al autorizarse, el worker lo dibuja con diseño fijo y el QR de ARCA, lo escribe una vez en el almacén
  privado (`arca-vouchers/{id}.pdf`) y confirma su SHA-256. Si el almacén falla, el comprobante sigue autorizado y el PDF
  espera (`Arca.Invoicing.PdfStorageUnavailable`); mientras tanto la emisión se informa emitida, con su número y su CAE y sin
  el documento (`DocumentPending`, H7), así que formularios lo muestra y la puede anular. Con la facturación instalada, la Api
  no arranca sin el almacén privado. Uno que no se puede armar (por ejemplo, con una alícuota que esta versión no conoce)
  espera con `Arca.Invoicing.PdfRenderFailed` y no frena a los demás (H17). Mientras el módulo esté instalado, esos PDF no se limpian, aunque la base no tenga su comprobante, como después de
  restaurarla. Los comprobantes, su pedido y su PDF se conservan durante el plazo fiscal, que fija el negocio con su contador:
  un pedido de borrado de datos personales no los alcanza dentro de ese plazo, y la purga al vencer queda para después (H25).
  El nombre y el
  domicilio del receptor son datos fiscales y
  no se recortan: se parten por palabras en los renglones que hagan falta y el recuadro del receptor crece con ellos, con el
  período debajo. Los del emisor tampoco (RG 1415, AUD-06): se parten igual y el encabezado crece con ellos.
- **PDF de la A y la B:** la A muestra precios sin IVA con su alícuota y, arriba del pie, el neto gravado, el IVA de cada
  alícuota y lo exento o no gravado; a un monotributista (6, 13 y 16) lleva la leyenda del art. 20 de la RG 5003. La B
  muestra los precios con el IVA incluido; a un exento, un no alcanzado o un consumidor final (4, 15 y 5) lleva abajo a la
  izquierda el recuadro de la RG 5614 con el IVA contenido y los otros impuestos nacionales indirectos en 0.
- **Fuera de alcance:** la A con leyenda, la factura de crédito MiPyME, los tributos (`ImpTrib` y «Otros impuestos
  nacionales indirectos» van en 0), otras monedas que no sean pesos, la B a clientes del exterior y la exportación, la B
  al no categorizado con la CUIT genérica, las notas de débito, la nota de crédito parcial y el CAEA
  ([ADR 0028](../decisions/0028-emision-de-comprobantes-arca.md)). Cada una pide su diseño
  ([lo que sigue](../plans/2026-10-31-arca-formularios-estandar.md#lo-que-sigue)).
- **Desconectar no borra comprobantes ni secuencias:** son registros con valor legal y no tienen clave foránea a la
  conexión. El worker sólo trabaja los del ambiente y la CUIT de la conexión activa.

## Delegación guiada (etapa 5)

La empresa delega sus servicios en la CUIT de la plataforma, que firma con su certificado y opera en su nombre. Está
programada: el backend el 2026-11-09 y la pantalla el 2026-11-11, con los tableros elegidos (DG1-A y DG2-A) registrados en
el [diseño del front](../../../ArquitecturaBaseFront/docs/design/arca-delegacion.md); las fuentes oficiales de ARCA están en
[configurar ARCA](../guides/configurar-arca.md#conectar-por-delegación).

- **La plataforma es configuración de la instalación:** `Arca:Platform:Cuit` y `Arca:Platform:Name` (el nombre de la guía),
  las dos o ninguna. Sin ellas, el alta en delegación da `Arca.Connection.PlatformNotConfigured`.
- **La conexión guarda la CUIT de la plataforma** (`PlatformCuit`) al empezar, y su certificado es el de la plataforma para
  esta instalación: el mismo ciclo, anillo, renovación y tickets que en el modo 1, con la CUIT de la plataforma en el
  pedido y en la inspección. Su alias es el computador fiscal de la plataforma; conviene uno por instalación y renovar con
  el mismo.
- **La CUIT de la conexión es la de la empresa,** y va en `Auth.Cuit`. Cada servicio declara si se delega: Facturación sí;
  la constancia de inscripción no, porque la plataforma la consulta con su CUIT.
- **Detectar es probar:** «Verificar la delegación» corre la prueba. Un servicio delegado cuyo ticket no incluye a la empresa
  queda `NotDelegated`; si el alias todavía no tiene el servicio, `NotAuthorized`. Si el ticket guardado no la incluye, se
  pide otro una vez (la delegación pudo llegar después), y vale el bloqueo de la ventana si ARCA no da otro. Una familia
  que llama a un servicio sin delegar recibe `Arca.Connection.ServiceNotDelegated`.
- **Un token que no se puede leer no frena:** queda un log de advertencia y decide ARCA.
- **La app no pide ninguna clave fiscal:** la empresa delega y da de alta el punto de venta con la suya; la plataforma
  acepta y asigna con la suya. Los pasos están en [configurar ARCA](../guides/configurar-arca.md#conectar-por-delegación).
- **La app no revoca una delegación:** la empresa la revoca en ARCA ([configurar ARCA](../guides/configurar-arca.md#conectar-por-delegación)),
  y la prueba lo ve cuando el ticket ya no la incluye.

## Delegación con robot (modo 3)

Un robot propio con Playwright y Chromium hace en la página de ARCA los pasos de la delegación guiada
([ADR 0026](../decisions/0026-robot-de-delegacion-arca.md)). La pantalla sigue los tableros elegidos (RB1-A a RB3-A),
registrados en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/arca-robot.md). La operación está en
[correr y mantener el robot](../guides/robot-arca.md).

- **Apagado por defecto** (`Arca:Robot:Enabled`). Prendido, el alta acepta el modo `PlatformDelegationAutomated` con el mismo
  modelo que la delegación guiada; apagado, ese modo da `Arca.Connection.ModeUnavailable`.
- **Dos lados, uno por conexión** (`ArcaRobotRuns`): el del cliente, con su clave, y el de la plataforma, con la de la
  instalación (`Arca:Robot:Platform`). Cada lado guarda su estado, sus pasos hechos, lo que dejó cada paso (el punto de
  venta), el motivo y el paso de la falla, y su reserva. Nunca la clave ni la CUIT o CUIL de quien entró.
- **El lado del cliente corre en el host que recibió la clave,** por una cola en memoria: la clave no va a la base, a la cola
  cifrada ni a otro host. Entra a ARCA, elige la empresa si quien entra la administra, delega cada servicio delegable en la
  CUIT de la plataforma y corre los pasos de cada familia: Facturación da de alta su propio punto de venta de web service
  con el sistema «… Web Services» que ARCA ofrezca, nunca el de otro sistema de la empresa (O10). Antes de confirmarlo guarda
  en la corrida el número que va a dar, y una pasada siguiente toma ese número si ya está vigente en la tabla, así repetir la
  corrida no da de alta otro; después de cada clic espera la tabla (O9). Si el host se cae, la reserva vence y la corrida se lee
  interrumpida. La reserva acompaña al paso (H20): un latido la renueva cada `StepTimeout` mientras corre un paso, de
  cualquier lado, y la del cliente se renueva al salir de la cola; un paso más largo que la reserva no deja que otro host la
  tome.
- **El lado de la plataforma es durable** y corre en la cola secuencial `arca-platform-robots` de RabbitMQ
  (`ArcaPlatformRobotsPending`, con `ArcaPlatformRobotStartup`, MW5), que cualquier host toma con la reserva: crea el alias del
  certificado con el pedido de la app y lo carga por la subida de siempre (RB5-A), autoriza las consultas para el alias y, cuando
  el cliente terminó, acepta la delegación y la asigna al alias. Confirma con la prueba de la conexión (la detección de la etapa 5):
  sólo con todos los servicios en verde termina bien. El lado del cliente sigue en memoria (`ArcaCompanyRobotBackgroundService`).
- **Si el cliente se frena, sigue con la guía (RB3-A):** la pantalla abre la guía de la etapa 5 en el paso donde se frenó.
  Hechos sus pasos a mano, «Verificar la delegación» da por terminado su lado, frenado o interrumpido, y la plataforma
  acepta, asigna y confirma enseguida. Si el lado del cliente no estaba frenado, responde `RobotNotStopped`.
- **Cada paso mira antes si ya está hecho,** y sus claves son las de la guía de la etapa 5 más `company.login`,
  `platform.login`, `platform.certificate` y `verify`, para que la pantalla abra la guía donde se frenó.
- **Motivos:** ingreso rechazado, captcha, validación extra, pantalla cambiada, ARCA no responde e interrumpida. El robot no
  resuelve captchas ni pide un segundo factor. ARCA no responde es una página que no carga a tiempo, la red caída o un 5xx en
  cualquier página; pantalla cambiada, una página cargada a la que le falta lo esperado (H18). Del lado de la plataforma, ARCA sin responder reintenta con espera creciente
  (`RetryDelay`, hasta `MaxAttempts`, que cuentan también una pasada interrumpida, H19); lo demás frena, y un ingreso
  rechazado no se reintenta para no bloquear la clave (H5):
  ni al volver a delegar ni al terminar a mano. Lo vuelve a probar sólo quien tiene `arca.manage`, después de actualizarla,
  con «Volver a probar la clave de la plataforma» en la zona del robot.
- **El aviso (RB4-A):** una pantalla cambiada de cualquier lado, y todo lo que frena para siempre el lado de la plataforma
  (también ARCA sin responder o una pasada interrumpida, agotados los intentos, H19), mandan un correo a
  `Arca:Robot:AlertEmail` por la cola de siempre, con el paso,
  el motivo y la hora, como mucho uno por motivo y paso por día; el del ingreso rechazado dice cómo volver a probar la clave.
  Siempre queda el log de error. Cada lado dice en `alerted` si el aviso de su falla salió, y la pantalla lo promete sólo
  entonces.
- **Rutas:** `GET api/arca/connection/robot-runs/current` (`arca.read`) dice si el robot está prendido y cómo va cada lado;
  `POST api/arca/connection/robot-runs` (`arca.read` + `arca.manage`, límite `arca-remote`) arranca el lado del cliente con
  el consentimiento, la CUIT o CUIL de ingreso, la clave y la revisión esperada, y responde 202;
  `POST api/arca/connection/robot-runs/current/manual-completion` (`arca.manage`) da por terminado a mano el lado del cliente
  frenado y responde 202; `POST api/arca/connection/robot-runs/current/platform-rearm` (`arca.manage`) vuelve a poner en
  espera el lado de la plataforma frenado por ingreso rechazado y responde 202 (H5). Errores propios: `RobotDisabled`,
  `RobotModeMismatch`, `RobotConsentMissing`, `RobotKeyMissing`, `RobotRunInProgress` (409), `RobotNotStopped` (409),
  `RobotPlatformNotRejected` (409) y `RobotBusy` (429), con el prefijo `Arca.Connection.`.
- **La clave del cliente** es un tipo que no se imprime ni se serializa, se escribe sólo en el campo de ingreso y no queda en
  respuestas, logs, excepciones ni filas: lo verifica una prueba que la busca. Se entrega una sola vez, al llenar el campo, y
  queda vacía: ni la cola ni el bucle la retienen (H21). Playwright corre sin trazas, HAR, video ni
  capturas, y la Api no arranca con su depuración encendida ni sin Chromium.
- **Fuera de alcance:** el robot no crea el certificado de la empresa (modo 1) ni revoca una delegación.

## Robustez y privacidad

- La prueba sólo lee y no tiene efecto legal: alcanzan la revisión, el 409 y la reserva del ticket
  ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
- Los clientes SOAP son propios (`HttpClient` y `System.Xml.Linq`), sólo HTTPS, sin seguir redirecciones, con tope de
  tamaño de respuesta, sin reintentos automáticos (se saca la resiliencia común) y con los loggers del `HttpClient`
  apagados.
- Los logs no llevan token, firma, clave, pedido ni certificado; la CUIT va enmascarada.

## Pendiente

Lo que falta probar con ARCA real (la homologación, la delegación de verdad, la factura y la corrida del robot con
la medición de H22) está en [verificación y producción](../plans/verificacion-y-produccion.md#arca-homologación-y-cuentas-reales).
