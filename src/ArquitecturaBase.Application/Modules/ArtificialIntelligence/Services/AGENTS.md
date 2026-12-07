# Services: coordinación del motor y configuración de IA

Contiene los casos de uso y sus políticas de conexión, negocio y asistente. Hereda las reglas del [módulo](../AGENTS.md) y la fuente de [inteligencia artificial](../../../../../docs/features/inteligencia-artificial.md). Channels adapta operaciones neutrales; Infrastructure coordina el proveedor y sus scopes.

## Al modificar

- Dispatch conserva un único límite por escritura y verifica el fence, la vigencia y el acceso antes de publicar. Complete cierra texto, propuestas, NormalizeAudio y ReadDocument por el mismo camino; Fail conserva los fallos conocidos o inciertos. Claim, BeginProviderStep y RecordProgress también pueden cerrar por vigencia, cancelación o acceso y aplican el mismo aviso al quedar terminales.
- El aviso neutral de cierre va en la UoW del cierre (ADR 0039): el canal publica con el outbox, así sale con el commit y un rollback o un Result fallido lo descarta. Reenvía ChannelId, RequestId y ChannelConversationId sin interpretarlos ni contenido; reiterar un cierre repite el aviso. No cambia aceptación, cuotas, leases, herramientas ni efectos externos.

## Referencias

- [Pruebas del cierre y su aviso](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantDispatchServiceTests.CompletionSignal.cs).
- [Normalización y aviso del mismo motor](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantAudioCompletionSignalTests.cs).
- [Robustez proporcional](../../../../../docs/decisions/0018-robustez-proporcional-al-efecto.md).

La reserva activa de interpretación compara OwnerUserId, ChannelId y ChannelConversationId nullable. Replay por UUID se resuelve antes de unicidad/cuotas; Get y Cancel comparan el ámbito sellado; en `home-audio` y `home-document`, sin idioma ni zona (B2). Las cuotas y recibos conservan actor/canal/propósito, sin repartirlas por conversación. NormalizeAudio y ReadDocument conservan su exclusión de la reserva.
