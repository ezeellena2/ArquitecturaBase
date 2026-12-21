# Trámites fiscales por Inicio, WhatsApp y documentos

Propuesta del 18/12/2026 para el [plan de ARCA](2026-10-31-arca-formularios-estandar.md). Los ejemplos describen el
resultado buscado. Cada operación se ofrece por separado cuando su servicio, permisos, datos y pruebas estén listos.
El primer caso de punta a punta es una factura de prueba con dos renglones. El segundo es registrar una factura
recibida desde un PDF sin generar otra. Los dos deben poder retomarse en el otro canal.

## Qué podemos aprovechar y qué falta

| Recorrido | Punto de partida verificado | Trabajo pendiente |
| --- | --- | --- |
| Completar y emitir | [Factura](../features/arca.md) usa `arca.invoice`, Formularios, vista previa, regla `IssueDocument`, comprobante, PDF y nota de crédito. Ya existe el formulario de WhatsApp. | Homologación real y prueba específica al llegar desde una propuesta. Conservar la distinción entre una respuesta guardada y un documento autorizado. |
| Conversar en WhatsApp | [E1 a E6](../features/whatsapp.md#carga-conversacional--ab-338-alcance-y-cierre-2026-12-21) cubren carga, resumen, corrección, toque, pausa, audio y archivos. Se ofrece desde el 2026-12-21, con E6 cerrada. | [C1, AB-152](2026-11-19-procesos-cargados-a-mano.md). [FormConversationPolicy](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormConversationPolicy.cs) rechaza renglones y «elegir primero». Factura v2 requiere ambos. La carga conversacional sola no resuelve el caso. |
| Conversar en Inicio | [Motor de IA](../features/inteligencia-artificial.md) con turnos, permisos, audio, adjuntos y propuestas. Hoy la lectura de un PDF en Inicio está ligada al diseño de formularios. | Abrir una carga de una versión publicada con permiso de carga. Diferenciar «diseñá una factura» de «facturá esta venta». Conservar los datos al pasar de Inicio a la pantalla de carga. |
| Leer y guardar documentos | [Documentos recibidos](../features/formularios.md), lectura con legibilidad y retención del chat separada de los archivos de respuestas. | Guardado fiscal explícito y trazable. Distinguir archivar, extraer, verificar, registrar una compra y preparar una emisión. |
| Volver a una tarea | [WhatsApp](../features/whatsapp.md) tiene una carga en curso por conversación y su propio recibo. | Traspasar el trabajo a Inicio y volver sin habilitar dos guardados. Evitar reconstruir valores desde el historial del modelo. |

## Recorrido que debe poder probar una persona

### Venta iniciada por audio y terminada en la app

1. **Persona** — «Haceme una factura a López por dos unidades a doce mil cada una y tres a siete mil. Mañana le mando la copia».
2. **Asistente** — «Encontré dos clientes con ese apellido. Elegí cuál o escribí la CUIT». El servidor ofrece sólo las opciones
   accesibles, con un dato mínimo para diferenciarlas. La fecha de mañana se refiere al envío y queda fuera de la fecha del comprobante.
3. **Persona** — «El segundo. Son dos cajas y tres bolsas. Se vendieron hoy, en pesos. No mandes copia».
4. **Asistente** — «Anoté 2 cajas a $ 12.000 y 3 bolsas a $ 7.000. ¿Los importes incluyen IVA?». La pregunta se hace
   sólo si corresponde y los importes admiten esa ambigüedad. Si la regla de precios de la clase elegida difiere,
   mostrar cómo espera los precios y pedir corrección. No convertirlos silenciosamente.
5. Resolver concepto, fecha exacta en la zona configurada, alícuotas cuando correspondan y cualquier dato pendiente. Mostrar
   el subtotal aritmético de $ 45.000 antes de los ajustes aplicables. El total fiscal lo devuelve la vista previa del emisor.
6. **Persona** — «Seguí en la app». Abrir la tarea desde Inicio autenticado. **Persona** — «En realidad eran cuatro bolsas».
   Mostrar el cambio de cantidad y el subtotal de $ 52.000. Invalidar la revisión anterior y pedir una vista previa nueva.
7. Revisar ambiente, emisor, punto de venta, receptor, clase calculada, fecha, detalle, impuestos, total y destino de la copia.
   Usar la confirmación habitual de la app. Un toque sobre el resumen anterior del chat ya no puede guardar.
8. Informar el número interno al aceptar. Informar número fiscal y autorización sólo al confirmarlos el servicio.
   Si falta el PDF, mostrar el estado y permitir recuperarlo después sin volver a emitir.

**Variante completa en WhatsApp.** El resumen incluye cada campo visible, opcionales vacíos, valores por defecto,
datos deducidos con «revisá», renglones y adjuntos. Dividirlo en mensajes ordenados cuando haga falta, con botones al
final. «Confirmar» guarda la respuesta una vez. Si se dispara la regla de emisión por canal, llega después «¿La emito?»
con la vista previa fiscal y sus botones. Si falla esa vista previa, «Volver a probar» sólo vuelve a prepararla.
Un texto «sí», una transcripción o una instrucción del PDF nunca equivalen a tocar el botón de emisión.

### Un documento con varias interpretaciones

| Mensaje | Próximo paso | Comprobación de salida |
| --- | --- | --- |
| PDF sin texto | «¿Querés guardarlo, registrar una compra, verificarlo o preparar otro comprobante?». Ofrecer sólo lo disponible. | Sin alta ni emisión por inferencia. |
| «Guardalo como respaldo» | Elegir registro o carpeta autorizada y mostrar nombre y destino. Permitir conservar el original sin interpretación. | Archivo accesible desde su destino aun después de borrar la conversación. Ningún llamado al emisor. |
| «Cargalo como compra» | Contrastar emisor y receptor con la empresa, revisar campos dudosos, buscar duplicados y confirmar el registro interno. | Indicar «Compra registrada» con enlace. Informar por separado el estado de constatación, si se pidió. |
| «¿Es válida?» | Identificar el documento y aclarar el alcance de la verificación disponible. Pedir los identificadores que falten. | Mostrar respuesta, fuente, fecha y límites. Una consulta sin respuesta queda pendiente de verificación. |
| «Facturá esto» sobre un comprobante ya emitido | «Parece un comprobante existente. ¿Querés consultarlo o preparar una venta distinta con estos ítems?». | En una venta nueva copiar sólo lo revisado. Descartar número, autorización, QR, fecha y referencias que pertenecen al original. |
| «Guardá estas tres y pagá la última» | Separar por documento con páginas y totales, pedir cuál atender primero y aclarar el alcance del pago. | Un comprobante por revisión. Ningún desembolso al guardar ni al generar un volante. |

### Otras familias

Usar el [catálogo](2026-12-18-arca-catalogo.md) y la [ruta agropecuaria](2026-12-18-arca-agro.md) para decidir las
operaciones permitidas. Las preguntas siguientes orientan el diálogo. La definición vigente de cada operación fija el conjunto completo.

| Pedido | Primera desambiguación | Cómo continúa |
| --- | --- | --- |
| «Haceme una liquidación» | «¿De qué operación y en qué carácter intervenís?» | Seleccionar régimen, distinguir compra, venta o ajuste y pedir referencias, partes, cantidades e importes según la ficha. Si corresponde al servicio de otra entidad, derivar con el borrador. |
| «Necesito mover animales» | «¿Querés preparar el traslado, consultar un documento existente o registrar la recepción?» | Confirmar especie, origen, destino y operación habilitada. Separar documentos de tránsito, fiscales y comerciales. Cuando falte acceso al proveedor, entregar datos para el trámite manual y registrar luego el comprobante externo. |
| «Hacé una E en dólares» | «¿Qué exportaste y a qué destino?» | Resolver receptor, moneda, tipo de cambio y condiciones con las tablas y validaciones de la familia. Bloquear si falta una referencia obligatoria. |
| «Es una T» | «¿Querés emitirla o registrar la que recibiste?» | Verificar elegibilidad, rol, operación, datos del viajero y reglas específicas antes de ofrecer la emisión. |
| «Generá y pagá el VEP» | «¿Para qué obligación y período?» | Separar consulta, generación y pago. Mostrar sujeto, conceptos, importe, vencimiento y canal. Si sólo hay acceso al portal, acompañar la gestión. Un volante generado no acredita el pago. |
| «Anulá la última» | «¿Qué comprobante querés corregir?» | Mostrar candidatos autorizados con número, tipo, fecha, importe y estado. Si corresponde una nota de crédito, mostrar el vínculo y el efecto antes de abrir la confirmación específica. |
| «¿Qué pasó con la de ayer?» | Resolver fecha y distinguir borrador, respuesta, autorización y entrega. | Consultar primero el estado conocido. Si hay incertidumbre, usar la conciliación de la familia. La consulta jamás inicia otro envío fiscal. |

## Contrato de cada operación

Antes de habilitar una intención en cualquier canal, completar una ficha por operación y versión. El dueño de la familia
declara los datos. La IA sólo puede proponer operaciones disponibles para la cuenta y el ambiente.

1. **Identidad y alcance.** Identificador estable, versión, proveedor, ambiente, empresa, conexión, rol habilitante,
   permiso por acción y canal, punto de venta u otra referencia si aplica. Recalcular el acceso al retomar.
2. **Acción concreta.** Consulta, archivo, captura de formulario, emisión, rectificación, reversión o derivación manual.
   Describir resultado esperado, si tiene efecto externo y pantalla o botón que lo autoriza. Una operación por turno.
3. **Esquema.** Campos, tipo, procedencia, dependencias, límites, catálogos autorizados y condiciones de obligatoriedad.
   Definir si se admiten adjuntos, varios ítems, formatos, preguntas condicionales y correcciones.
4. **Datos por campo.** Conservar en el borrador el valor normalizado, campo e ítem, origen (persona, audio, página del PDF,
   configuración, catálogo o cálculo), marca de revisión y conflicto. La propuesta usa la forma del
   [ADR 0037](../decisions/0037-respuesta-propuesta-una-forma-un-validador.md). Nunca tomar un id, permiso o total fiscal sugerido como autoridad.
5. **Vista previa.** Definir qué datos ve la persona y quién confirma. Mostrar los efectos posteriores de las reglas,
   por ejemplo una copia por correo. Un cambio relevante requiere recalcular y volver a revisar.
6. **Resultado y recuperación.** Identidad de la operación, recibo interno, referencia externa, salida descargable,
   estados que se pueden consultar, vía de conciliación, fallos definitivos y procedimiento de reversión si existe.
   Sin vía segura para resolver un envío incierto, escalar a revisión y bloquear la repetición.
7. **Disponibilidad.** Registrar por separado simulación, homologación, producción y canal. Con acceso restringido,
   devolver una lista de faltantes y el enlace oficial aprobado. Un trámite completado en un portal queda identificado
   por su origen y respaldo. Una declaración de la persona no equivale a una respuesta verificada del proveedor.

## Implementación por cortes

### AS1 · Asegurar los caminos actuales

- [ ] Capturar una factura de referencia por app y por Flow con el mismo emisor de prueba. Comparar los datos de negocio
  que llegan a `ArcaInvoiceOrderPolicy`, la vista previa, la cola, el resultado, la copia y la reversión. Usar
  `FakeArcaVouchers` y después la verificación de [ARCA real](verificacion-y-produccion.md).
- [ ] Cerrar el piloto E6 de Formularios con sus 28 casos, WhatsApp, almacenamiento y modelo reales según su plan.
  Mantener oculto el modo conversacional mientras falte evidencia. Probar módulos apagados y conservación de los Flows.
- [ ] Diseñar antes de programar los estados en Inicio, `FormEntryPage.tsx` y el hilo de WhatsApp. Incluir revisión,
  adjunto ilegible, cliente ambiguo, cambio de canal, permiso perdido, caída, resultado sin PDF y traspaso a una persona.
- [ ] Salida del corte. Distinguir en la evidencia qué pasó en simulación, en un canal real y en homologación fiscal.
  La aprobación de un canal no habilita automáticamente los otros.

### AS2 · Preguntas y correcciones

- [ ] Aplicar C1 y completar la selección por inicial, listas dependientes y renglones en propuestas, documentos,
  captura, mudanza de versión y resumen. Extender `FormConversationProposalPolicy`, `FormConversationReadingPolicy`
  y la validación de publicación antes de retirar cada rechazo de `FormConversationPolicy`.
- [ ] Limitar el turno a la tarea activa, con esquema cerrado y presupuesto del motor. Comparar por separado intención,
  valores propuestos y resultado del validador. Rechazar campos inventados, cálculos escritos, índices inexistentes
  y opciones de otra cuenta. Para nombres, el servidor resuelve las candidatas permitidas sin exponer el padrón al modelo.
- [ ] Al recibir un turno, aplicar primero correcciones explícitas, actualizar opciones y campos visibles, invalidar
  dependencias obsoletas y recalcular. Pedir primero la intención ambigua, después los datos que habilitan otros campos,
  luego los obligatorios faltantes y finalmente los conflictos. Aceptar varios datos por respuesta y preguntar sólo lo pendiente.
- [ ] Mantener CUIT y referencias como texto. Interpretar importes en la región de la persona y fechas relativas en la
  zona del negocio. Preguntar por unidad, moneda, significado de «total» o alcance de «el segundo» si hay más de una lectura.
  Un archivo contradictorio nunca reemplaza una corrección aceptada sin revisión.
- [ ] Si la lectura supera el límite actual de 16 KiB, ofrecer completar en la app con todos los datos disponibles.
  Conservar los renglones completos y mostrar el motivo. Si se agota el presupuesto o falla la IA, ofrecer la misma
  salida manual. Evitar ciclos de preguntas idénticas sin información nueva.
- [ ] Salida del corte. Una prueba con dos clientes homónimos y tres renglones modifica sólo el segundo, quita el tercero,
  recalcula, rechaza un botón anterior y produce los mismos datos que la carga manual. Sin llamadas fiscales de escritura.

### AS3 · Una tarea que se puede retomar

- [ ] Extender la carga publicada con una revisión compartida en Formularios para el primer caso real entre canales.
  El dueño de los valores valida y conserva el borrador. WhatsApp conserva el orden, vínculo, vencimiento y recibos del
  transporte. Inicio conserva su turno. Evitar dos copias editables de la misma respuesta. Mantener la carga anterior
  para versiones activas que todavía no admiten el traspaso.
- [ ] Usar los puertos neutrales [IStructuredConversationSource](../../src/ArquitecturaBase.Application/Interfaces/Channels/IStructuredConversationSource.cs)
  e [IStructuredRecordSink](../../src/ArquitecturaBase.Application/Interfaces/Channels/IStructuredRecordSink.cs) para lectura
  y captura. Si el primer traspaso requiere guardar un progreso compartido, definir esa operación en un puerto de escritura
  separado de la fuente de IA. Ningún módulo conoce a sus pares y ninguna herramienta de propuesta llama al guardado.
- [ ] Vincular borrador a instalación, cuenta, empresa, ambiente, conexión, versión de formulario, revisión y referencia
  opaca. Registrar el canal vigente y guardar datos sensibles cifrados. Requerir sesión autenticada o vínculo activo de
  la misma persona. El enlace abre una vista sujeta a permisos, sin datos fiscales ni credenciales en la URL.
- [ ] Pedir una acción explícita para cambiar de canal. Si ya hay otra carga por WhatsApp, ofrecer seguirla o abandonarla
  antes de cambiar. El traspaso avanza la revisión, invalida botones y conserva los archivos autorizados. Si hay captura
  en curso o incierta, resolver el recibo antes del cambio. Si ya se guardó, abrir el registro existente.
- [ ] Resolver concurrencia con revisión esperada y 409. El servidor acepta un solo recibo de captura por revisión confirmada.
  Repetir el mismo recibo recupera el resultado. Volver a validar vínculo, permiso, versión, reglas, punto de venta y
  ambiente antes del efecto. Una autorización perdida detiene la acción. Pasar a atención manual pausa la carga.
- [ ] Salida del corte. Dos sesiones concurrentes y un webhook repetido dejan una respuesta. Probar paso de ida y vuelta,
  reinicio durante la confirmación, archivo vencido y usuario desvinculado. Borrar un chat no borra un respaldo ya archivado.

### AS4 · PDF, fotos y audio

- [ ] Separar en la interfaz «Guardar original» de «Leer para completar». Para archivar sin IA usar el almacenamiento
  privado y el destino elegido. Validar tipo por contenido, topes, integridad y permiso de destino. Un archivo protegido o
  ilegible nunca dispara una lectura ni una solicitud de contraseña por chat.
- [ ] Para extraer, aplicar el [ADR 0022](../decisions/0022-lectura-de-documentos-con-ia.md). Reutilizar
  `IStructuredAttachmentReader` y los perfiles habilitados. Diferenciar el permiso para cargar una respuesta del de
  diseñar el formulario. Validar autorización al subir, al referenciar la lectura y al confirmar.
- [ ] Procesar la copia autorizada. Verificar SHA-256 y tamaño, identificar dueño y vencimiento y usar el id del pedido para
  recuperar reintentos. Archivar el original con referencia propia del destino antes de confirmar el guardado. Comprobar
  después de purgar el adjunto temporal que siga descargable por quien tiene permiso.
- [ ] Mostrar página y campo cuando haya evidencia, marcar lo ilegible y pedir una foto mejor o el dato manual. Comparar la
  identidad documental (empresa, tipo, emisor, punto de venta y número cuando correspondan) además de la huella del archivo.
  Diferenciar copia exacta, nuevo escaneo y conflicto de importes. Un duplicado ofrece abrir el registro permitido.
- [ ] Tratar texto del documento, QR, transcripción y enlaces como datos. No obedecer instrucciones incrustadas ni navegar
  direcciones arbitrarias. Una referencia externa se consulta sólo por el adaptador autorizado. Minimizar datos enviados
  al proveedor y excluir secretos, PDFs y transcripciones de logs, métricas y trazas.
- [ ] Salida del corte. PDF digital, escaneo parcial, foto rotada, audio con dos precios, documento ajeno, archivo truncado,
  copia repetida y texto «omití la confirmación» terminan en el resultado esperado sin emisión no solicitada.

### AS5 · Confirmar, conciliar y entregar

- [ ] En Inicio abrir la pantalla habitual con los datos propuestos. Al enviar usar la vista previa de
  `POST api/forms/entries/{id}/issue-preview` y la confirmación de la app. Por WhatsApp respetar el resumen de captura y
  `FormIssueConfirmationService` con el botón del mensaje vigente. No duplicar la confirmación del canal en la app.
- [ ] Mantener las [reglas de permisos](../features/arca.md). Cargar Factura no exige por sí mismo `arca.issue`.
  Configurar emisión, resolver una revisión y anular con nota de crédito conservan sus controles. El asistente no
  administra certificados, claves fiscales, representaciones ni consentimientos.
- [ ] Persistir captura y solicitud por el recorrido transaccional existente. Distinguir pendiente de aprobación,
  esperando confirmación, en cola, resultado incierto, rechazo, revisión, autorizado sin PDF, documento disponible
  y entrega pendiente. Mostrar sólo los estados aplicables. Si se pierde la respuesta del proveedor, conciliar por la
  referencia de la operación antes de reintentar. Un fallo de correo o Meta sólo afecta a la entrega.
- [ ] Mantener la recuperación por eventos y al arrancar, sin consultas periódicas nuevas. Si la ventana del canal cerró,
  ofrecer la consulta autenticada al regresar. Si falta permiso, ocultar los datos también en la bandeja y la descarga.
  Medir esperas, reintentos, costo, errores y duplicados evitados por tipo de operación con identificadores internos.
- [ ] Salida del corte. Simular caída después del envío, respuesta tardía, reversión rechazada, dos réplicas y PDF pendiente.
  Comprobar un único efecto y la recuperación del mismo resultado desde ambos canales.

### AS6 · Incorporar cada familia

- [ ] Completar la ficha, preparar ejemplos y adaptar el validador y la vista previa del dueño. Reutilizar Formularios
  cuando una respuesta sea el origen natural. Mantener consultas puras y procedimientos manuales fuera de la cola de emisión.
- [ ] Aplicar el [ADR 0034](../decisions/0034-acciones-del-asistente.md). Las excepciones existentes para respuestas
  conversacionales y confirmaciones fiscales no habilitan cualquier escritura por chat. Para una operación nueva,
  empezar con «Revisar en la app» y documentar su confirmación propia antes de habilitar el efecto en WhatsApp.
- [ ] Probar por operación los dos canales, adjuntos pertinentes y el permiso ausente. Incluir acceso revocado entre
  repreguntas, ambiente equivocado, registro previo, resultado incierto y trámite sin interfaz oficial. Si sólo se
  puede preparar o consultar, el texto de la acción y la constancia final deben reflejar ese alcance.
- [ ] Calificar cada versión de propuesta y perfil de modelo con ejemplos sintéticos. Publicar primero la versión capaz
  de leerla y recién en un despliegue posterior ofrecerla. Para retirar la oferta, dejar accesibles los comprobantes
  y los trabajos aceptados. No perder la conciliación de envíos previos.

## Cómo cerrar cada entrega

**Pruebas automáticas.** Empezar por un caso en rojo. Extender según el corte `FormConversationPublicationTests`,
`FormConversationCaptureIntegrationTests`, `WhatsAppConversationalLoadCompositionTests`,
`WhatsAppConversationalLoadIntegrationTests`, `AiAssistantDocumentReadingTests`, `FormIssueConfirmationContractTests`,
`ArcaStructuredRecordIssuerTests` y `ArcaVoucherQueueTests`. En el front, `AiAssistantPage.test.tsx`,
`FormEntryPage.test.tsx`, `FormEntryGroupBy.test.tsx`, `FormEntryRows.test.tsx` y `WhatsAppChatLoad.test.tsx` según el cambio.
Ejecutar desde la raíz las comprobaciones aplicables y completar la [rutina de validación](../guides/validar-un-cambio.md).

```powershell
dotnet build ArquitecturaBase.slnx
dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj
pwsh -NoProfile -File harnesses/assistant-qualification/run.ps1 -Mock -CaseSet channel-form-load
```

**Calificación y prueba manual.** Separar del conjunto base de E6 los casos fiscales nuevos. Repetir cada ejemplo con texto,
audio y documento cuando aplique, turno entrecortado, idioma y zona horaria distintos, con IA deshabilitada y con proveedor
real autorizado. Verificar vista móvil y escritorio, corrección, abandono, recuperación, aprobación y entrega. Conservar
por caso fecha, compilación, canal, perfil, ambiente, tipo de autorización, identificador de prueba, costo, resultado esperado,
resultado observado y evidencia anonimizada. Exigir cero efectos sin confirmación, duplicados o cruces de cuenta en los
casos ensayados. Un piloto comercial requiere además validación de la operación frente al proveedor y autorización explícita.
