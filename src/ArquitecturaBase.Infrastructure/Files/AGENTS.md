# Files: contenido privado en Azure Blob

Implementa el puerto neutral `IPrivateFileStore`; el consumidor autoriza y guarda los metadatos en su transacción.
- SDK de Azure sólo acá. Credencial explícita: AzureCli, VisualStudio, ManagedIdentity o ConnectionString (Azurite local). Sin fallback ni credenciales en logs.
- No crear contenedores al arrancar; se provisionan privados fuera de la API. Nunca devolver URLs o SAS al navegador, salvo la única excepción de `AzureBlobUploadGrantIssuer` (`IPrivateFileUploadGrantIssuer`, ADR 0036, fase 3): un SAS para una clave que arma el servidor y por hasta una hora, sin permitir leer, listar ni sobrescribir. En modos cloud (`ManagedIdentity`, `AzureCli`, `VisualStudio`, con `GetUserDelegationKey`) y sobre HTTPS emite sólo `sp=c` (`Create`) y `spr=https`. Sólo en el emulador local Azurite (`ConnectionString` sobre `http://`), donde Azurite rechaza `sp=c` en `Put Block`/`Put Block List`, emite `sp=cw` con `HttpsAndHttp`, habilita CORS (`PUT,OPTIONS`) en el emulador y el cliente manda `If-None-Match: *` en `CommitBlockList` para no sobrescribir. `ReadHeaderAsync` lee el tamaño total y los primeros bytes de un objeto sin bajarlo entero.
- Claves determinísticas del servidor: sobreescribir y borrar son idempotentes; reintentos del SDK, sin staging ni estados durables.
- Pruebas de configuración sin red; contenido/reescritura/borrado contra Azurite al cierre. Azure real se prueba cuando exista la cuenta (ADR 0012).

SkiaSharp crea miniaturas JPEG de JPEG/PNG y respeta orientación sin reescribir el original; el paquete Linux acompaña el despliegue. OpenMcdf inspecciona los streams CFB de Word/Excel antiguos, sólo desde `CompoundDocument`, que usa también quien necesita saber qué trae un CFB (un Excel viejo o uno con contraseña). OOXML se verifica por su manifiesto y parte principal con ZIP/XML de la BCL, sin renderizar ni ejecutar documentos; esa verificación y la del PDF viven en `DocumentSignature`, que usa también quien necesita aceptar un documento igual que las subidas. Hash y límites se verifican antes de almacenar.

`FileContentProcessor` comprueba directamente el stream seekable que entrega el multipart de Formularios. Las firmas, el hash y las miniaturas conservan las mismas reglas que para los archivos que llegan en memoria desde los canales.

F5: limpieza técnica cada hora de objetos mayores a un día sin metadata confirmada; borrar original y miniatura es idempotente. La limpieza borra con el ETag del listado (`DeleteIfUnchangedAsync`, If-Match): un objeto que se volvió a subir con la misma clave después del listado queda (N28). No alcanza para quien reaprovecha un objeto con `WriteOnceAsync` sin reescribirlo. Los archivos confirmados siguen a su respuesta y no a la retención del chat. Las subidas se completan antes del commit de metadata, nunca dentro de una transacción PostgreSQL.

El lector devuelve ausencia para un blob 404; no transforma otras fallas de Azure en ausencia. Fotos: comprobar dimensiones originales antes de decodificar (16.384 por lado y 32 Mi píxeles). Imágenes como documento se inspeccionan sin rasterizar. Documentos dañados devuelven tipo inválido, no excepción recuperable.

G2: `WriteOnceAsync` usa la condición Azure If-None-Match:* para conservar el primer objeto y sus headers. Sólo BlobAlreadyExists (409) o ConditionNotMet (412) significan que ya existe; otras fallas siguen siendo técnicas. Las carreras se prueban con dos stores y Azurite en la integración final.

`SkiaImageInspector` implementa `IImageInspector` con el códec de SkiaSharp: lee el encabezado y nunca decodifica; un archivo dañado devuelve null, no excepción.
