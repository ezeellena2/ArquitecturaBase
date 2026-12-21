# Verificación de la auditoría integral de ARCA del 18/12/2026

Contraste de la [auditoría integral](2026-12-18-auditoria-integral-arca-agro-ia.md) y sus cuatro anexos contra el código, los planes y las fuentes oficiales. La auditoría se conserva sin cambios como evidencia. Las tareas que salen de acá están en [entregas](../plans/2026-12-18-arca-entregas.md#arreglos-de-la-verificación-del-2012).

- **Revisiones.** La auditoría leyó backend `1e1727958` y front `24b0ed7a`. La verificación leyó backend `3381d7768` a `5e199bc24` y front `f7d5486c`. En `Modules/Arca` sólo cambiaron `ArcaVoucherStartup.cs` y `ArcaPlatformRobotStartup.cs` (arranque de mensajería). Ninguna ficha cambia por eso.
- **Método.** Tres verificaciones de sólo lectura (núcleo de ARCA, IA y canales, agro y tareas) y el coordinador para AUD-01, AUD-02 y AUD-14. Sin compilar ni correr pruebas. Cada afirmación se tomó como hipótesis. Un límite que la documentación canónica declara a propósito figura como alcance, no como defecto.
- **Fuentes oficiales consultadas el 20/12/2026.** [Manual WSFEv1 4.8 del 01/12/2026](https://www.arca.gob.ar/ws/documentacion/manuales/manual-desarrollador-ARCA-COMPG.pdf), [manual WSLSP 2.0.6](https://www.arca.gob.ar/ws/WSLSP/manual_wslsp_2.0.6.pdf), [manual WSCPE 2.2.3](https://www.arca.gob.ar/ws/documentos/manual-wscpe.pdf), [RG 5762/2025](https://www.argentina.gob.ar/normativa/nacional/norma-417981/texto), [RG 5678/2025](https://www.boletinoficial.gob.ar/detalleAviso/primera/324239/20250422), [Res. SAGyP 50/2025](https://www.argentina.gob.ar/normativa/nacional/norma-411749/texto), [Res. SENASA 192/2015](https://www.argentina.gob.ar/normativa/nacional/norma-247417/texto), [datos de los comprobantes, RG 1415](https://www.arca.gob.ar/fe/emision-autorizacion/datos-comprobantes.asp) y [monto mínimo de FCE](https://servicioscf.afip.gob.ar/facturadecreditoelectronica/default.asp).
- **Revisión de Antigravity sobre esta verificación:** [R1 del 20/12](2026-12-20-antigravity-arca-r1.md), «requiere cambios». El veredicto del coordinador está [al final](#revisión-r1-de-antigravity).

## Resultado

De los 38 hallazgos ninguno se confirma entero como defecto crítico. Tres son defectos confirmados, ocho describen alcance o límites ya documentados, veintiséis se confirman en parte y uno espera la evidencia de H01. Ninguno queda descartado entero ni resuelto, porque el código de ARCA no cambió. La verificación encontró siete problemas que la auditoría no menciona (NV-01 a NV-07).

| Veredicto | Hallazgos |
| --- | --- |
| Defecto confirmado | AUD-06 (sólo el recorte del emisor), AUD-10, AUD-33 |
| Alcance o límite documentado | AUD-07, AUD-11, AUD-12, AUD-19, AUD-21, AUD-29, AUD-35, AUD-36 |
| Parcialmente confirmado | AUD-02 a AUD-05, AUD-08, AUD-09, AUD-13 a AUD-18, AUD-20, AUD-22 a AUD-28, AUD-30 a AUD-32, AUD-34, AUD-37, AUD-38 |
| Pendiente de evidencia | AUD-01 |

### Lo que puede frenar H01

| ID | Estado | Qué pasa | Cómo se confirma |
| --- | --- | --- | --- |
| AUD-01 | Pendiente de evidencia. Probable | `ArcaInvoicingSetupService.ChoosePointOfSaleAsync` sólo acepta un punto que devuelva `FEParamGetPtosVenta`, y sin punto `ArcaInvoicingServiceDefinition.IsCompleteAsync` no deja activar. El manual 4.8 dice que el método devuelve los puntos «gestionados previamente por la CUIT emisora» y no trata homologación aparte | Paso 5 de la guía de homologación. Si la lista viene vacía, entra la tarea V4 |
| AUD-02 | Host descartado. Emisor pendiente. DER bajo | El manual 4.8 publica `wswhomo.afip.gov.ar`. El 20/12 `wswhomo.arca.gob.ar` y `awshomo.arca.gob.ar` no resolvían y los `afip.gov.ar` configurados sí. La comparación del emisor por CN no valida la cadena, pero WSAA rechaza un certificado que no emitió ARCA, así que no hay riesgo de suplantación. WSASS entrega PEM | Al subir el `.crt`, comparar el CN real con `Arca:Testing:IssuerCommonName` |
| NV-01 | Defecto confirmado. Media | La prueba del padrón propio guarda la condición frente al IVA aunque la constancia traiga errores (`ArcaRegistryServiceDefinition.cs:29-32`, `ArcaRegistryCompanyService.cs:37-38`). La conexión queda activa y la emisión falla después con `IssuerNotRegistered` | Tarea V1, con la prueba `The_connection_test_does_not_save_the_company_vat_condition_from_a_constancia_with_errors` |
| NV-03 | Pendiente de evidencia | La constancia es obligatoria. Si el padrón de homologación no conoce la CUIT personal, la prueba falla y la conexión no se activa | Paso 5 de la guía |

AUD-14 no afecta H01, que opera con la propia CUIT. En H04, `Represents()` deja pasar un token sin relaciones legibles a propósito («decide ARCA») y la prueba de `wsfe` usa `FEDummy`, que no lleva `Auth`. La elección del punto de venta sí usa una llamada autenticada en nombre de la empresa, así que una delegación inexistente frena la activación. El control negativo de H04 tiene que usar una llamada con `Auth`.

## Hallazgos por área

Severidad «auditoría → verificación». La prueba nombrada falla hoy si el defecto existe.

### Conexión, padrón y facturación

| ID | Veredicto y motivo | Severidad | Evidencia en el código | Tarea y cierre |
| --- | --- | --- | --- | --- |
| AUD-03 | Parcial. Una sociedad sin errores y sin impuestos 30 ni 32 cae en consumidor final. La salida «no inferir» ya existe para constancias con errores (`ArcaRegistryPartySource.cs:36`). El manual no contrasta la condición con el padrón: el rechazo anunciado no tiene respaldo | Alta → Media | `ArcaCompanyDataPolicy.cs:20-36` | 06. `A_legal_entity_without_vat_or_monotax_is_not_inferred_as_final_consumer` y la regla en `arca.md` |
| AUD-04 | Parcial. Los tipos 51 a 54 existen (manual 4.8, p. 141, validación 10000/09) y están fuera de alcance a propósito (`arca.md`, «Fuera de alcance»). No afecta a quien emite A común ni a monotributo | Alta → Media | `ArcaVoucherTypes.cs:34-42` | 22. Decidir cómo se sabe que el emisor está encuadrado, secuencia propia, leyenda en el PDF y homologación |
| AUD-05 | Parcial. Pesos fijos, sin tributos ni actividades, a propósito. Falso que `CanMisMonExt` sea obligatorio en pesos: el manual (p. 71) pide no informarlo o informarlo con N | Alta → Baja hoy | `ArcaVoucherRequestPolicy.cs:19,60-63,97` | Diseño de la forma v2 del comprobante antes de 17, 21 y 22 |
| AUD-06 | El recorte con «…» de la razón social y el domicilio del emisor es real y contradice la RG 1415 y la regla del receptor. La superposición en la nota de crédito no ocurre: el texto entra en su columna | Media → Media | `ArcaFiscalPdfRenderer.cs:187-188,304-310` | V2. `The_issuer_name_and_address_are_printed_whole_without_ellipsis` |
| AUD-07 | Alcance documentado: nota de crédito total sólo de una factura propia | Crítica → Media | `ArcaVoucherService.cs:88-102` | 22, con saldo bajo lock y prueba concurrente |
| AUD-08 | Parcial. Ningún plan nombra `wsfecred`. La línea citada es otra: con concepto 1 el vencimiento del pago se rechaza, no se borra (`ArcaVoucherOrderPolicy.cs:77-78`). Monto mínimo vigente: $ 5.549.862 desde el 14/04/2026 | Alta → Media | Ídem | 07 (fila de `wsfecred`) y 23 |
| AUD-09 | Parcial. Una respuesta de más de 512 KiB se informa como «no disponible». Con WSFEv1 y la constancia no ocurre | Alta → Baja | `SoapEnvelope.cs:47-48,91-105` | Al abrir cada familia. `A_response_larger_than_the_limit_is_too_large_and_not_unavailable` |
| AUD-10 | Confirmado, menor. Se puede elegir un punto CAEA: el desplegable muestra su tipo, pero el punto guardado no, y ARCA lo rechaza sin duplicar. La conciliación no compara IVA ni asociados | Media → Baja | `ArcaInvoicingSetupService.cs:53`, `ArcaReconciliationPolicy.cs:23-30` | V5 para el punto. 22 y 24 para la conciliación |
| AUD-11 | Decisión vigente (ADR 0023 §6). El plan de agro sí la contradice al proponer dos CUIT | Crítica → Media | `ArcaConnectionConfiguration.cs:11-13` | D-02 antes de 05, 19 y 21 |
| AUD-12 | Decisión vigente (ADR 0028 §2): la emisión entra por formularios | Crítica → Media | Único consumidor: `ArcaStructuredRecordIssuer` | ADR antes de 15 y del tercer tramo |
| AUD-13 | Parcial. El ticket es SOAP. Falso que una familia no pueda usar datos de otra: `IArcaPartySource` e `IArcaCompanyProfileSource` lo hacen | Alta → Media | `ArcaTicketOutcome.cs:11` | ADR sectorial y 26 |
| AUD-14 | Parcial. Ver arriba. La Clave Fiscal de la plataforma en la configuración es decisión del titular (D-03) | Alta → Media en H04 | `ArcaAccessTicketProvider.cs:97-103` | 05, con control negativo autenticado |
| AUD-15 | Parcial. El robot da de alta su propio punto de venta, como pide el canon (`arca.md`, O10, y ADR 0031). Lo viejo es el comentario | Alta → Baja | `ArcaPointOfSaleRobotStep.cs:11-13` | V5, corregir el comentario |
| AUD-18 | Parcial. La reserva no se renueva. Cada paso exige el fence y el número y la huella se guardan antes del CAE, así que no salen dos números. Pero con la reserva vencida durante un pedido, la respuesta de ARCA se descarta sin aviso (el resultado de `CompleteAsync` se ignora antes del log) y otro host podría rechazar un comprobante que ARCA autorizó (corrección de R1) | Alta → Media con más de una réplica | `ArcaVoucherStore.cs:242`, `ArcaVoucherProcessor.cs:157-158` | V6, antes de más de una réplica |
| AUD-19 | Límite documentado (ADR 0031): cupos por host y espera de hasta una hora | Alta → Media | `ArcaRetrySchedule.cs:12` | 28, procedimiento ante indisponibilidad |
| AUD-33 | Confirmado. La CUIT inexistente se reconoce por el texto «no existe» | Baja → Baja | `ArcaRegistryClient.cs:45-46` | Capturar el fault real en 03 y corregir en V5 si difiere |
| AUD-36 | Confirmado. No hay bandeja de comprobantes: la revisión vive en la respuesta (ADR 0028) | Baja → Baja | `routes.tsx:213-214` del front | 15, 16 o 28, con tablero |
| AUD-38 | Parcial. `d.results)` es un residuo de un comando, sin secretos. El orden del pedido ya se prueba contra el manual, pero no hay WSDL congelado | Baja → Baja | `ArcaVoucherClientTests.cs:54-71` | El titular decide borrar el residuo. Instantáneas de WSDL en 07 |

### Asistente, WhatsApp y documentos

| ID | Veredicto y motivo | Severidad | Evidencia | Tarea y cierre |
| --- | --- | --- | --- | --- |
| AUD-16 | Parcial. El worker no puede autorizar algo distinto de lo encolado: al encolar se fija el comprobante y antes de reenviar se compara la huella. El hueco está entre la vista previa y el encolado: la fecha vacía, la conexión, el punto de venta y la clase se recalculan, y el «¿La emito?» no vence. Los datos de un cliente de «Clientes» y «precios con IVA» quedan congelados en la respuesta. El receptor escrito por su CUIT («Otro») se vuelve a consultar en el padrón al encolar, con la caché de 10 minutos: su condición puede cambiar la clase y el total (corrección de R1) | Crítica → Media, Alta con NV-04 | `ArcaVoucherService.cs:61-77`, `ArcaStructuredRecordIssuer.cs:31,51`, `ArcaVoucherStore.cs:140,153` | V3 |
| AUD-17 | Parcial. Cargar la factura no pide `arca.issue` y el vínculo no vence, a propósito (`arca.md`, `formularios.md`). Existe la aprobación previa | Crítica → Media | `WhatsAppAssistantAccessPolicy.cs:39-41` | D-05, luego AS5 y AS6 |
| AUD-20 | Parcial. Un PDF confirmado como respuesta sigue la retención de su respuesta. Falta un archivo fiscal de recibidos con plazo propio | Media → Media | `PrivateFileCleanupService.cs:20-44` | 09 |
| AUD-21 | Alcance ya escrito en el plan del asistente. H03 usa el formulario de WhatsApp, no la conversación | Crítica → Alta como alcance | `FormConversationPolicy.cs:35,39` | 12 |
| AUD-22 | Parcial. Los estados están separados, pero AS3 ya planifica la revisión compartida | Crítica → Media | `WhatsAppChatLoadsController.cs:26,31` | 13 |
| AUD-23 | Parcial. Adjuntar en Inicio exige diseñar formularios, decisión conocida que AS4 cambia. La bandeja no tiene subida web. Falso que Inicio no tenga audio (`AiAssistantController.cs:91`). Las capacidades citadas no existen | Alta → Media | `BusinessFormAttachmentReader.cs:20-22` | 14 y 09 |
| AUD-24 | Parcial. Las cuotas son configuración, no constantes. El tope de 16 herramientas es una constante compilada y WhatsApp ya usa 15 o 16: es Alta al abrir AS6. Una acción por turno y las aclaraciones sin cifras son decisiones (ADR 0034) | Alta → Media | `AiAssistantCapabilityCatalogPolicy.cs:36` | AS2, AS6 y 16 |
| AUD-25 | Parcial. Tres de los cuatro puntos son decisiones documentadas y AS5 trata la ventana de 24 h | Alta → Media | `FormCatalogOfferPolicy.cs:26` | AS5, AS2 y 16 |
| AUD-26 | Parcial. No hay lector de QR y documentos y audio sólo usan OpenAI. Falso que se pierdan páginas en silencio: más de 10 se rechazan | Media → Baja hoy | `FormDocumentPreparationPolicy.cs:51` | 14 y 10 |
| AUD-27 | Parcial, inferencia. La lectura va sin herramientas y como datos. El SSRF por QR es hipotético porque no hay lector | Media → Baja | `inteligencia-artificial.md` | 10 y 14 |
| AUD-28 | Parcial. Código de una carga conversacional que todavía no se ofrece. En Factura la clase y los totales se derivan, no se guardan | Media → Baja | `FormConversationProposalPolicy.cs:28,137-174` | 12 |
| AUD-29 | Ausencia de una función no construida | Crítica → Media | Sin entidad de recibidos | Decidir el módulo dueño antes de 09 y 10 |
| AUD-35 | Omisión del plan: Mis Comprobantes, Portal IVA y SICORE no tienen servicio web | Media → Baja o Media | Ningún plan los nombra | D-07, fila nueva del tercer tramo |

### Agro y otros organismos

| ID | Veredicto y motivo | Fuente | Tarea |
| --- | --- | --- | --- |
| AUD-30 | Parcial. WSLSP cubre bovino, porcino y avícola. El par compra y cuenta de venta del consignatario es real. El método de ajuste del WSDL es `generarAjuste`. SIOCAL reemplazó a RUCA, pero el servicio sigue usando `nroRUCA`. AG1 no promete ovinos | WSLSP 2.0.6 §4.5 y §4.7, WSDL de homologación, Res. SAGyP 50/2025 | 19, partida en entregas |
| AUD-31 | Parcial. WSLSG y WSCPG no son servicios aparte: sus operaciones están en el WSDL de WSLPG. SISA cambia las retenciones (RG 4310, Anexo II) y AG4b no lo nombra | WSDL de homologación de WSLPG | 21 |
| AUD-32 | Parcial. Una carta de porte vencida sin resolver frena la siguiente (error 2002). Falta la alerta antes del vencimiento | WSCPE 2.2.3 §2.7 | 21 |
| AUD-34 | Parcial. El cierre del DT-e existe y AG2a lo trata. El bloqueo del origen está documentado sólo para el «sin arribo». El plazo general queda pendiente | Res. SENASA 192/2015, art. 2, punto V | 20 |
| AUD-37 | Parcial. El remito con CAI no tiene servicio web ni CAE, y la conformidad no tiene que ser electrónica. El COT es de otro organismo | RG 5678/2025, RN ARBA 31/19 | Fila nueva del catálogo. El COT requiere decisión del titular |

## Problemas nuevos

| ID | Severidad | Qué pasa | Evidencia | Tarea |
| --- | --- | --- | --- | --- |
| NV-01 | Media | Ver «Lo que puede frenar H01» | `ArcaRegistryServiceDefinition.cs:29-32` | V1 |
| NV-02 | Baja, pendiente fiscal | El PDF imprime el domicilio fiscal del padrón y la RG 1415 pide el comercial | `ArcaFiscalDocumentPolicy.cs:64-65` | 06 |
| NV-03 | Pendiente de evidencia | Ver «Lo que puede frenar H01» | `Required: true` en la constancia | 03 |
| NV-04 | Alta en el pase a producción | Un «¿La emito?» pendiente sobrevive a un cambio de conexión. El encolado usa la conexión vigente: un botón viejo de Homologación puede emitir en Producción | `ArcaVoucherService.cs:61` | V3 |
| NV-05 | Media | La vista previa no muestra ambiente, CUIT emisora ni punto de venta, en la app ni en WhatsApp, aunque el plan lo exige | `ArcaInvoiceIssuePolicy.cs:73-79`, `IssueConfirmDialog` del front | V3 |
| NV-06 | Media | El diálogo de la app puede usar como vista previa un total consultado mucho antes y mostrar la fecha de otro día | `useEntryEditor.ts:72-75,160-161` del front | V3 |
| NV-07 | Pendiente de evidencia | Con la regla «Cuando se aprueba», una respuesta de la app se encola al aprobar, con la fecha y la clase de ese día, sin volver a preguntar | `FormIssueActionService.cs` | Revisar en 04 la pantalla del aprobador |

Hasta cerrar V3, en H03 se completa «Fecha», se confirma el mismo día y se contesta «No emitir» a todo «¿La emito?» pendiente antes de cerrar o reconectar el laboratorio.

## Escenarios, tareas y decisiones

**Escenarios.** Son 45, numerados sin huecos. Unos seis repiten un caso (35 y 36; 25, 27 y 39; 16 y 17; 42 con AUD-16; 34 con parte del 45; 15, 18, 19 y 23 con WSLSP), así que hay 38 o 39 casos distintos. Ocho son posibles hoy con la app o el formulario de WhatsApp (02, 07, 14, 32, 33, 41, 43 y 44). Diez requieren código nuevo de canal o asistente (01, 09, 10, 13, 35, 36, 37, 39, 42 y 45). Veintidós requieren familias o regímenes nuevos. Cinco requieren una decisión de producto (28, 30, 34, 38 y 40). Los escenarios 05, 11, 30, 33, 34 y 45 no tienen tarea y se suman al catálogo cuando se decida su alcance.

**Tareas.** Las 28 tareas de entregas figuran en el anexo 04 con la misma numeración. Las críticas válidas pasaron al plan: la 03 depende del punto de venta, la 05 necesita un control autenticado, las 19, 21, 22, 24 y 27 se parten antes de programar, la 28 depende de V3 y falta una fila para el ADR de AB-145. Son inválidas las críticas a la 07, la 12, la 13, la 26 y la de que la 21 omite WSLSG.

**Identificadores corridos.** El anexo 04 (apartados 16, 17 y 19 y el anexo final) cita mal la mayoría de los AUD. Por ejemplo, «AUD-09» por el fail-open de `Represents()`, que es AUD-14, y «AUD-13» por `Scope = 1`, que es AUD-11. Las tareas de este documento usan los identificadores de las fichas de los anexos 02 y 03.

**Decisiones D-01 a D-10.** Piden al titular D-01 (ADR de AB-145), D-02 (una conexión por instalación), D-03 (Clave Fiscal de la plataforma), D-05 (tope de emisión por WhatsApp), D-06, D-07 (Mis Comprobantes y Portal IVA), D-08 (proveedores de IA para documentos y audio) y D-09 (convenios). D-04 se puede diferir y D-10 ya está decidido en el catálogo. Ninguna frena H01 a H03.

## Revisión R1 de Antigravity

[R1](2026-12-20-antigravity-arca-r1.md) revisó esta verificación, el plan corregido y V1 y V2, y confirmó los descartes de AUD-02 (host), AUD-05 (`CanMisMonExt` en pesos), AUD-06 (nota de crédito) y AUD-31 (WSLSG y WSCPG). Veredicto del coordinador sobre cada punto, contrastado con el código el 21/12:

| ID | Veredicto | Qué se hace |
| --- | --- | --- |
| R1-01 | Confirmado. `ServiceRows.tsx` del front ignora `failureCode` y siempre dice «ARCA rechazó la consulta» | V1, en el front: un texto por código conocido y el genérico como respaldo |
| R1-02 | Confirmado en parte. Una empresa sin IVA ni monotributo pasaba la prueba y fallaba recién al emitir. No se suma `errorConstancia` como bloqueo general: según el anexo 5.3 del manual de la constancia sus validaciones (domicilio incompleto, actividad sin actualizar, entre otras) no deciden la condición, y el caso que importa lo cubre la inscripción. Una renovación con la constancia en error no promueve el certificado nuevo y el vigente sigue: es lo buscado, se documenta en la regla | V1: la prueba de Facturación falla con `Arca.Invoicing.IssuerNotRegistered` si la empresa no puede facturar |
| R1-03 | Confirmado. Con un encabezado muy alto, la tabla puede quedar sin renglones en la primera hoja y el último renglón puede pisar los subtotales | V2 |
| R1-04 | Confirmado. Anterior a V2: la condición 16 del receptor y unos ingresos brutos largos salen de su columna | V2 |
| R1-05 | Confirmado. En Homologación los pasos nombran pantallas de Producción y el enlace va a WSASS sin sesión de clave fiscal | Arreglo del front antes de que el titular siga la pantalla |
| R1-06 | Aceptado como diseño: vencimiento contra el momento de la confirmación, fecha fijada, receptor por CUIT en el sello, volver a preguntar en la app, «Cuando se aprueba» con la vista previa para quien aprueba y datos neutros en Formularios | V3, antes de programarla |
| R1-07 | Aceptado: V4 sólo sin puntos elegibles para CAE y con el ambiente comprobado bajo el lock; la 04 depende de V2 y V5; filas 30 y 31 para AUD-35 y AUD-37; la 22 no espera a la 17 ni a la 18; el dueño de los recibidos se decide antes de la 09 | Plan de entregas |
| AUD-16, AUD-18, AUD-10, AUD-24 | Correcciones aceptadas en las filas de arriba | V3, V6, V5 y AS6 |
| H04 | Aceptado: el control negativo va antes de autorizar `wsfe` para la empresa, y hay que esperar la ventana de 10 minutos de WSAA | Guía de homologación, sección 7 |

Pendientes de evidencia en H01: que homologación responda 602 (lista vacía) a una CUIT personal, que acepte en `FECAESolicitar` un punto de venta que no devuelve `FEParamGetPtosVenta` (V4 depende de eso y R1 no da una fuente oficial) y el CN real del emisor de WSASS. El manual de la constancia v3.7 (04/07/2025) define `errorRegimenGeneral` y `errorMonotributo` como errores para emitir la constancia de cada régimen, no como algo que traiga todo contribuyente: si la constancia propia de un responsable inscripto o un monotributista los trae en H01, se revisan V1 y B3. Ese manual publica `awshomo.arca.gov.ar`, que el 21/12 tampoco resolvía.

