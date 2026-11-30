# Soporte: pruebas de integración

`HelpdeskTestModule` prende el módulo en la Api de los tests contra un sitio de Jira inventado y lleva el inventario de sus rutas; ningún test llama a Jira. `HelpdeskCompositionTests` prueba la composición: prendido, `installedFeatures` trae `helpdesk`; sin la dirección, la Api arranca sin él; a medias, el host no arranca (`ValidateOnStart`) y el mensaje no trae el token; el catálogo tiene los permisos, y la convención de rutas saca sólo los controllers del módulo. Los que lo apagan o lo dejan a medias usan `WithWebHostBuilder`. `HelpdeskRequestPersistenceTests` guarda un pedido con dos capturas y lo vuelve a leer con el repositorio, y prueba la clave de ticket única; cada test borra lo suyo. Docker es obligatorio.

Hereda las instrucciones del proyecto. Su decisión es el [ADR 0036](../../../../docs/decisions/0036-soporte-como-modulo-opcional.md); la regla, [Soporte](../../../../docs/features/soporte.md). No importar otros módulos.
