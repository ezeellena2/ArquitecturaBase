# Asistente: escenarios exclusivos de integración

Estos helpers crean cuentas y conexiones ficticias mediante contratos existentes del arnés.
El proveedor de coordinación consulta PostgreSQL real y verifica reserva confirmada y ausencia
de transacción durante el envío; nunca abre conexiones a proveedores externos.

La falla de confirmación se provoca dentro de la UoW real, una vez después de guardar para
comprobar rollback y recuperación en un scope nuevo. No usar este comportamiento en src.
Hereda [TestFeatures](../../AGENTS.md) y [las pruebas IA](../../../Modules/ArtificialIntelligence/AGENTS.md).

AiAssistantExecutionScenario permite abrir un segundo host con la misma composición y base para verificar reservas entre réplicas, o con servicios de más, como la copia después de una suba (I4). AiAssistantExecutionScenario y AiAssistantTestScenario crean turnos por el contrato HTTP de aceptación real; no inyectan ni reconstruyen perfiles de ejecución. Un seed que no va a ejecutar el motor (retención o coordinación doblada) no recibe un sello ficticio sólo para parecer una aceptación real.

AiAssistantContractCapture escribe bytes HTTP intactos del asistente de Inicio sólo con AI_ASSISTANT_HTTP_OUTPUT; no completa ni reescribe los cuerpos.

AudioTranscriptionHandler y AudioNormalizationFiles/Client son dobles técnicos sin red ni facturación; sus bytes ficticios prueban límites y preservación, nunca compatibilidad del codec real. El fixture común del coordinador permite Proposal o NormalizedAudio y sólo acredita coordinación, no persistencia PostgreSQL.

AiAssistantContinuationProviderDouble propone y elige lo observado en cada operación y guarda los pedidos para leer la historia que recibió el proveedor; no acredita un modelo real.

HomeAttachmentReader reemplaza el puerto neutral del dueño de los archivos para no importar otro módulo: deja adjuntar salvo a `Denied` (nada) y a `DocumentsDenied` (sólo planillas), rechaza lo que pasa de 10 MiB, lee los bytes («%PDF» con `pages=N`, las firmas JPEG y PNG, «DOCX» con su texto, «PK» como Excel y el resto como CSV) y rechaza `reject:<motivo>[:<tipo>]`. HomeAudioFiles guarda también esas copias en memoria, con WriteOnce, y se apaga (`IsAvailable`) para una instalación sin almacenamiento privado.

DocumentReadingHandler y DocumentReadingClient son los dobles de la lectura de documentos: guardan el cuerpo exacto o el pedido y responden lo que dice la prueba; sus bytes no califican un PDF ni una foto reales.

`StoppingExecutionService` (I12) envuelve la ejecución real de la copia que se apaga mientras prepara; el fixture del coordinador suma `WhilePreparing`, `DuringProviderCall`, `WhileClaiming`, `AdvanceError` y `ReleaseClosesTheTurn`.

`FailingReadAssistantSource` es una lectura cuya base falla siempre (`FictionalDbException`, I5).

`AiAssistantQueryRepository` arma el repositorio para un test que sólo lee o compone sus consultas: su outbox rechaza publicar (ADR 0039). `AiAssistantExecutionScenario` recibe al final la configuración del host, como la cola del asistente prendida.

`RaisedVersionAssistantSource` registra una versión ficticia de una capacidad, junto a la que se conserva (I4); rechaza toda llamada, y un turno sellado con la anterior nunca la corre.

`AiAssistantExecutionProviderHandler` responde también un estado o rechaza la conexión (`FailWith`, `RefuseConnection`), corre algo antes de responder una llamada (`BeforeAnswer`, I10), y `ProviderConnectionFailure` usa el handler del registro con una conexión que nunca llega (nombre, rechazo, TLS o plazo de conexión), sin red (I6).
