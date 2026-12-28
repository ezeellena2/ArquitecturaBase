# ArtificialIntelligence: dobles tipados del motor

Capacidades ficticias y payloads tipados para probar catálogo, permisos y propuestas sin proveedores ni UoW. No crear puertos productivos sólo para estos dobles. Hereda las reglas de tests y del módulo.

AssistantEngine es el único lugar que construye el motor, el armado del pedido y la aceptación: cuando una pieza se muda, cambia ahí y no en cada prueba.

AssistantOperationsFixture usa la política de aceptación real con puertos en memoria y FakeUnitOfWork: observa un límite por aceptación, replay antes de cuota y procedencia sellada. Su protector cuenta descifrados para probar rechazos por contexto o permisos antes de leer contenido, y `ContextOf` dice con qué propósito y datos se cifró cada uno. No ejecuta proveedor ni demuestra restricciones PostgreSQL.

AssistantAudioExecutionFixture usa Context/Dispatch/Get reales y descriptores ficticios cifrados para verificar el propósito técnico sin herramientas ni permisos prestados. No demuestra almacenamiento privado real, HTTP ni restricciones PostgreSQL.

AssistantAudioExecutionFixture conserva el ChannelId del propósito técnico y permite observar el aviso neutral después del cierre; FakeUnitOfWork mantiene los controles de commit fallido y rollback.

AssistantDocumentExecutionFixture hace lo mismo para ReadDocument, con un descriptor ficticio y DocumentConversationClient.

`FictionalCredentials` es la política de la clave guardada que reciben los guards de prueba (I7): toda clave se lee como una ficticia, salvo `UnreadableKey`, que representa una clave que la instalación ya no puede descifrar.
