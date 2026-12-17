# Inteligencia artificial: módulo opcional

Conexión e información del negocio con entidades, permisos y errores puros. Scope=1 y revisión son invariantes; los comprobantes no contienen credenciales. AiBusinessDetails normaliza y copia ubicación, horarios locales/fechas especiales y FAQ; no interpreta textos anteriores ni llama al mapa externo. PlaceId es opcional, excluye coordenadas y deriva un enlace a la ficha en un destino fijo. No agregar dependencias, reloj global, eventos ni reglas de proveedores HTTP. ADR 0046: `AiProviderEndpoint` valida sólo el texto del destino (región de Model Studio o URL HTTPS con nombre público) y `AiModelIdentifier`, la forma del modelo; DNS y conexión son de Infrastructure. `AiConnectionCheck` es la prueba voluntaria: pendiente, aprobada, fallida o incierta, con pasos coherentes, y pendiente vencida se lee incierta.

Hereda las instrucciones del proyecto. Su fuente funcional es [inteligencia artificial](../../../../docs/features/inteligencia-artificial.md); operación y seguridad, [configurar IA](../../../../docs/guides/configurar-ia.md); independencia, [quitar IA](../../../../docs/guides/quitar-ia.md). No importar otros módulos. Actualizar mapa y fuentes con un cambio de responsabilidad.

El asistente agrega conversaciones privadas, turnos, consultas y recibos durables. Las transiciones
controlan estado/fence, cancelación confirmada y deadline explícito; un Running vencido con un paso
reservado queda Uncertain y nunca vuelve a Pending. Removed es retirada funcional (no ISoftDeletable)
para purgar contenido protegido después. Los recibos independientes conservan cuota/deduplicación
tras la retirada. Expired sólo se alcanza sin un paso reservado: su recibo devuelve la cuota (I1). `Release` (I12) vuelve a Pending un Running sin paso, con el mismo fence; cancelado o vencido cierra como `Fail`, y con paso, Failed con `Interrupted`. `Fail` con `Interrupted` de un turno que su persona canceló conserva el código de su corte (`ProviderUncertain` o `Canceled`). Uso desconocido no equivale a cero; conservar contadores conocidos por paso.

El perfil de ejecución se sella una sola vez en Pending antes del claim, con máximo de 16384 bytes UTF-8. Repetir el mismo sello no muta la revisión; cambiarlo o intentar una primera captura en otro estado da conflicto. El canal de la conversación distingue Inicio de los canales aportados por sus dueños.

VerifyFence limita el intento por ContentExpiresAtUtc además de DeadlineAtUtc: un contenido con retención más corta del dueño no habilita nuevos pasos, progress ni cierre tardío. La protección no repone un turno purgado.

Los turnos acumulan AudioSeconds informado como metadata nullable, independiente de tokens conocidos o desconocidos. Purga y fallo tardío conservan consumo; no convierten ausencia de tokens en cero ni vuelven a publicar contenido.

Los recibos nuevos exigen canal e IsAudio explícitos; ambos son nullable únicamente para atribución histórica no demostrable. Permanecen independientes del contenido y conservan cuota tras retirarlo. `IsDocument` marca la lectura de un documento (falso en los anteriores) y nunca acompaña a un audio.

TraceParent (I10) guarda una sola vez el contexto de traza de quien aceptó el turno: `RecordTrace` sólo exige el largo de un `traceparent` W3C (55); uno ilegible lo ignora el coordinador al continuarlo.

ChannelConversationId conserva sólo la identidad opaca de conversación aportada al crear el turno; no cambia al reclamar, cerrar ni purgar contenido. No es ConversationId del motor ni un permiso o una identidad heredada.

Consumo y carga histórica (2026-11-27): `AiUsageMonth` suma lo que mandaron los turnos de un mes a un modelo, con los montos desconocidos nulos, y distingue consultas de usuario (`ConsultationRequests`, excluyendo propósitos técnicos `IsTechnical`) de llamadas al proveedor (`ProviderCalls`) y tokens en caché (`CachedInputTokens`, `CacheWriteTokens`); `AiModelPrice` conserva los precios históricos opcionales con revisión.

Un turno con planilla (Etapa 2), propia o heredada, guarda en claro la clave de la copia privada (retención y herencia) y lo que se mandó, SHA-256 y tamaño, y aparte, cifrados, el descriptor y lo preparado. La purga borra lo cifrado y conserva lo que está en claro.
