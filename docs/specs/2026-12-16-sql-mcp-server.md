# Especificación del piloto de SQL MCP Server

**Estado** · Diseño inicial del 16/12/2026. Para el piloto implementado el 17/12/2026 prevalecen el ADR y la ficha funcional. [ADR 0052](../decisions/0052-piloto-sql-mcp-server.md) · [Ficha funcional](../features/sql-mcp-server.md) · [Plan](../plans/2026-10-21-casos-del-asistente.md#piloto-sql-mcp-server).

## Pregunta que decide el piloto

¿Se puede consultar una fuente de SQL Server autorizada sin configurar una consulta por frase, distinguiendo una cifra verificada de una interpretación no confirmada? La prueba evalúa por separado lo que devuelve DAB y lo que afirma el modelo.

## Lo que se ejecutó

```text
Pregunta aislada → cliente local → OpenAI Responses
                       ↕ llamadas de herramientas
                 DAB 2.1.7 por stdio → túnel con certificado fijado → SQL Server
Control independiente de solo lectura ────────────────────────────→ SQL Server
```

El cliente tomó el modelo de texto activo de la instalación, con instrucciones vacías y sin historial previo. Conservó las definiciones nativas de Microsoft. Cada interacción con el proveedor tiene una sola llamada de herramienta o una respuesta final. El control SQL, las equivalencias y las respuestas esperadas permanecieron fuera de esa conversación. El proveedor recibió nombres de campos y resultados, incluidas muestras autorizadas. No se publicaron nombres de clientes o vendedores, documentos personales, teléfonos ni domicilios.

| Contrato del laboratorio | Valor |
|---|---|
| Herramientas permitidas | `describe_entities`, `aggregate_records` y `read_records`. Solo lectura, REST y GraphQL desactivados. |
| Entidades | Lista cerrada por conexión, nombres físicos, sin `relationships`, alias, descripciones de negocio ni selección por comodines. |
| Límites de movimientos | 12 rondas incluyendo la redacción, 350 tokens máximos por generación, corte al tercer intento idéntico. Para leer filas, `first` de 1 a 10. Se retiene un resultado de más de 6.500 caracteres antes de enviarlo al modelo. |
| Datos temporales | Sin memoria entre preguntas. Credenciales por proceso, fuera de JSON, Git e informes. Acceso por túnel durante la prueba y cierre al finalizar. |
| Resultado | Correcto, parcial, criterio no válido, aclaración, límite técnico o error. Registrar qué componente rechazó una operación. |

Los topes de salida no acotan el trabajo en SQL Server. Mantener tiempos de espera y comprobar el costo de las agregaciones antes de ampliar las fuentes. DAB no efectuó un JOIN dinámico en estos ensayos. El modelo obtuvo códigos de una entidad y los utilizó en otra.

## Prueba del contrato de conteo del 17/12/2026

El [laboratorio reproducible](../../harnesses/sql-mcp/README.md) usa una segunda configuración aislada con cinco clientes ficticios. No se asume que una columna llamada `Privado` exista en una base comercial. Se creó para comprobar el efecto de otorgar SELECT solo en las otras columnas. Con DAB 2.1.7 la inicialización de la tabla falló al inspeccionar el esquema por falta de permiso sobre esa columna. El permiso de DAB para incluir tres campos no bastó. Una vista del origen con esos tres campos y una clave explícita permitió iniciar con SELECT únicamente en la vista. Si el esquema de una tabla exige más acceso del autorizado, descartarla o publicar una vista aprobada. Evitar ampliar los permisos del usuario SQL como solución automática.

Las tres herramientas nativas incluyen arreglos u objetos en sus entradas. En particular, `describe_entities` ofrece `entities`, `read_records` ofrece `orderby` y `aggregate_records` ofrece `groupby` y `having`. El ensayo verifica esas formas contra el servidor. Los [tests del contrato plano](../../tests/ArquitecturaBase.Domain.UnitTests/Modules/Mcp/McpToolSchemaTests.cs) reproducen esos fragmentos. El cliente del laboratorio expone al proveedor solo una opción de conteo y una de aclaración. La lectura invoca una sola vez `aggregate_records`. Se comprueban la entidad, la ausencia de otras filas o páginas, el tipo y el signo del conteo antes de mostrarlo.

## Diseño de producto posterior al piloto

1. **Administración.** En el módulo opcional ExternalDatabases, aprovechar la conexión, su revisión y la prueba de solo lectura del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md). Descubrir metadatos solo por acción del administrador. No leer filas para descubrir tablas. Identificar una clave estable, incluidas claves compuestas. Si no se puede comprobar, excluir la fuente.
2. **Publicación.** En PostgreSQL de la instalación registrar por conexión una selección explícita de objetos y campos, tipos, clave, operaciones y permiso, con borrador separado de la revisión publicada. Guardar con revisión y 409. Generar de lo publicado la proyección mínima de DAB y el catálogo que recibe el modelo. No duplicar secretos ni permitir editar simultáneamente JSON y selección. En el piloto manual solo existe el archivo local de configuración.
3. **Permisos.** Administración con `externaldatabases.manage`. Para consultar, exigir `ai.assistant.use` y el permiso de negocio aprobado para la fuente. Administración no concede lectura de negocio por sí sola. Una persona autorizada podría ver todas las filas expuestas, incluidos agregados. Excluir fuentes que necesiten restricciones por fila sin una política impuesta en el origen y probada con identidades distintas.
4. **Turno.** Una pregunta de Inicio, una conexión, una entidad y una única llamada externa de conteo. Precargar solo metadatos aprobados sin consultar otro servidor en el turno. El catálogo debe encajar en el presupuesto de herramientas externas del [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md). Mantener las exclusiones de adjuntos, historia privada, lecturas sensibles y propuestas. Bloquear una segunda llamada tras el resultado.
5. **Solicitud cerrada.** El modelo elige un alias ofrecido y, si corresponde, una igualdad sobre un campo filtrable. El servidor fija el destino y construye los argumentos de DAB con tipos validados. No aceptar SQL, expresiones de filtro libres, nombres físicos no publicados, nuevas herramientas ni URLs del modelo. Para demostrar filtros, empezar por valores enteros. Ampliar a texto, fechas o importes solo con pruebas de tipos y ambigüedad.
6. **Revalidación.** Antes de enviar y antes de entregar, comprobar permiso, fuente activa, prueba de lectura vigente, revisión y sello de herramienta. Un cambio invalida el resultado. Si falta una columna, cambia el tipo, el permiso se revoca o el esquema del servidor cambia, suspender la lectura y pedir revisión. Sin consultas periódicas.
7. **Salida y fallas.** El backend valida un único conteo entero no negativo y muestra el número y el filtro efectivamente aplicado. Sin filtro se etiqueta como total general. Un resultado parcial, error, rechazo o tiempo agotado no equivale a cero. Conservar la trazabilidad del turno con identificadores técnicos, revisiones, duración y resultado, sin valores ni filas en logs. Respetar retención y cifrado de la conversación.

La capacidad del piloto exige uso exclusivo. Si viene acompañada por otra llamada, incluso otra del mismo tipo, se rechaza la tanda antes de invocar un servidor. No cambia el tratamiento de tandas que solo incluyen herramientas externas ordinarias. Probar la regla también con proveedores que admiten varias llamadas en una misma respuesta.

Ejemplo de contrato propuesto entre el modelo y el adaptador, con nombres ficticios.

```json
{"entity":"Clientes","operation":"count","field":"Zona","value":3}
```

El adaptador comprueba que Zona sea un entero permitido y compone internamente `aggregate_records` con `function=count`, `field=*` y `filter=Zona eq 3`. No se entrega al modelo un argumento de filtro ejecutable. Para un total se omiten ambos parámetros de igualdad. Si solo viene uno, se rechaza.

## Condiciones de despliegue productivo

La validación con stdio y rol simulado es local. Se debe demostrar un destino autenticado, aislado por instalación y compatible con la salida de red, el túnel y el certificado. El cliente genérico exige HTTPS público y parámetros planos. No se debe abrir acceso a loopback, aceptar esquemas arbitrarios ni habilitar llamadas encadenadas para resolver esa diferencia. Antes del cambio de producto, cerrar el diseño de transporte y su ADR, la provisión del secreto y el control de bajas y rotación. Una opción para evaluar es un adaptador específico que exponga una operación plana y acotada al cliente actual.

## Criterios de salida

- Demostración técnica cuando el conteo simple y un filtro coinciden con SQL, se conserva la separación de controles y se distingue el rechazo del cero. Incluir un caso de error deliberado.
- Uso comercial solo después de confirmar con el responsable qué comprobantes, anulaciones, moneda, fecha de negocio y universo corresponden. Una lista completa exige evidencia de cobertura de todas las páginas o una lectura determinista ya resuelta en el origen.
- Para una prueba piloto en Inicio, comprobar aislamiento por permiso y revisión, revocación durante el turno, imposibilidad de cambiar el destino, corte ante esquema alterado, ausencias de credenciales en registros y desactivación sin cortar otros módulos. Sin excepciones al ADR 0042.
- Quedan afuera WhatsApp, B2C, multitenant, escrituras, SQL libre, generación de vistas en el ERP, combinación arbitraria de servidores y despliegue productivo.
