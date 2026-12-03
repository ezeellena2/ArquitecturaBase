# Files: puerto de contenido privado

`IPrivateFileStore` intercambia streams y claves opacas generadas por servidor, sin SDK, proveedor o HTTP.
El caso de uso consumidor controla permisos, límites, identidad y persistencia de metadatos; no exponer las claves al navegador.

`OpenReadAsync` devuelve null cuando no existe el objeto; el consumidor lo traduce a su error NotFound. Las fallas de infraestructura no se convierten en ausencia. `ReadHeaderAsync` devuelve el tamaño total y los primeros bytes sin cargar el objeto entero, o null si no existe. `IPrivateFileUploadGrantIssuer` emite la única excepción de subida directa: un permiso temporal (hasta una hora) sólo para crear (`c`) una clave armada por el servidor.

`WriteOnceAsync` crea sólo si la clave no existe: true significa creación, false conserva el objeto existente, sin comparar ni reemplazar bytes. El consumidor reconcilia la copia real con `OpenReadAsync`; otras fallas se propagan y no equivalen a ausencia. `WriteAsync` mantiene la sobrescritura idempotente de capturas.

`ListAsync` devuelve con cada objeto su versión opaca (el ETag en Azure) y `DeleteIfUnchangedAsync` borra sólo si el objeto conserva esa versión; lo usa la limpieza, y `DeleteAsync` sigue siendo el borrado incondicional de quien es dueño de la clave.

`IImageInspector` lee el formato (PNG o JPEG) y las medidas de una imagen desde sus bytes, sin decodificar píxeles; null si no es una de esas dos. Lo usa el logo y el ícono de la instalación (ME2), que deciden con `BrandImage.Allows` si la forma les sirve.
