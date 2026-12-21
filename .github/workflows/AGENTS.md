# Workflows: build y despliegue

`deploy.yml` obtiene ambos repositorios, verifica React y .NET, genera una imagen conjunta y el bundle EF, y despliega a Azure dev solo con DEV_DEPLOY_ENABLED=true. Con dev apagado, la corrida verde igual sube su imagen al registry sin tocar dev (`push-image`, AB-418), para que un cliente pueda publicarla. `publish-azure.yml` es el paso que publica un paquete en una instalación, compartido por dev y por `deploy-production.yml`. Este último promueve desde main el paquete de una corrida verde de dev, sin compilar, a un cliente (`prod-<cliente>`, con aprobación del titular) o a `dev` con la corrida elegida expresamente. Es configuración de operación del backend; el workflow del front solo solicita `deploy.yml`. Los `bot-*.yml` son el [bot de desarrollo](../bot/AGENTS.md): planifican, programan una subtarea por corrida y siguen la suite y el despliegue, sin publicar.

## Al modificar

- Las pruebas corren en shards paralelos: Playwright en Windows con referencias del mismo sistema, vitest y .NET: las unitarias en un trabajo y la integración en `BACKEND_PARTS` partes parejas por el tiempo medido de cada clase (`select-ci-test-part.ps1`, AB-439); cada artefacto lleva su shard. El build exige el mismo commit del front en todos, además de lint.
- Los `dotnet test` del backend llevan `HANG_OPTIONS` (HangDump de Microsoft Testing Platform): si en 10 minutos no termina ningún test, el log nombra los que siguen corriendo y el proceso se corta. Cada proyecto de tests referencia la extensión desde `tests/Directory.Build.props`, porque una opción que un proyecto no conoce lo hace fallar.

- Conservá el orden migración antes de revisión nueva: una migración fallida no debe publicar código contra un esquema incompatible.
- Incluí todo dist en wwwroot, verificá la integridad del publicado y registrá ambos commits. Un paquete superado por main se omite; no uses latest para elegir la revisión.
- Sólo dev sube la imagen. Cada instalación crea su revisión con la huella (`@sha256:`) que la imagen tiene en el registry, y sólo si su configuración es la del paquete; un cliente sólo lee el registry (AB-369). `publish-azure.test.mjs` y `registry-access-script.test.sh` fallan si la revisión va por etiqueta o si un cliente recibe AcrPush.
- Construí la imagen desde el publicado y el script de arranque de `docs/deploy`. La API lleva su nodo privado. Exigí `Messaging__Origin` estable por instalación y rechazá una conexión externa al broker. Para el primer corte seguí la [guía de mensajería](../../docs/guides/mensajeria-rabbitmq.md).
- Antes de subir la imagen, el deploy exige los probes Startup y Liveness en `/alive` y Readiness en `/health`, sin configurarlos.
- Conservá la exclusión entre despliegues (una publicación por environment) y la espera de la revisión concreta antes de probar salud, SPA y discovery en el issuer configurado. La pipeline no resetea la base ni crea infraestructura: la crea `docs/deploy/provision-azure.sh`.
- Un cambio de formato o alias de los turnos, incluida la reversión desde Dev, sigue el [corte de WhatsApp](../../docs/guides/despliegue.md#cambio-de-clave-de-los-turnos-de-whatsapp) del workflow compartido.
- Un cliente sólo recibe paquetes de `deploy.yml` en main terminados en verde; nada se compila para producción. Su número de WhatsApp recibe un webhook propio hacia su origen; el de dev no se toca.
- Los secretos salen de GitHub/Azure; no escribir conexiones o credenciales reales en YAML ni logs. La identidad de Azure usa OIDC. Las migraciones leen el secreto `db-connection` de la Container App (el mismo de la Api) y lo enmascaran; GitHub no guarda la conexión.
- Un agente del bot puede escribir en el caché de Actions de `main` (AB-128), y lo restaurado corre en el trabajo: `build`, que arma el paquete, no usa caché (`package-manager-cache: false`), y tampoco los trabajos con credenciales. Las pruebas lo conservan: no publican ni tienen más credencial que un `GITHUB_TOKEN` de lectura.
- Los valores de conexión de diseño del bundle permiten construir el contexto; no sustituyen las conexiones de ejecución de PostgreSQL y Redis.
- Si se abre el firewall del runner, el cierre corre también al fallar. Revisá la documentación de despliegue junto a cambios del workflow.
- En `bot-programar.yml`, los agentes corren en `trabajar` y `revisar`, que no nombran otro secreto que el token de Claude: Jira y la App van en `elegir`, `entregar` y `aplicar-revision`, en otras máquinas, con el token de la App pedido con los permisos justos. Ningún `bot-*.yml` escribe con el `GITHUB_TOKEN`.
- `deploy.yml` con `ticket` es la suite completa de un ticket del bot: prueba el front de `frontend_ref`, corre desde la rama `bot/AB-<n>` en el grupo `suite-<ticket>`, no guarda el paquete y no publica. Se llama «Suite completa AB-n», que es lo que busca `bot-seguimiento.yml`.

## Referencias

- [Flujo de despliegue](../../docs/guides/despliegue.md).
- [Recursos de Azure](../../docs/deploy/azure-setup.md).
- [Ambiente dev y configuración de GitHub](../../docs/deploy/azure-dev.md).
- [Producción por cliente](../../docs/deploy/produccion-por-cliente.md).
- [Bundle de migraciones](../../docs/guides/migracion.md).
