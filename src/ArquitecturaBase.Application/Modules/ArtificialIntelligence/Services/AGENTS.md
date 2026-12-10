# Services: coordinación del motor y configuración de IA

Casos de uso y políticas de IA. Ver [módulo](../AGENTS.md) y [reglas de IA](../../../../../docs/features/inteligencia-artificial.md).

- Dispatch usa un límite por escritura. Verifica fence, vigencia y acceso antes de publicar. Complete cierra texto, propuestas, NormalizeAudio y ReadDocument. Fail conserva la certeza del fallo. Claim, BeginProviderStep y RecordProgress aplican el mismo aviso al quedar terminales.
- El aviso de cierre usa el outbox en la misma UoW (ADR 0039). Reenvía ChannelId, RequestId y ChannelConversationId. Reiterar un cierre repite el aviso.
- Inicio sella las ofertas externas por alias, selección y permiso. El motor verifica el sello y excluye combinar lecturas externas con propuestas o lecturas internas sensibles, también en precargas y tandas. La observación conserva la referencia versionada de la familia y marca la evidencia externa como no confiable.

## Referencias

- [Pruebas del cierre y su aviso](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantDispatchServiceTests.CompletionSignal.cs).
- [Normalización y aviso del mismo motor](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantAudioCompletionSignalTests.cs).
- [Robustez proporcional](../../../../../docs/decisions/0018-robustez-proporcional-al-efecto.md).

La reserva activa de interpretación compara OwnerUserId, ChannelId y ChannelConversationId nullable. Replay por UUID se resuelve antes de unicidad/cuotas; Get y Cancel comparan el ámbito sellado; en `home-audio` y `home-document`, sin idioma ni zona (B2). Las cuotas y recibos conservan actor/canal/propósito, sin repartirlas por conversación. NormalizeAudio y ReadDocument conservan su exclusión de la reserva.
