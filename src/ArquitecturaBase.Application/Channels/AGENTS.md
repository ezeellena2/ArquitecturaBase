# Channels: adaptadores que trae el núcleo

Implementa el canal de invitaciones por correo, con su fuente de estado (lo da la cola: pendiente hasta el Message-ID, después enviada, y sin confirmar si su fila venció sin noticias; N5), y la versión deshabilitada del canal de teléfono. Son implementaciones de puertos; las de un módulo viven con él.

SystemQueries aporta usuarios agregados, roles y ayuda curada versionada; son fuentes neutrales autorizadas, sin escrituras ni llamadas LLM. Consultar lectores materializados, no una página parcial como total. Las fuentes de módulos se agregan con TryAddEnumerable.

[`Reports`](Reports/AGENTS.md) tiene la clase de la que hereda un reporte y su cálculo.

## Al modificar

- `PermissionCatalog` compone el catálogo estático y fuentes opcionales; no conoce nombres de módulos. Sus textos siguen la cultura actual y falla por códigos duplicados o por una inclusión que no es de su fuente, no está en el catálogo o no tiene el mismo prefijo, todo lo que va antes del último punto (`ai.business.manage` sólo incluye `ai.business.*`). Junta lo que incluye cada permiso (`Includes`, también a través de otro) y calcula lo que permiten unos códigos (`Effective`). [ADR 0010](../../../docs/decisions/0010-catalogo-de-permisos-extensible.md).
- `LiveNoticeCatalog` compone `system.permissions` y las fuentes `ILiveNoticeTypeSource` de los módulos presentes; rechaza nombres fuera de `<prefijo>.<nombre>`, el prefijo reservado `system.`, tipos repetidos y permisos ausentes de `IPermissionCatalog` ([ADR 0043](../../../docs/decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md)).

- El canal verifica sus precondiciones y encola según el contrato. No abre una transacción ni guarda por su cuenta.
- El correo se registra como un canal entre varios; una implementación deshabilitada conserva el comportamiento del núcleo cuando no hay proveedor.
- Una falla al encolar marca el estado previsto de la invitación; no registra destinos ni enlaces sensibles.

## Referencias

- [Registro de canales opcionales](../../../docs/architecture/backend.md).
- [Invitaciones y estado de envío](../../../docs/features/administracion.md).
- [Contrato de entrega](../Interfaces/Channels/IInvitationChannel.cs).

DisabledStructuredFormChannelStateSource devuelve evidencia vacía cuando no hay canal instalado y respeta cancelación; no fabrica estados de deprecación. El núcleo registra el fallback con TryAddSingleton y el canal instalado lo reemplaza.

DisabledStructuredFormRetirementSource conserva vacío el conjunto de versiones confirmadas como no usadas cuando falta el dueño. Su lock no tiene efectos y ambas operaciones respetan cancelación; no deduce retiro por ausencia del módulo.

`DisabledStructuredFormPublicationSignal`, `DisabledStructuredFormRetirementSignal` y `DisabledStructuredRecordActionSignal` son los avisos neutrales sin efectos cuando falta el dueño de formularios o el canal (MW4); cada dueño instalado reemplaza el suyo.

DisabledAssistantProposalLookup responde Unavailable cuando falta la IA: sin motor no hay propuesta que leer ni crear.

UnavailableStructuredAuthoringProposalChannel no resume nada (null) y no crea (NotFound) cuando falta el dueño de las propuestas de autoría.

UnavailableStructuredAttachmentReader: sin el dueño de los adjuntos nadie puede adjuntar planillas ni documentos y preparar un archivo da `Unavailable`.

UnavailableStructuredDocumentRowsChannel no registra filas de una planilla: `Unavailable`.

UnavailableExternalDataReader: sin Bases externas no hay conexión para leer otra base (`ExternalDataErrors.NotReady`).

`UnavailableStructuredConversationProposalSource` no lee ninguna carga conversada (`null`) cuando falta el dueño de los formularios.

`UnavailableStructuredConversationSource` no muestra ninguna carga ni respuesta guardada cuando falta el dueño de los formularios.

UnavailableBusinessKnowledgeSource responde `NotInstalled` sin zonas cuando falta la IA: el asistente no tiene hechos para usar y el canal no los inventa.

`BrandImageRetentionSource` le dice a la limpieza de archivos qué claves `branding/` siguen en uso: las que tiene la fila de ajustes (ME2c). Sólo lee.

`UnavailableSupportRequestChannel` responde `NotInstalled` y rechaza crear pedidos cuando falta el módulo dueño de soporte.
