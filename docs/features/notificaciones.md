# Avisos existentes y alcance de Notificaciones

Relevamiento del 16/12/2026. Esta ficha ubica capacidades vigentes y quién decide cada efecto. El [centro configurable](../specs/2026-12-15-notificaciones-design.md) está en diseño. Su [plan C8](../plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones) no habilita nuevas pantallas, permisos, rutas ni envíos.

## Qué existe hoy

| Necesidad | Autoridad | Límite para integrar |
| --- | --- | --- |
| Informar que se guardó o falló una acción | [Contrato del front](../../../ArquitecturaBaseFront/docs/guides/mensajes-y-estados.md) | El mensaje pertenece a la interacción. Un éxito de guardado no produce otra novedad personal. |
| Refrescar datos abiertos | [SSE](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) y [modelos de aviso](../../src/ArquitecturaBase.Application/Models/Notifications/LiveNoticeModels.cs) | La señal posterior al commit invalida datos. Al reconectar, volver a leer la fuente autorizada. No acredita lectura ni constituye un historial. |
| Decidir una aprobación y ejecutar acciones propias | [Formularios](formularios.md) y [permisos del borde](formularios-borde-http.md) | El rol y el permiso de decisión tienen alcance propio. Ni el aviso ni el permiso de decidir liberan automáticamente respuestas o PDF. Mantener un único editor de acciones. |
| Atención, vínculo y entrega conversacional | [WhatsApp](whatsapp.md) | Respetar ventana, contacto y estado del canal. Una necesidad de intervención no autoriza a escribir a un tercero. |
| Vencimiento de certificados | [ARCA](arca.md) y [servicio de avisos](../../src/ArquitecturaBase.Application/Modules/Arca/Services/Connection/ArcaCertificateNoticeService.cs) | Reutilizar la decisión del módulo y evitar un segundo correo para el mismo vencimiento. |
| Operaciones de soporte | [Soporte](soporte.md) | Un aviso interno para procesar un pedido no prueba que el operador deba recibir una notificación. |
| Acceso y recuperación | [Identidad](identidad.md) y [colas cifradas](../architecture/backend.md#colas-transaccionales) | No incluir códigos, enlaces de ingreso o tokens en bandeja, simulaciones ni resúmenes. Las preferencias de novedades no desactivan el acceso. |
| Propuestas del chat | [IA](inteligencia-artificial.md) y [ADR 0034](../decisions/0034-acciones-del-asistente.md) | La pantalla de la acción confirma. No hay capacidad de administración de reglas de Notificaciones habilitada por esta ficha. |

## Cómo interpretar las señales técnicas

La [mensajería vigente](../decisions/0050-rabbitmq-y-calendario-por-eventos.md) puede repetir entregas. La señal de proceso tiene un consumidor técnico. La visibilidad de una tarea sigue en su módulo. Una marca personal de lectura, una decisión de negocio y la aceptación del proveedor responden preguntas diferentes.

Antes de conectar un origen, aplicar la [guía de evaluación](../guides/evaluar-un-aviso.md) y registrar el caso en la [matriz](../specs/2026-12-16-notificaciones-casos.md). Al cerrar cada corte, trasladar acá únicamente lo comprobado y enlazar pruebas, contratos y limitaciones que sigan vigentes.
