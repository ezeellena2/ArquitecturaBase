# Hosting: un origen para SPA y backend

Configura headers de seguridad, proxies de confianza y el fallback del SPA. El navegador usa un origen para HTML, API y OpenIddict.

## Al modificar

- `ModuleSwitches` captura `Modules:<Módulo>:Enabled` al arrancar. `Program.cs` y `DisabledModuleRouteConvention` usan la misma instancia para componer servicios y rutas, según el [ADR 0040](../../../docs/decisions/0040-modulos-habilitados-por-instalacion.md). Prender uno que el paquete no trae corta el arranque.
- El código propio de una empresa entra por `Program.PrivateModules.cs`, vacío acá: el armado privado agrega la otra parte. Un `PrivateModule` viene apagado y sólo lo prende una instalación que tiene asignada (`Installation:Id`, [guía](../../../docs/guides/codigo-propio-de-una-empresa.md)).
- `BackendPrefixes` es una lista manual. Un prefijo nuevo se agrega junto a sus pruebas y al proxy de Vite para que un 404 técnico no sea HTML con 200.
- Preservá cookies, issuer y Host público al configurar proxies. No agregar CORS para separar el SPA del backend.
- Los headers y el fallback tienen comportamiento diferente en Development y Production; verificá archivos estáticos, rutas SPA y rutas técnicas inexistentes.
- `UseSpaStaticFiles` guarda un año (`immutable`) sólo lo de `/assets`, que Vite nombra por hash. El resto de los archivos y el `index.html` van con `no-cache`: `silent-renew.html` se abre en cada carga y nombra assets por hash. Un archivo sin hash no va en `/assets`.
- Los archivos web de un módulo privado van en `/assets/modules/<Id>/` y dan 404 si esa instalación no lo tiene prendido (`PrivateAssetFileProvider`): un paquete trae los de todas las empresas. Decide por el archivo encontrado, no por la dirección pedida. Con `HasLanding`, la presentación pública suma `private-landing:<Id>` a `installedFeatures` y el front muestra esa portada.
- No aceptar forwarded headers de cualquier origen sin la configuración de confianza documentada.

## Referencias

- [Actualizar los cuatro lugares](../../../docs/guides/prefijo-de-backend.md).
- [Hosting del SPA](../../../docs/architecture/backend.md).
- [Pruebas de hosting](../../../tests/ArquitecturaBase.Api.IntegrationTests/Hosting/SpaHostingTests.cs).

Los PDF privados se previsualizan en iframe con URL blob del mismo navegador; `frame-src` admite blob, pero `script-src` conserva sólo el origen propio. La API sigue sirviendo el contenido con permiso y no-store.

La vista oficial de un formulario en WhatsApp es la página de Meta en un iframe (VO1-A, 2026-11-06): `frame-src` suma sólo `https://business.facebook.com`, el host que valida `WhatsAppFlowClient`. Sin esa entrada el marco quedaba bloqueado en producción; en desarrollo Vite sirve la página sin esta política.

Los audios privados se reproducen con una URL blob creada desde el GET autenticado; `media-src` permite sólo self y blob. No amplía `script-src`, y el GET conserva permiso y no-store. Con `FileStorage` prendido, `connect-src` suma únicamente el origen del Storage (`IPrivateFileUploadGrantIssuer.UploadOrigin`) para subidas directas con SAS de un solo uso.

`HangfireDashboardExtensions` mapea `/hangfire` detrás de la cookie `IdentityConstants.ApplicationScheme` y el permiso `settings.manage` (`RequireAuthorization`, sin tokens en la URL ni caer en el límite anónimo, ADR 0039, MW6). `/hangfire` está en `BackendPrefixes` y en `vite.config.ts`, y `SecurityHeadersExtensions` abre `'unsafe-inline'` en `script-src` únicamente en ese prefijo.
