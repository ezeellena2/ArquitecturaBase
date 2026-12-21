# Support: arnés compartido de integración

Contiene `ApiFactory`, helpers de autenticación y scopes de prueba. Configura proveedores reales y dobles del borde para ejecutar escenarios sin servicios de entrega externos.

## Al modificar

- `ApiTestModules` descubre `IApiTestModule` presentes para settings, servicios, inventario y piezas SQL del esquema que EF no modela. Cada aporte vive en Modules/<M>; no agregar partial void con dueño único ni nombres de módulos al núcleo. Ver [ADR 0013](../../../docs/decisions/0013-composicion-de-modulos-en-tests.md).
- Al probar módulos apagados, `ApiFactory` aplica los dobles de servicios sólo a los módulos que compusieron su fuente de permisos en producción. El modelo y las piezas del esquema siguen completos, como en el [ADR 0040](../../../docs/decisions/0040-modulos-habilitados-por-instalacion.md).

- Conservá las opciones de persistencia registradas por producción; el arnés cambia conexión y tipo de contexto para sus piezas de prueba.
- Todo PostgreSQL de las pruebas sale de `ApiFactory.CreatePostgreSqlBuilder()`: `postgres:18.3` con `jit = off`, como Azure. Con el JIT, una consulta grande tardaba segundos sólo en compilarse y cortaba pruebas por timeout.
- El arnés arranca RabbitMQ real por contenedor. Cada base obtiene su propio origen y sus hosts comparten la identidad. `TestDispatchStartup` permite preparar el esquema después de abrir un host de migraciones. `CreateSchemaAsync` agrega el SQL de despacho que no genera EF.
- Una sustitución compartida debe ser explícita y restaurarse al terminar. No filtrar estado entre escenarios.
- Un escenario con base propia (`NewDatabaseConnectionString`) cuyos hosts prenden el trabajo de fondo de los módulos la borra en un `finally` con `ApiFactory.DeleteDatabaseAsync`: sus pools guardan decenas de conexiones 5 minutos, y con las 100 del contenedor ocupadas los tests siguientes de la colección no conectan (53300). Si esos hosts esperan un arranque que reintenta con el reloj, usan `TimeProvider.System`: el reloj falso compartido no avanza solo.
- `CacheTestHost` permite scopes y procesos lógicos independientes sobre Redis real; no reemplazarlo por un diccionario.
- Un test que mide todo el proceso (`GC.GetTotalAllocatedBytes`) va en `AloneTestGroup`, que corre solo después de las colecciones en paralelo; si lo medido es del hilo propio, alcanza con `GC.GetAllocatedBytesForCurrentThread`.
- `ApiTestCollectionFactory` reparte las clases de `ApiTestGroup` en 32 colecciones, cada una con su `ApiFactory`, y `ApiTestCollectionOrderer` larga primero las que más tardaron en la última medición (`api-test-durations.json`; una clase que no figura pesa sus casos al promedio); corren a la vez la mitad de los hilos de la máquina (`xunit.runner.json`). Si los tiempos cambian mucho, `update-api-test-durations.ps1` regenera la medición desde el informe de una corrida entera (`-result-xml`). Con la misma medición, `select-ci-test-part.ps1` reparte las clases en las partes de integración del CI: una clase que tarda mucho sola es el piso de su parte, y conviene partirla por tema con una base común (`FormEndpointsTestBase`, `WhatsAppFormSendingTestBase`). Las colecciones no comparten datos, pero sí el proceso: una escucha de trazas o métricas oye a todos los hosts y elige lo suyo por un identificador del escenario (traza, operación) o por el alcance del medidor. Un doble que es uno por proceso y que cada test reinicia no puede quedar en dos colecciones: sus clases van juntas en una colección propia, con `ICollectionFixture<ApiFactory>`.
- Las claves de OpenIddict y el certificado de Data Protection son uno por proceso (`ApiFactory`): generar claves RSA en cada host era casi toda la CPU de levantarlo, y la corrida levanta cientos (`WithWebHostBuilder`).
- Los helpers no deben ocultar assertions importantes ni convertir una falla del producto en éxito del test.

## Referencias

- [Arnés y dobles](../../../docs/architecture/backend.md).
- [Configuración de la factory](ApiFactory.cs).
- [Hosts de caché](CacheTestHost.cs).

El proveedor efímero de protección se comparte entre clones de una factory. En el arnés compartido el productor de acceso de WhatsApp captura en memoria y `WhatsApp:ProcessAccessInBackground` va apagado para no consumir entregas de un clon con cola real; las pruebas que ejercitan la cola durable prenden ese flag sobre su host y nunca reemplazan la fuente durable por memoria en pruebas transaccionales.
