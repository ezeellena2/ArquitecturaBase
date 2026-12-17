# Services: coordinación del motor y configuración de IA

La exclusividad de una oferta externa se comprueba antes del primer despacho. Solo esas ofertas admiten el plazo específico, siempre acotado por el presupuesto de la capacidad y el tiempo restante del turno.

[Módulo](../AGENTS.md) y [reglas](../../../../../docs/features/inteligencia-artificial.md).

- Dispatch usa un límite por escritura. Verifica fence, vigencia y acceso antes de publicar. Complete cierra texto, propuestas, NormalizeAudio y ReadDocument. Fail conserva la certeza del fallo. Claim, BeginProviderStep y RecordProgress aplican el mismo aviso al quedar terminales.
- El aviso de cierre usa el outbox en la misma UoW (ADR 0039). Reenvía ChannelId, RequestId y ChannelConversationId. Reiterar un cierre repite el aviso.
- Inicio verifica alias, selección y permiso. No mezcles evidencias externas con propuestas o lecturas privadas. Servidores remotos en una tanda (M11). Solo una lectura local exclusiva admite repetir con igual familia, selección y permiso. Guardá versión y tratá el resultado como dato no confiable. Limitá el historial local a esa publicación. En lecturas personales, aislá las acciones y vinculá la respuesta verificada al último comprobante del servidor.

## Referencias

- [Cierre](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantDispatchServiceTests.CompletionSignal.cs).
- [Audio](../../../../../tests/ArquitecturaBase.Application.UnitTests/Modules/ArtificialIntelligence/AiAssistantAudioCompletionSignalTests.cs).
- [Robustez proporcional](../../../../../docs/decisions/0018-robustez-proporcional-al-efecto.md).

Sólo Interpret reserva OwnerUserId, ChannelId y ChannelConversationId nullable. Replay por UUID antes de unicidad y cuotas. Get y Cancel verifican el ámbito sellado (sin idioma ni zona para `home-audio` y `home-document`, B2). Recibos y cuotas por actor/canal/propósito. HomeDailyQuota sólo rige para Interpret en `home` y conserva TurnRevision.
