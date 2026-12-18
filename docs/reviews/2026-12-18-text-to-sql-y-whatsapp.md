# Revisión de Text to SQL en Inicio y WhatsApp

18/12/2026 · Backend `156639825..a573d4d4d` y corrección de derivación en revisión. Front de referencia `24b0ed7a`. Las líneas indican la versión anterior a la corrección.

**Dictamen.** El motor de lectura es reutilizable para otra instalación de SQL Server. Antes de habilitar datos reales hay que comprobar la identidad del servidor tras un reinicio, el alcance de lectura, el destino de las filas y los resultados contra un control independiente. Los aciertos de inventario del 17/12 no acreditan la facturación.

## Incidente reproducible

El 18/12 a las 09:05 una pregunta por la facturación de hoy recibió un mensaje de atención manual. La primera llamada al proveedor fue seguida por `ExternalDatabases.Connection.Unavailable`. La última prueba de la conexión registró un certificado diferente en ese minuto. No hubo lectura de facturación. El texto enviado estaba en el perfil del agente. El horario de atención no intervino en la decisión.

| Prioridad | Evidencia y efecto | Corrección o prueba pendiente |
| --- | --- | --- |
| Alta | `ExternalQueryCapabilitySource.cs:54-80,111-124` y `ExternalDatabaseService.cs:92-123`. Al vencer la verificación se prueba de nuevo. Un resultado fallido excluye la fuente de la próxima selección. La instancia presentaba un certificado generado al arrancar. | Instalar un certificado estable en SQL Server, verificar la copia pública por un canal independiente y probar antes y después de reiniciar en una ventana acordada. Mientras exista el certificado temporal, repetir la verificación ante cada cambio. Nunca aceptar automáticamente la identidad nueva. |
| Alta | `WhatsAppAssistantDispatchService.cs:515-520`, `WhatsAppAssistantReplyPolicy.cs:162-188` y `WhatsAppAssistantHandoffPolicy.cs:18-29`. Un fallo técnico podía cambiar el modo, marcar el chat y enviar el texto del perfil aun sin la acción permitida. El modelo también recibía la instrucción de derivar ante datos faltantes. | Corrección de este corte. Respetar la acción configurada, conservar Asistente y distinguir aclaración, límite y falla. Revisar además el perfil, cada caso, el caso final y los botones de la instalación. Probar el siguiente mensaje en el mismo chat. |
| Alta | `ExternalQueryCapabilitySource.cs:54-96`. El permiso de consulta alcanza las fuentes activas verificadas. La elección de fuente por el modelo no constituye aislamiento entre clientes. | Una instalación y credenciales propias por empresa. Si hay dos fuentes con públicos distintos, comprobar que cada cuenta pueda leer únicamente su conjunto autorizado antes de habilitarlas juntas. Revisar la salida de red según AB-357. |
| Alta | `AiAssistantDispatchService.cs:204-207`, `AiAssistantResponsePolicy.cs:204-217` y `AiAssistantTurnResponse.Evidences`. Se serializa la colección del turno y el contrato de Inicio incluye evidencias. Una respuesta breve puede tener más datos detrás. | Con datos sintéticos y dos lecturas, inspeccionar qué recibe el proveedor, qué llega al navegador y qué queda al reabrir. Autorizar expresamente ese alcance. Si sólo se admite enviar estructura, impedir que salgan filas y resolver la presentación localmente antes de activar. |
| Media | WhatsApp revalida la revisión mediante `CanDeliverAsync`. En el cierre de Inicio, `AiAssistantDispatchService.cs:156-172`, la revisión de la fuente SQL requiere una prueba específica. | Pausar la fuente o cambiar su revisión entre la lectura y la entrega. Comprobar ambos canales y el historial. No entregar resultados ya invalidados. |
| Media | `ExternalQueryCapabilitySource.cs:98-157` agrupa errores de argumentos, selección, orden de herramientas y disponibilidad. Sólo algunas respuestas permiten que el modelo se corrija. | Probar columna inválida seguida de una consulta corregida, ambigüedad entre fuentes y caída real. Medir llamadas, tiempo y costo ante el mismo error repetido. Devolver al modelo sólo pistas útiles y seguras. |

## Verificación del 18/12

- A las 10:00 la aplicación verificó la nueva identidad de SQL y la conexión. La huella coincidía por dos rutas independientes. El certificado sigue siendo temporal.
- A las 10:04, en el backend anterior, una consulta real de WhatsApp sobre la estructura de facturación llegó a varias llamadas y falló en `CallProviderAsync` con `Ai.Assistant.LimitExceeded`. La configuración sin derivación por sí sola no impidió el cambio de modo. Se restauró Asistente. Este código agrupa tamaños de contexto, respuesta y continuación. No permite atribuir el fallo al saldo ni identificar por sí solo el umbral alcanzado.
- `AiAssistantExecutionService.cs:93-100,218-230` ofrece el cierre al modelo sólo con evidencia. La descripción del esquema devuelve metadatos sin evidencia. Probar una pregunta que se pueda resolver únicamente con la descripción, medir la repetición de herramientas y garantizar un cierre sin inventar filas ni revelar datos privados.
- Corrección de derivación `3adebb957`. Fallo reproducido en rojo con el modo Manual inesperado. Compilación sin advertencias, 9.472 pruebas unitarias y 16 de integración del agente aprobadas. La prueba de caída usa PostgreSQL, la cola y el worker con Meta simulado. La validación real de una caída tras publicar sigue separada.

## Qué conservar

- La búsqueda y descripción bajo demanda evitan enviar el esquema entero en cada pregunta. La conexión y los permisos residen en la aplicación. La clave del proveedor autentica llamadas al modelo.
- El mismo motor funciona en Inicio y en WhatsApp con cuenta vinculada. La lectura usa SQL Server, validación de lectura y el usuario SQL con permisos mínimos. Mantener esas garantías aunque el modelo proponga otra operación.
- Las pruebas anteriores de inventario contrastaron resultados con SQL independiente y revelaron la pérdida de un filtro al repreguntar. Repetir esa secuencia al cambiar de modelo o esquema.

## Antes de replicar

1. Comprobar versión de la API y del front, módulos activos y conectividad. En la segunda instalación observada no había un contenedor de túnel junto a la API. Verificar la ruta privada elegida sin publicar SQL a Internet.
2. Crear una identidad SQL de lectura con acceso sólo a las vistas o tablas acordadas. Validar TLS, probar la conexión y confirmar que un certificado diferente impide enviar credenciales. Seguir la [guía del túnel](../guides/conectar-base-externa-por-tunel.md).
3. Acordar qué datos puede procesar el proveedor y configurar su cuenta, modelo y presupuesto. Verificar el usuario vinculado y el permiso de consulta. Repetir con un usuario sin permiso y un número sin vincular.
4. Permitir redactar, desactivar la derivación cuando corresponda y retirar del perfil y los casos las órdenes de transferir. Pedir aclaraciones breves cuando falte un criterio. Conservar la toma manual por decisión del operador.
5. Comparar en ambos canales «¿Cuánta facturación tuvimos hoy?» y «¿Y ayer?» con un informe de control. Registrar fecha local, emisión o cobranza, moneda, notas de crédito, anulaciones, impuestos y sucursales. Probar también un día sin movimientos y distinguirlo de una caída.
6. Probar corte de túnel, cambio de certificado, recuperación, repetición de webhook, vencimiento de la ventana y toma manual durante la consulta. Con derivación desactivada, exigir que el chat siga en Asistente y no quede marcado. Registrar sólo estados, latencias y resultados comparativos sin datos de clientes.

## Consigna para Antigravity

Revisá el rango indicado y la corrección de derivación. Intentá refutar cada hallazgo con una prueba reproducible. Priorizá autorización por fuente, exposición de filas, validez de los datos al entregar, recuperación tras una caída y continuidad de la conversación. Entregá severidad, archivo y línea, prueba mínima, resultado observado y cambio mínimo recomendado. Separá resultados de pruebas simuladas y reales. Usá datos sintéticos y mantené la revisión sin cambios en producción.
