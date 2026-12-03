# Helpdesk: pruebas de arquitectura

Leer [Soporte](../../../../docs/features/soporte.md) y la [guía para quitarlo](../../../../docs/guides/quitar-soporte.md).

`HelpdeskArchitectureContribution` aporta el dueño (`HelpdeskAdvisoryLockKeys`) y el prefijo (`helpdesk:`) de los locks del módulo. `HelpdeskRemovalGuideTests` lee la guía de retirada y verifica dos cosas: que nombre, entre backticks, cada sección del `.editorconfig` que apunta a `Modules/Helpdesk`, y que la búsqueda de «Sin rastros» (su patrón, sus flags y sus exclusiones) sólo encuentre, fuera de las carpetas del módulo, archivos que la guía manda editar (por su ruta o su nombre entre backticks). Como `git grep`, lee sólo los archivos versionados (`git ls-files`): lo que git ignora, como el React copiado a `wwwroot` o un `dotnet publish` local en `.artifacts`, no cuenta. Si suma una coincidencia del núcleo, se ajusta el patrón, no la lista de archivos. Se borra con el módulo.
