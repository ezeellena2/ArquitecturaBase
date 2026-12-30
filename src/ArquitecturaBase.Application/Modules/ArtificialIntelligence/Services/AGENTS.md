# Services: coordinación del motor y configuración de IA

En lecturas personales, enviá sólo el resultado acotado al proveedor del turno para que redacte la respuesta. Tras recibir datos sólo puede afinar la lectura en la misma conexión o responder. Excluí los resultados y la respuesta del historial del modelo.

[Módulo](../AGENTS.md) y [motor y propuestas](../../../../../docs/features/inteligencia-artificial.md#motor-único-y-propuestas-por-canal--etapa-5).

- Execution coordina. Observation valida resultados de precargas y acciones.
- Dispatch usa una UoW por escritura. Verifica fence, vigencia y acceso. Complete verifica fuentes y arma el JSON final. Response reconstruye lo guardado. Fail conserva la certeza del fallo. Claim, BeginProviderStep y RecordProgress también avisan al terminar.
- El aviso de cierre usa el outbox en la misma UoW (ADR 0039). Reenvía ChannelId, RequestId y ChannelConversationId. Reiterar un cierre repite el aviso.
- Inicio verifica alias, selección y permiso. No mezcles evidencias externas con propuestas o lecturas privadas. Servidores remotos en una tanda (M11). Solo una lectura local exclusiva admite repetir con igual familia, selección y permiso. Guardá versión y tratá el resultado como dato no confiable.

## Referencias

- [Cierre](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantDispatchServiceTests.CompletionSignal.cs).
- [Audio](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantAudioCompletionSignalTests.cs).
- [Robustez proporcional](../../../../../docs/decisions/0018-robustez-proporcional-al-efecto.md).

Sólo Interpret reserva OwnerUserId, ChannelId y ChannelConversationId nullable. Replay por UUID antes de unicidad y cuotas. Get y Cancel verifican el ámbito sellado (sin idioma ni zona para `home-audio` y `home-document`, B2). Recibos y cuotas por actor/canal/propósito. HomeDailyQuota sólo rige para Interpret en `home` y conserva TurnRevision.
