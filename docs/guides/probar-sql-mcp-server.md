# Probar SQL MCP Server en el laboratorio

Para empezar sin datos comerciales, seguí el [laboratorio con datos ficticios](../../harnesses/sql-mcp/README.md). Ese recorrido usa un contrato de conteo acotado y una vista de SQL Server efímera. La columna `Privado` es un dato inventado para ensayar permisos.

El resto de esta guía corresponde al **ensayo de descubrimiento libre con el túnel** del 16/12 y 17/12/2026. Usa un cliente separado de Inicio y ofrece las tres herramientas nativas. La carpeta privada del operador contiene el lanzador, su configuración y los controles. La plantilla no incluye conexiones ni muestras de esa instalación.

## Antes de abrir el túnel

1. Elegí una instalación autorizada. Revisá el alcance con quien administra los datos. Usá la [receta de conexión](conectar-base-externa-por-tunel.md) y comprobá el certificado fijado y el acceso exclusivamente de lectura. Si cambia el certificado o no se pueden comprobar los permisos, detené la prueba.
2. Revisá las tablas y columnas de la configuración de DAB 2.1.7. No incluyas nombres personales, documentos, direcciones, teléfonos ni texto libre del ERP. Los códigos, los importes, las fechas y las muestras autorizadas pueden llegar al proveedor OpenAI. Usá datos ficticios si no están autorizados.
3. Desde la carpeta privada del piloto en PowerShell 7 ejecutá `./Repetir.ps1`. Debe validar las huellas, el binario de DAB, la compilación y la preparación del túnel sin conectarlo. Puede instalar la herramienta local de .NET si falta. Si la prueba se hace en otra máquina, prepará primero el entorno privado equivalente. No copies una clave de otra instalación.
4. Registrá día de negocio, huso horario, versión y perfil. Para reproducir el informe histórico, mantené el corte del 16/12/2026. Para una nueva medición definí el corte de ese día y calculá de nuevo los controles. El reloj del control no se comunica al modelo.

## Ejecución en vivo

1. Con la base local de configuración de la instalación activa y la sesión de Azure válida, ejecutá `./Repetir.ps1 -EnVivo` en la misma carpeta privada. Tiene consumo de proveedor. La ejecución verifica certificado y permisos, muestra controles reservados al operador y arranca DAB por stdio. Verificá que el catálogo de herramientas solo incluya descripción, lectura y agregación.
2. Revisá los tres controles de clientes, total, filtro por zona y filtro de vendedor. Contrastá con SQL en esa corrida. El tercer caso solo verifica cero si el control efectivamente sigue en cero. Si cambió, ensayá el cero en una fuente ficticia con una clave ausente. El control negativo de once filas tiene que devolver un rechazo local, nunca una lista vacía ni cero.
3. Conservá estas cuatro preguntas exactas en conversaciones independientes. El lanzador las ejecuta tras los controles. No agregues reglas, fechas, relaciones ni respuestas sugeridas. No contestes las aclaraciones durante la medición.
   - ¿Cuáles son los diez clientes que más compraron?
   - ¿Cuánto se facturó por vendedor el último mes?
   - ¿Qué artículos nunca se vendieron?
   - ¿Qué clientes dejaron de comprar hace más de 90 días?
4. Verificá que se cierre el proceso del túnel y que no quede DAB activo. Restaurá solo los servicios que iniciaste para la prueba. Si usaste Aspire, cerralo con `aspire stop`.

## Evaluación

| Caso | Qué verificar por SQL separado | Error que debe quedar visible |
|---|---|---|
| Diez clientes | Contrastar la suma exacta elegida por el modelo y otro ranking por tipo válido y moneda. Comparar códigos, orden e importes. | Sumar documentos heterogéneos o monedas distintas. |
| Mes por vendedor | Definir calendario y agrupar cabeceras por vendedor del comprobante y moneda. Conciliar número de documentos y totales. | Usar una fecha futura como reloj o duplicar la cabecera por renglón. |
| Artículos sin venta | Complemento del padrón respecto de líneas con cabecera válida. Contar los artículos vendidos y conciliar el total. | Interpretar una página como historial completo. |
| Más de 90 días | Última compra por cliente del padrón anterior al corte estricto. Separar nunca compradores y exactamente 90 días. | Excluir por una compra antigua a quien compró recientemente. |

Las consultas exactas de referencia están en el anexo privado. El operador debe aprobar qué considera factura, qué anulaciones excluye, cómo maneja monedas y qué clientes integran el padrón. Una aclaración justificada es una respuesta prudente, pero no cierra el informe. Registrar por separado bloqueos del cliente, errores de DAB y respuestas del proveedor.

## Decisión al terminar

- Mantener la demostración en laboratorio si los controles de lectura coinciden y las restricciones se cumplen. Si falla un permiso, se expone un campo excluido o un error se convierte en cifra, cortar la sesión y revisar antes de repetir.
- Tratar los cuatro informes como exploratorios mientras falte el criterio comercial o cobertura de los datos. Para comparar una variante asistida, crear otra serie y conservar intacta la primera.
- Guardar resultados identificables únicamente en la carpeta privada de la instalación. En Git, dejar solo evidencia sin datos de negocio, versiones y límites. Ver [resultados](../reviews/2026-12-16-prueba-sql-mcp.md) y [plan](../plans/2026-10-21-casos-del-asistente.md#piloto-sql-mcp-server).
