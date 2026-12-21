# Salida de red restringida de la Api: diseño de referencia

Baja a recursos de Azure, script y pruebas lo que el [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md)
pide en su punto 5: la Api de una instalación no abre conexiones hacia redes privadas ni hacia direcciones link-local.
Esa restricción es la que contiene la redirección del login de SQL Server que quedó de la revisión integral del
2026-12-12 (M9 y M10).
- **Trabajo:** [AB-357](https://ezequielellena0003.atlassian.net/browse/AB-357).
- **Decisiones y tareas:** [plan de módulos por instalación, sección 10](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#10-salida-de-red-restringida-antes-de-la-primera-base-externa).
- **Estado:** descartado el 2026-12-21. El titular decidió no restringir la salida de red
  ([ADR 0041, enmiendas](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md#enmiendas)). Queda como
  referencia por si una instalación lo exige.

## 1. El riesgo que contiene

- **La redirección.** Al entrar a un SQL Server, el servidor puede contestar «conectate a este otro»: es el
  enrutamiento de Always On o el *redirect* de Azure SQL. SqlClient 6.1.8 lo sigue siempre y no tiene una opción para
  rechazarlo, así que abre otra conexión sin pasar por la política de destinos del módulo.
- **Lo que ya cierra el código.** La conexión no pide sólo lectura ni recuperación de sesión, y exige un certificado:
  con `Mandatory` o `Strict`, uno válido para el nombre configurado; por el túnel, el certificado fijo (AB-353).
  `ExternalDatabaseLoginRedirectTests` prueba que un servidor con otro certificado, o sin uno de confianza, no recibe el
  login ni puede desviarlo.
- **Lo que queda.** El servidor que tiene la clave del certificado fijo sí puede desviar a la Api hacia cualquier
  dirección y puerto. La contraseña no le llega a un tercero, porque el login sólo viaja a quien tenga esa misma clave.
  Lo que gana quien controla ese servidor es que la Api abra conexiones hacia direcciones internas.
- **Gravedad.** Baja mientras ninguna instalación tenga una base externa conectada. Con la primera, entre baja y media:
  para aprovecharlo hace falta controlar el SQL Server de la empresa, y no expone datos de la app.

## 2. Punto de partida (2026-12-13)

- **Sin red propia:** dev y las instalaciones de clientes corren en entornos de Container Apps con perfiles de carga
  (sólo el perfil `Consumption`). La Api puede abrir conexiones hacia cualquier dirección.
- **No se agrega después:** un entorno no cambia de tipo de red una vez creado
  ([Microsoft](https://learn.microsoft.com/azure/container-apps/networking)), y sin red propia no hay forma de
  restringir la salida. Restringirla es crear un entorno nuevo.
- **Cambia la dirección:** cada entorno tiene su propio dominio generado, así que un entorno nuevo cambia la dirección de
  las instalaciones que no tienen dominio propio.
- **Sin uso todavía:** ninguna instalación de cliente tiene un túnel, y sus logs de los últimos 30 días no muestran uso
  de Bases externas.

## 3. Diseño

### 3.1. Red de la instalación

- **Red virtual** `vnet-arquitecturabase-<instalación>`, con un rango privado propio y sin peering.
- **Subred dedicada** al entorno, delegada a `Microsoft.App/environments`. Con perfiles de carga Microsoft pide como
  mínimo `/27`, y el tamaño no se cambia después: se usa `/26` para dejar margen.
- **NSG** `nsg-arquitecturabase-<instalación>`, asociado a esa subred.
- **Entorno nuevo** con esa subred (`az containerapp env create --infrastructure-subnet-resource-id`), con perfiles de
  carga y el ingreso público como hoy. El nombre lleva un sufijo propio, porque convive con el entorno viejo durante la
  mudanza.

### 3.2. Reglas de salida del NSG

En orden de prioridad:

1. **Lo que necesita Container Apps:** las reglas de salida que Microsoft documenta para entornos con perfiles de carga
   ([integración con firewall](https://learn.microsoft.com/azure/container-apps/firewall-integration)). Se toman de esa
   tabla al implementar, no de memoria.
2. **La propia subred:** el ingreso interno de Redis y el balanceador del entorno.
3. **Se niegan las redes privadas** (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`) **y link-local**
   (`169.254.0.0/16`). Si la plataforma necesita alguna de esas direcciones, aparece en la tabla del punto 1 o en la
   prueba de dev, y se abre sólo esa.
4. **El resto de internet queda abierto.** Los proveedores de IA, las conexiones MCP y otros destinos los configura cada
   instalación, y un NSG filtra por dirección, no por nombre. PostgreSQL, Storage, Meta, Jira, el SMTP, ARCA y Cloudflare
   (el túnel) son destinos públicos.

### 3.3. Lo que no cambia

La imagen, PostgreSQL, Storage y sus datos, y la identidad con la que publica GitHub. Redis se crea vacío, como en
cualquier reinicio: los turnos de WhatsApp tienen su copia en PostgreSQL (RD4).

### 3.4. Lo que se descarta

- **Azure Firewall con reglas por nombre:** filtraría por FQDN, pero cuesta cientos de dólares por mes por instalación,
  y eso es desproporcionado para el riesgo que queda ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
- **Un proxy TDS dentro de la Api:** ya lo descarta el ADR 0041.
- **NAT Gateway:** sólo da una IP de salida fija. Sirve si un cliente quiere abrir su firewall a esa IP, y por eso queda
  como una decisión aparte.

## 4. La mudanza de una instalación

En paralelo y en el mismo grupo de recursos, para poder volver atrás:

1. **Provisionador:** crea la red, el NSG y el entorno nuevo, y la Api y Redis nuevos con nombres propios. El script ya
   acepta `ACA_ENV`, `APP` y `REDIS_APP`.
2. **Secretos:** se copian todos los de la Api vieja a la nueva sin pasar por disco, salvo la conexión a Redis, que
   apunta al Redis nuevo.
   - **Qué se copia:** los anillos de IA, ARCA, bases externas y MCP, la clave del código de ingreso, los certificados
     de firma, cifrado y protección de datos, y los tokens de los túneles.
   - **Por qué no se generan:** si el script generara anillos nuevos, los datos cifrados en PostgreSQL quedarían
     ilegibles. Es el riesgo principal de la mudanza.
   - **Prueba:** lleva la suya con el `az` simulado.
3. **Accesos:** el firewall de PostgreSQL con la salida nueva, los roles de la identidad nueva sobre Storage y el
   registry, y las variables del environment de GitHub (`AZURE_CONTAINER_APP`).
4. **Publicar** el mismo paquete con «Publicar un paquete probado». La publicación aplica las migraciones y apunta el
   webhook de WhatsApp al origen nuevo.
5. **Comprobar** (sección 5) y avisar la dirección nueva, o pasar al dominio propio si se decidió.
6. **Borrar** la Api, Redis y el entorno viejos cuando la nueva esté probada.

## 5. Cómo se comprueba

Primero en dev, después en la instalación:

- **La app:** el arranque es sano, `/health` responde Healthy y la web, 200.
- **Sus servicios:** responden PostgreSQL, Redis, Storage con identidad administrada y los logs en Log Analytics.
- **La regla:** desde el contenedor de la Api, una conexión hacia una dirección privada y otra hacia `169.254.169.254`
  fallan, y una hacia internet funciona.
- **El túnel real:** el ciclo completo, con DNS, TLS, el certificado fijo y la credencial de lectura.

## Referencias

- [Bases externas](../features/bases-externas.md) y su [receta del túnel](../guides/conectar-base-externa-por-tunel.md).
- [Revisión integral del 2026-12-12](../reviews/2026-12-12-claude-revision-integral.md), paso 8.
- [Despliegue en Azure](../deploy/README.md) y [`provision-azure.sh`](../deploy/provision-azure.sh).
