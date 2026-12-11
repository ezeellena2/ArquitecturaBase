# Plan para la agencia

**Propuesta de puesta en marcha · 09/12/2026**

Ordenar el ingreso de pedidos y preparar una primera pieza editable con las cuentas y plantillas reales de la agencia. A partir de esa prueba, automatizar los pasos que ahorren tiempo de forma repetible y mantengan al equipo a cargo de la calidad.

[Presentación gráfica en PDF](12-client-delivery-plan.pdf)

![Del WhatsApp a la entrega. La primera prueba usa una marca, un tablero y una plantilla de post.](mapa-del-plan-agencia.png)

## Qué ofrecemos y qué conectamos

| Disponibilidad | Alcance |
| --- | --- |
| **Ya disponible** | Recepción y bandeja de WhatsApp, formularios publicados, IA que propone valores para prellenarlos, captura confirmada, revisión y aprobaciones por rol en BusinessForms. |
| **Lo configuramos con la agencia** | Un formulario de pedido, contactos y permisos, perfil de marca, paquetes y cupos acordados, tablero Trello, responsables y estación creativa. |
| **Lo conectamos por etapas** | IA que propone el calendario a partir del pedido y su paquete, tarjetas aprobadas, disparo de producción desde Trello y devolución de la pieza para revisión. Reels y autonomía avanzada quedan para una ampliación. |

## Las tres entregas

| Entrega | Resultado que se prueba |
| --- | --- |
| **1. Piloto asistido** | Una marca real y otra de contraste, un formulario, un tablero y una plantilla de post. Se toma un pedido real autorizado, se confirma el formulario, se arma el plan con ayuda de IA, se crea una tarjeta y un diseñador abre, corrige y exporta la pieza. |
| **2. Primera automatización** | Conectar un tipo de pedido al plan sugerido y a la creación de tarjetas después de aprobar. Probar «Listo para producir» con una receta Canva y validar cómo recibe el editable el equipo. Si falta acceso al editable automático, usar la tarjeta con el brief y la plantilla para que el diseñador complete la pieza. |
| **3. Ampliación** | Incorporar más marcas y formatos, controles por cliente, recuperación de fallas y, cuando el circuito lo justifique, reels con un worker de render en la nube. |

Antes de ampliar, tomar diez pedidos representativos y medir tiempo hasta el brief, correcciones, aprobación en primera revisión y costo por pieza. Probar una devolución y una repetición del movimiento en Trello. En la automatización, el trabajo repetido debe dejar una sola ejecución y mantener aislados los dos clientes de prueba.

## Cómo preparamos la estación creativa

**Coordinación** usa WhatsApp, el panel y Trello desde el navegador. **Diseño y revisión** abren la pieza en Canva, ajustan y registran el resultado en el panel. **Un referente creativo** recibe una estación con Claude Code, Git y el repo privado de plantillas. El equipo puede incorporar más puestos después del piloto.

1. **Dar accesos.** La agencia designa coordinador, diseñador y aprobador. Elegimos la carpeta de marca, una plantilla, ejemplos autorizados y un tablero de prueba. Verificamos que el editor pueda abrir el diseño con su cuenta.
2. **Preparar el puesto.** Instalamos Claude Code y Git en el equipo del referente. Clonamos el repo privado y dejamos las primeras skills compartidas para preparar briefs, proponer piezas y revisar correcciones. El repo guarda esas instrucciones y plantillas reutilizables.
3. **Conectar las herramientas.** Autorizamos el plugin de Canva y el conector de Trello con la cuenta del referente. Probamos lectura de una tarjeta y una edición autorizada en una copia de prueba. Las conexiones de producción se administran desde la plataforma con sus propios permisos.
4. **Ensayar la intervención.** El diseñador abre una pieza desde la tarjeta, corrige el editable de Canva, adjunta la nueva versión y la devuelve a revisión. Cuando se incorpore video, instalamos la versión de Node del proyecto y Remotion en el puesto que mantiene plantillas.

**Dónde vive cada cosa.** El diseño editable vive en Canva. Los archivos de cada entrega y su historial quedan asociados a la pieza en el panel. GitHub guarda las skills y plantillas reutilizables. La producción automática corre en la nube. El equipo revisa y ajusta desde sus propias cuentas. [Claude Code](https://code.claude.com/docs/en/setup) · [Plugin de Canva](https://claude.com/marketplace/plugins/canva) · [Conexión de Trello](https://trello.com/mcp).

## Tres formas de arrancar

| Opción | Qué resuelve | Cuándo conviene |
| --- | --- | --- |
| **Asistida · menor preparación** | Configurar ArquitecturaBase y usar IA para briefs, Trello para coordinar y Canva para editar. El equipo confirma los pasos. | Para comprobar el circuito con casos reales y obtener resultados con poca programación específica. |
| **Low-code · Make y Trello** | Detectar una tarjeta movida, crear tarjetas, preparar borradores con IA y avisar al equipo. Puede cubrir automatizaciones estables con poco código. | Para uno o pocos flujos repetibles, con alcance y accesos controlados. El volumen, los reintentos y el registro entre herramientas requieren seguimiento. |
| **Integrada · ArquitecturaBase** | Mantener el plan, los permisos, los estados, los costos y las versiones en un lugar. Producir con colas, recuperación y trazabilidad para varias marcas. | Para automatizaciones centrales con más volumen, reglas distintas por cliente y necesidad de recuperar fallas. Requiere inversión inicial y operación del software. |

Make documenta creación de tarjetas y detección de movimientos de lista. Su módulo documentado de autocompletado de plantillas de marca requiere Canva Enterprise. Canva ofrece además una vía REST de servicio con elegibilidad, permisos y créditos propios. En ambas rutas, la prueba decisiva es que el referente pueda abrir, corregir y exportar el diseño generado con la cuenta real de la agencia. [Make y Trello](https://apps.make.com/trello) · [Make y Canva](https://apps.make.com/canva-modules) · [Canva REST de servicio](https://www.canva.dev/docs/apps/quickstart/).

**Recomendación.** Empezar con el piloto asistido. Si crear tarjetas y avisar resuelve el mayor trabajo repetitivo, usar Make para ese tramo mientras siga siendo fácil de mantener. Integrar en ArquitecturaBase los pasos que apliquen paquetes, permisos por cliente o efectos que deban quedar registrados y recuperarse. La primera decisión de inversión se toma después de validar una pieza editable, medir el tiempo ahorrado y confirmar el costo por entrega.

[Modelo operativo y código existente](11-agency-operating-model.md) · [Roadmap técnico](08-implementation-roadmap.md) · [Escenarios de costo](09-operational-costs.md)
