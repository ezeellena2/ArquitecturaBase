# TestFeatures: código que solo existe para probar

Aloja entidades, contexto, controllers y dobles técnicos de escenarios de integración. No son funcionalidades de la plantilla.

## Al modificar

- Una pieza exclusiva de prueba se queda acá, nunca en `src` ni en la DI productiva.
- El contexto de prueba conserva la configuración real y agrega solo lo que necesita el escenario.
- Registrá controllers y servicios de prueba desde el arnés; no introducir una ruta de producción para facilitar un test.
- Mantené las mismas restricciones relevantes del modelo real para probar auditoría, borrado, errores y límites.

## Referencias

- [Extensiones del arnés](../../../docs/architecture/backend.md).
- [Entidad de prueba](Widget.cs).
- [Composición exclusiva de tests](../Support/ApiFactory.cs).

El puerto neutral `IStructuredFormPublicationDriver` permite que un test HTTP de composición avance una publicación por ID sin importar otro módulo. El adaptador del módulo dueño ejecuta su worker real; sólo Meta se simula. No registra servicios ni rutas productivas.

`ResponseContractCapture` guarda bytes HTTP intactos sólo cuando está la variable de su cohorte (por omisión FORM_RESPONSES_HTTP_OUTPUT, la de las respuestas de Formularios). Es neutral: un módulo pasa la suya, para que sus ejemplos no caigan en la carpeta de otra cohorte; no agrega rutas ni modifica cuerpos.

`Reports/copy-reports-http-fixtures.ps1` copia al front (`src/test/fixtures/reports-http`) los nueve ejemplos que exporta `ReportsEndpointsTests` con `REPORTS_HTTP_OUTPUT`, con su procedencia para `httpCohort`. Se corre después de los tests, con esa carpeta como `-SourceDirectory`.

`IStructuredFormAppPreviewDriver` conecta el productor del navegador con la semilla de conversación del módulo dueño, sin imports entre módulos. Reutiliza ApiFactory, identidad real, almacenamiento privado y un único Hold opt-in; no registra rutas de prueba ni usa datos de Aspire. El roster de actores queda en el archivo privado temporal; el login se hace por la UI normal. Sólo después de pedir el código se publica el último OTP capturado para ese correo, sin preloguear ni exportar tokens. Se elimina el estado al salir.
