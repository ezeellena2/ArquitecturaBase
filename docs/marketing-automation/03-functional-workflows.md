# Circuitos funcionales

[Índice](README.md) · [Modelo y seguridad](07-data-model-and-security.md)

## Autonomía por organización y cliente

La organización fija el máximo y el nivel predeterminado. Cada cliente puede heredar o imponer un nivel más bajo. El nivel efectivo es el mínimo entre la selección, el máximo organizacional y las restricciones del canal, el proceso, el cliente y la acción. Evaluarlo al proponer y en el instante de enviar o publicar. Al bajar el máximo, invalidar las autorizaciones de ejecución pendientes que ya no correspondan. Al activar un nivel mayor, aplicarlo a decisiones nuevas.

| Capacidad | 1 · Asistente interno | 2 · Copiloto | 3 · Agente autónomo |
| --- | --- | --- | --- |
| Leer y resumir | Resume, clasifica, incorpora adjuntos autorizados. | Igual. | Igual. |
| Responder | El empleado redacta y envía manualmente. | El sistema sugiere; el operador edita y envía o aprueba el texto y destinatario exactos. | Puede responder y pedir datos dentro de intenciones, horarios y destinatarios permitidos. |
| Planificar | Borrador interno. Operador gestiona salida. | Borrador, calendario y tareas pendientes de aprobación según política. | Puede crear borradores, tarjetas y trabajos habilitados dentro de presupuesto, paquete y alcance. |
| Aprobaciones | Siempre para efectos que se quieran disparar desde la plataforma. | Revisión para respuestas y efectos relevantes. | Obligatoria para excepciones de paquete, cambios de precio, nueva promesa comercial, acciones no autorizadas y liberación pública de piezas durante el alcance inicial. |
| Handoff | Bandeja y asignación manual. | Bandeja con motivos y pendientes. | Pausa cuando la identidad, el canal, los datos, la política o el presupuesto impiden continuar; transfiere contexto, motivo y último borrador. |

Un mismo chat puede contener varios pedidos y marcas. Cuando el operador toma la conversación, se suspenden respuestas autónomas hasta que la libere explícitamente. Si una aprobación vence, se deriva al responsable sin enviar ni promover el resultado. Trabajo interno reanudable funciona en los tres niveles.

## 1. De WhatsApp a una solicitud

1. Recibir y autenticar el webhook por el circuito existente. Confirmar evento, mensaje y aviso durable antes de reconocerlo. Mapear el número receptor administrado y la conexión de WhatsApp a la instalación. Buscar una relación verificada entre el contacto de ese número y un cliente autorizado. Si hay varias marcas, pedir selección o derivar. Mantener conversaciones sin vínculo en una cola restringida y excluirlas del contexto automático de cliente.
2. En vez de enviar una petición IA por cada mensaje, extender la espera corta por conversación. Como punto de partida, conservar pausa de 4 s y techo de 15 s de la base hasta medir calidad. Persistir miembros y revisión del lote, y ordenar por tiempo del canal más desempate estable. Cerrar una vez por revisión; eventos tardíos forman un complemento. Si falla un adjunto, conservar el resto y decir qué falta.
3. Un normalizador obtiene archivos por el canal autorizado, aplica tamaño, tipo real y revisión de contenido y deja una referencia. Texto se incorpora directamente. Audio usa transcripción y marca idioma y baja confianza. Imagen se analiza por visión. PDF/documentos empiezan por extracción segura, con OCR cuando corresponda. Mantener original, derivado y vínculo con el mensaje. El piloto amplía la cobertura del asistente bajo sus nuevas reglas de alcance, sin relajar los controles del canal existente.
4. Componer una entrada mínima con pedido actual, resumen, promociones, paquete, marca y plan activo. Clasificar intención, vigencia, urgencia, revisión objetivo y faltantes. Consolidar una solicitud con campos rastreables a mensaje o documento. Un clasificador puede indicar urgencia; la política decide prioridad y plazo.
5. Si faltan datos, guardar borrador. Preparar una pregunta, reutilizar un formulario de WhatsApp cuando aporte campos definidos, o asignar al operador. Un evento compatible con la correlación reanuda la espera. Una respuesta ambigua vuelve a la bandeja. En nivel 3 el backend comprueba opt-in, ventana y reglas de plantilla vigentes antes de actuar. Encapsular el agente en soporte de la agencia y confirmar el encuadre con Meta antes de activar la respuesta automática. [Meta Cloud API](https://developers.facebook.com/documentation/business-messaging/whatsapp/overview/) · [Términos de WhatsApp Business Solution](https://www.whatsapp.com/legal/business-solution-terms/).

```mermaid
sequenceDiagram
    participant C as Contacto
    participant W as WhatsApp
    participant A as Automatización .NET
    participant I as Modelo de IA
    participant P as Operador
    participant T as Trello
    C->>W: Texto, audio o documento
    W->>A: Mensajes registrados y aviso durable
    A->>A: Resolver cliente y cerrar lote
    A->>I: Pedido y contexto autorizado
    I-->>A: Intención, borrador y faltantes
    alt Hace falta información
        A->>P: Pregunta sugerida o derivación
        Note over A,W: Envío automático sólo con permiso vigente
        C->>W: Completa información
        W->>A: Reanuda solicitud correlacionada
    end
    A->>P: Plan validado y versión para aprobar
    P->>A: Confirma el alcance
    A->>T: Proyecta tarjetas autorizadas
```

## 2. De solicitud a calendario y tarjetas

El plan propone fechas, objetivos, formato, canal, briefs por pieza, dependencias y responsables. Validador determinista cruza servicios contratados, vigencia, fechas locales, cantidades por tipo, consumo y reservas del mes. Al aprobar, congelar la revisión y reservar cupo en una transacción. Una aprobación concurrente que agotaría el cupo queda para revisión. Habilitar modificación con nueva revisión y calcular un diferencial de reservas. Los operadores eligen explícitamente qué tareas cambian.

- **Pedido nuevo.** Crear solicitud y plan o anexarlo a un plan abierto con confirmación. Un pedido duplicado se muestra como posible vínculo; la confirmación se apoya en id del canal, alcance y contexto.
- **Modificación.** Vincular a la revisión vigente. Mostrar diferencias, recalcular fechas y cuotas y señalar piezas que ya están en ejecución. Si el objetivo cambió antes del efecto, detener con revisión obsoleta. Si el efecto externo ya ocurrió, preparar una corrección explícita.
- **Urgencia.** Elevar prioridad sólo según SLA, responsables y capacidad. Notificar al equipo y proponer alternativa si el plazo o cupo están comprometidos.
- **Fuera del paquete.** Identificar explícitamente el excedente. Un aprobador confirma ajuste o trabajo extraordinario y el destino. El modelo no confirma precios ni compromisos contractuales.

Por cada trabajo aprobado, guardar el vínculo con tarjeta antes de avanzar a producción, o dejar un estado visible de sincronización pendiente y permitir producción interna según política. Configurar tablero, listas, etiquetas y responsables por cliente. Guardar id externo y marcador estable de nuestra pieza. Si se pierde una respuesta de creación, reconciliar la tarjeta por marcador dentro del tablero autorizado antes de crear otra. En el primer corte, Trello refleja tareas y enlaces y el panel permite iniciar el trabajo. Al incorporar el callback autenticado, mover una tarjeta vinculada a «Listo para producir» solicita el mismo inicio. Las aprobaciones y correcciones de la pieza se registran en el panel. Atlassian documenta creación, límites de 300 solicitudes por 10 s por app y 100 por token bajo límites generales, y webhooks. [Esquema operativo](11-agency-operating-model.md#2-qué-hace-mover-la-tarjeta) · [Introducción a la API](https://developer.atlassian.com/cloud/trello/guides/rest-api/api-introduction/) · [Autorización](https://developer.atlassian.com/cloud/trello/guides/rest-api/authorization/) · [Límites](https://developer.atlassian.com/cloud/trello/guides/rest-api/rate-limits/) · [Webhooks](https://developer.atlassian.com/cloud/trello/guides/rest-api/webhooks/).

## 3. De tarjeta a entrega y correcciones

1. Encolar trabajo con formato, brief, revisión de marca y plan, plazo y destino. Elegir receta determinista, llamada IA o agente especializado según complejidad.
2. Producir textos, diseños y variantes o componer un reel. Persistir referencias, preview y versión. Mantener las fuentes aprobadas de marca, proyecto editable cuando esté disponible y máster privado.
3. Comprobar dimensiones, duración, campos, identidad visual, copy, requisito comercial y derechos de recursos. Registrar observaciones, costo y resultado. Una pieza rechazada vuelve a una revisión nueva con motivo y trazabilidad. Mantener como vigente la última aprobada.
4. Al autorizar la entrega, actualizar Trello con enlace de la pieza, estado y revisión; avisar al empleado responsable. Mostrar operaciones pendientes o inciertas. Publicar a redes sociales queda para un alcance posterior.
5. Capturar feedback del operador o del contacto. Un modelo traduce la devolución a cambios verificables y confirma el objetivo cuando es ambiguo. Obtener autorización si cambian el plan, el cupo o el presupuesto. Conservar el historial e invalidar autorizaciones anteriores sobre el material cambiado.

## Panel administrativo

Reutilizar la bandeja de `WhatsAppChatPage`, el patrón de ajustes de `AiSettingsPage`, `DataTable`, sesión/guardas, pestañas y paneles laterales, estados de carga y errores, recursos es/en y avisos existentes. Dibujar las pantallas nuevas siguiendo el [contrato visual del front](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md) antes de programar.

| Superficie | Contenido y permisos principales |
| --- | --- |
| Bandeja y panel de solicitud | Conversación, fuente, lote, sugerencia editable, asignación, tomar/liberar, aprobación y motivo de derivación. Acciones por cliente. |
| Clientes, marcas y paquetes | Contactos y responsables, identidad visual, manual/assets, servicios, cantidad por formato, autonomía y presupuesto. Revisiones y permisos de configuración. |
| Planificaciones y aprobaciones | Calendario editorial, lista accesible, diferencias, reservas, aprobación del texto, plan o pieza. Historial de decisiones. |
| Producción y resultados creativos | Miniaturas, archivos, enlaces editables autorizados, versiones, QA, devoluciones, tareas y reintentos permitidos. |
| Automatizaciones y configuración | Dashboard, salud de integraciones, agentes y skills versionados, capacidades habilitadas, reconexión y pausas. Edición de manifiestos por publicación controlada. |
| Operación y costos | Historial de trabajos, errores sin secretos, cola y fallos inciertos, consumo y presupuesto por cliente, planificación, pieza y reel. |
