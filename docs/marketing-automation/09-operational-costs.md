# Modelo de costos operativos

[Índice](README.md) · [Infraestructura](06-infrastructure-and-deployment.md)

Escenarios mensuales en USD, con precios de referencia consultados el 09/12/2026. Supone una agencia con cartera de 10, 30, 50 o 100 clientes activos en una instalación. Es un presupuesto paramétrico para producción con gráficos y reels, anterior a la medición del piloto. Separar consumo, licencias, operación humana y proyecto de implementación. Impuestos, tipo de cambio y condiciones contractuales se cotizan con las cuentas de la agencia.

## Volumen por cliente activo y mes

| Rubro | Hipótesis y cálculo unitario |
| --- | --- |
| IA conversacional | 180 lotes, cada uno de 3.000 tokens de entrada y 450 de salida a Haiku 4.5. USD 1/5 por millón entrada/salida. Las entradas agregan imágenes/contexto dentro del promedio. USD 0,945 antes de variación. |
| Planes y producción | 4 llamadas de plan de 12.000/2.000 tokens y 16 llamadas creativas o QA de 6.000/1.000 cada una a Sonnet 4.6, USD 3/15 por millón. USD 0,792. Más 20 % para repetición/variación sobre texto: USD 2,0844 de IA directa por cliente. Sin descuento por caché o batch. |
| Audio | 50 minutos útiles y 20 % de variación, `gpt-transcribe` a USD 0,0045/min. USD 0,27. La estimación incluye audios entrantes y transcripción convencional. Cotizar alineación especializada si se requiere. |
| Canva REST | 8 posts de una página, 2 historias de una y 2 carruseles de cinco: 20 páginas, 24 con 20 % de variantes. Autofill de service app a 10 créditos por página × USD 0,01/crédito: USD 2,40. Presupuestar aparte operaciones avanzadas, mínimos de compra/paquete y suscripción de la agencia. |
| Imágenes nuevas | 12 intentos (por ejemplo 6 imágenes × 2 variantes) a USD 0,04 por intento de Imagen 4: USD 0,48. Con biblioteca propia autorizada puede ser cero. |
| Video compuesto | 4 reels de 30–45 s, 1,5 renders por pieza, seis intentos de 180 s con 2 vCPU y 4 GiB, a USD 0,000024/vCPU-s + USD 0,000003/GiB-s. USD 0,0648 de cómputo. Medir decodificación, arranque y render real. |
| Remotion | Automators, USD 0,01/render con mínimo mensual USD 100. Los escenarios de 60 a 600 renders quedan en el mínimo, que no incluye cómputo. Validar licencia, elegibilidad para Free y uso con equipo creativo. |
| Archivos | 1,5 GB nuevos por cliente/mes por seis meses en régimen, 9 GB por cliente y 10 GB fijos. Azure Blob Hot LRS a USD 0,0208/GB-mes como referencia regional del repositorio. Antes del sexto mes hay menos almacenamiento medio. Exponer operaciones, transferencia, retención mayor y respaldo en la cotización. |
| Trello | 4, 6, 8 y 12 asientos de Standard, USD 5/asiento/mes anualizado, USD 6 si se paga mes a mes. Si la agencia ya lo paga, separar el costo incremental. Confirmar invitados y usuarios facturables. |
| WhatsApp opcional | Reserva ilustrativa de USD 0,40/cliente: cinco plantillas cobrables entregadas a un precio medio supuesto de USD 0,08. Reemplazar por tarifas según mercado, tipo, moneda, ventana y volumen, y sumar el BSP si aplica. Los mensajes de servicio elegibles y utilidades en ventana pueden tener entrega gratuita según Meta. |
| Escenas generativas opcionales | Dos clips de 6 s y 1,5 intentos por clip: 18 s × USD 0,12/s de Veo 3.1 Fast 1080p con audio = USD 2,16. El reel final se compone aparte. |
| Agent Runner opcional | Cuatro trabajos con 40.000/6.000 tokens Sonnet 4.6 por trabajo incluyendo turnos y herramientas, 20 % de consumo extra: USD 1,008. Cómputo 4 × 240 s × (1 vCPU y 2 GiB) = USD 0,0288. Modelo + job = USD 1,0368. |

Fuentes: [tarifas Anthropic](https://platform.claude.com/docs/en/about-claude/pricing), [OpenAI gpt-transcribe](https://developers.openai.com/api/docs/models/gpt-transcribe), [tarifas Canva REST](https://www.canva.dev/docs/apps/rest-apis/credit-rates/), [planes Canva](https://www.canva.com/pricing/), [Imagen/Veo](https://cloud.google.com/gemini-enterprise-agent-platform/generative-ai/pricing), [Remotion](https://www.remotion.dev/pricing), [Trello](https://trello.com/pricing) y [Meta](https://developers.facebook.com/documentation/business-messaging/whatsapp/pricing/).

## Infraestructura incluida

El costo de base cubre una API React/.NET en el mismo origen, PostgreSQL, Redis, registro y telemetría moderada. Se toma como referencia el despliegue Azure existente y se aplican tramos de provisión, sujetos a dimensionamiento. Hipótesis sin alta disponibilidad zonal ni ambientes permanentes adicionales y sin deducir franquicia de consumo para los jobs. Confirmar región, ofertas, almacenamiento, backups y logs con la calculadora Azure.

| Provisión mensual, USD | 10 | 30 | 50 | 100 |
| --- | ---: | ---: | ---: | ---: |
| API y Redis | 35 | 43 | 55 | 78 |
| PostgreSQL y backup | 22 | 29 | 43 | 73 |
| Registro de imágenes | 5 | 5 | 5 | 5 |
| Telemetría y provisión para operaciones/tareas de base | 13 | 18 | 22 | 29 |
| **Infraestructura base** | **75** | **95** | **125** | **185** |

[Costos de Azure en el repositorio](../deploy/azure-dev-costos.md) · [Precios de Azure Container Apps](https://azure.microsoft.com/en-us/pricing/details/container-apps/) · [PostgreSQL flexible](https://azure.microsoft.com/en-us/pricing/details/postgresql/flexible-server/) · [Azure Blob](https://azure.microsoft.com/en-us/pricing/details/storage/blobs/).

## Resultados mensuales

| Rubro, USD | 10 clientes | 30 clientes | 50 clientes | 100 clientes |
| --- | ---: | ---: | ---: | ---: |
| Infraestructura base | 75,00 | 95,00 | 125,00 | 185,00 |
| Modelos IA directos | 20,84 | 62,53 | 104,22 | 208,44 |
| Transcripción | 2,70 | 8,10 | 13,50 | 27,00 |
| Canva por uso | 24,00 | 72,00 | 120,00 | 240,00 |
| Imagen generativa | 4,80 | 14,40 | 24,00 | 48,00 |
| Cómputo de render | 0,65 | 1,94 | 3,24 | 6,48 |
| Blob y retención | 2,08 | 5,82 | 9,57 | 18,93 |
| Trello Standard | 20,00 | 30,00 | 40,00 | 60,00 |
| Remotion Automators | 100,00 | 100,00 | 100,00 | 100,00 |
| **Subtotal base con producción de reels** | **250,07** | **389,80** | **539,53** | **893,85** |
| WhatsApp opcional | 4,00 | 12,00 | 20,00 | 40,00 |
| Video generativo opcional | 21,60 | 64,80 | 108,00 | 216,00 |
| Agent Runner opcional | 10,37 | 31,10 | 51,84 | 103,68 |
| **Total con opciones** | **286,04** | **497,70** | **719,37** | **1.253,53** |
| **Provisión con opciones y 20 % de contingencia general** | **343,25** | **597,24** | **863,24** | **1.504,23** |
| Provisión por cliente | 34,32 | 19,91 | 17,26 | 15,04 |

Totales calculados antes de redondear. Fórmula con `n` clientes y `s` asientos: base = infraestructura + `n × (2,0844 + 0,27 + 2,40 + 0,48 + 0,0648)` + `(10 + 9 × n) × 0,0208` + `5 × s` + `max(100, 0,01 × 6 × n)`. Opciones = `n × (0,40 + 2,16 + 1,0368)`. Provisión = `(base + opciones) × 1,20`.

## Sensibilidad y cotización

- Cada 10 páginas adicionales de Autofill por cliente suman USD 1,00 por cliente. Una estimación de $2,40/cliente requiere la mezcla de formatos de la tabla y consumo de créditos al precio de referencia. Registrar plan, parque de plantillas, packs, licencias y acceso de colaboradores con la agencia. Las variantes y correcciones consumen cupo operativo aunque el contenido final no aumente.
- Cada seis segundos generativos 1080p con audio agregan USD 0,72 por intento. Si se duplican los turnos o se usa Sonnet para clasificar, recalcular tokens, incluyendo visión, tool outputs, contexto y reintentos; revisar planes y disponibilidad antes de contratar.
- En la fase 1 no se contrata Remotion de producción salvo que corresponda a la prueba de licencia; con licencia Free aplicable restar USD 100 del subtotal. Las etapas sin reels requieren su propio cálculo. A 100 clientes, el costo mínimo de licencia sigue separado del render y de escenas.
- Para el piloto, medir tres cortes: mes de incorporación de la biblioteca, mes estable y mes de alta demanda. Conciliar las tarifas reales con el medidor de cada proveedor, normalizar moneda y activar alertas y límites por cliente.
- Partidas a cotizar aparte: suscripción Canva y tamaños de pack; renovaciones y soporte de la plataforma; música/fotos/tipografías, manos de obra creativa, horas de revisión e implementación, BSP y mensajería variable real, licencias Claude Code local, CI excedente, red/egress, compliance y topologías con HA. La referencia de CI estándar Linux x64 de dos núcleos es USD 0,006/min antes de plan/franquicias. [GitHub Actions](https://docs.github.com/en/billing/reference/actions-runner-pricing).
