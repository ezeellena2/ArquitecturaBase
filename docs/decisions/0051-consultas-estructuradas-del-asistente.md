# ADR 0051. Consultas de datos por empleados desde Inicio y mensajería

Implementación inicial, 16/12/2026. Adopción parcial de [0047](0047-lecturas-definidas-sobre-bases-externas.md). La sincronización de catálogos continúa pendiente.

## Decisión

Una instalación publica las entidades, los campos y su significado mediante opciones del módulo Bases externas. El modelo elige una entidad, proyección, filtros, operación y límite en cada turno. La aplicación verifica los argumentos y el permiso. El adaptador contrasta los campos con el catálogo de la base, delimita los identificadores y parametriza los valores. No se acepta SQL del solicitante ni del modelo. Cada consulta lee una sola tabla o vista.

La lectura usa el destino validado, el certificado y la contraseña protegida de la conexión. Exige que esté activa, que la última prueba de solo lectura siga vigente y que la revisión se mantenga hasta entregar el resultado. Se ejecuta fuera de las transacciones locales. El módulo expone al asistente únicamente su lector, sus opciones y el puerto de consulta, verificados por la contribución de arquitectura del módulo.

Inicio ofrece `externaldb.read@1` con evidencia. Los canales que habiliten el contrato neutral `business.report@1` solo pueden ofrecer la propuesta en una conversación automática personal, con Actor y Subject iguales. WhatsApp lo ofrece con agente guardado, al empleado vinculado con permiso efectivo, en un turno sin archivo. La respuesta se forma en el servidor y se selecciona sola. Se revalidan permisos, vínculo y modo antes del envío. El informe queda sujeto al límite de texto y al cupo diario del agente. El modo manual y el simulador de casos no ofrecen la consulta.

## Alcance

El administrador de la instalación habilita la lectura al configurar las fuentes. En esta versión `externaldatabases.manage` da acceso a **todas** las filas y campos publicados. El resultado llega al proveedor de IA y queda en la conversación correspondiente. Revisar los permisos, los destinatarios y los campos antes de habilitarla. El contacto externo sin ese permiso no recibe un informe. Una futura consulta de datos propios de clientes necesita una clave que imponga el servidor según la identidad, como prevé 0047.

Se mantiene [0041](0041-bases-externas-de-solo-lectura-por-tunel.md) para red y certificados. La configuración y los límites se documentan en [Bases externas](../features/bases-externas.md).
