# AB-352 · Herramientas de ArquitecturaBase y conexiones MCP en Inicio, WhatsApp y Claude

> Para implementar, usar `subagent-driven-development` o `executing-plans` por paso. Actualizar las casillas y la evidencia aquí. Este es el plan único de CQ, cliente MCP, publicación y guía por instalación.

**Objetivo acordado el 17/12/2026.** Cada usuario registrado, validado y activo de la aplicación puede autorizar a Claude para consultar dos servidores según sus permisos. Desde Inicio y WhatsApp puede combinar lecturas internas y de cualquier servidor MCP compatible en una misma respuesta. La referencia de aceptación es el dato real de la empresa contrastado con su sistema de origen.

**Arquitectura propuesta.** Un motor de IA y un registro de herramientas. Los módulos internos ejecutan sus casos de uso en el mismo proceso. El cliente MCP invoca a servidores independientes por HTTPS. El servidor de ArquitecturaBase publica las capacidades propias autorizadas para otros clientes. SQL MCP Server corre en su propio contenedor dentro de la misma Container App que la API. Cada réplica reutiliza el cliente del túnel ya instalado para Bases externas.

**Tecnología.** .NET 10, OpenIddict, PostgreSQL, React, MCP Streamable HTTP, SQL MCP Server de Microsoft (DAB), SQL Server y `cloudflared`. Los módulos opcionales se integran mediante puertos de Application.

## Objetivo de entrega y estado

**Fecha solicitada 18/12/2026 a las 10.30 de Argentina. Riesgo alto.** El alcance se mantiene completo. Con menos de 20 horas al iniciar la revisión, falta construir y validar varias rutas de identidad, red, ejecución y entrega. Una demostración local no acredita el uso real. Las horas de control siguientes son propuestas de verificación, sin garantía de entrega.

| Control (Argentina) | Evidencia que se necesita | Si falta |
|---|---|---|
| 17/12, durante el desarrollo | Inventario de red, prueba aislada de DAB, cuentas de prueba con permisos distintos, contrato de identidad y pruebas de denegación. | Registrar el impedimento concreto. Continuar pruebas independientes. |
| 17/12, cierre del día | Dos recursos HTTPS con inicio de sesión de la app, herramientas filtradas, revocación y cruce con evidencias en ambos canales en Dev. | No habilitar la ruta pendiente con claves compartidas ni quitar controles. |
| 18/12, 08.30 | Versión candidata con pruebas completas, túnel verificado y estado de los requisitos de producción registrado, ensayo de reversión y acceso de titulares para la validación real. | Mantener desactivado cada recorrido que no haya pasado sus controles. |
| 18/12, 10.00 a 10.30 | Recorrido real en Claude, Inicio y WhatsApp, comparación con el ERP y negativa de otra cuenta. Registrar revisión, hora y resultado sin datos privados. | Informar por separado qué funciona, qué se simuló y qué sigue bloqueado. |

### Recorrido que cierra la entrega

- [ ] Una persona abre la guía de su empresa. En Claude agrega ambos conectores, inicia sesión en la app si hace falta, ve qué cuenta usa y autoriza cada recurso. Puede consultar una herramienta interna y una de gestión en la misma conversación. Registrar qué herramientas invocó Claude, sin garantizar su elección en todos los pedidos.
- [ ] Una segunda cuenta con otro conjunto de permisos ve un catálogo distinto. Intentar la llamada directa a una herramienta prohibida y cruzar los tokens de los dos servidores. Ambas pruebas se rechazan antes de consultar. Revocar una autorización y confirmar que el otro acceso autorizado sigue vigente.
- [ ] El mismo titular consulta desde Inicio y su WhatsApp vinculado. Probar «¿Cuál es el artículo 10?» y luego «¿Cuánto queda en el depósito 2?». Comparar en el mismo momento, unidad, filtro y zona horaria con el ERP. Repetir con una pregunta que combine un formulario y el ERP.
- [ ] Dar de alta otra instalación con configuración, marca y datos diferentes y conectar un MCP de otro proveedor sin cambios en el motor. Cero lecturas entre instalaciones. Agregar, pausar y retirar una herramienta sin desplegar código.
- [ ] Probar al titular sin permiso, sin validar, desactivado y desvinculado durante la operación. Verificar que no aparezca el resultado en historial, bandeja compartida ni notificación. La entrega ya enviada al teléfono y los datos ya entregados a un cliente externo no se pueden recuperar.

## Dos servidores por instalación y un motor compartido

```text
Inicio ─────┐
            ├─ Motor de IA → catálogo permitido para esa cuenta y ese canal
WhatsApp ───┘                 ├─ ejecución local → servicios internos ← MCP ArquitecturaBase ← Claude
                             └─ cliente MCP ───→ MCP de gestión ← Claude
                                       │            └─ API → DAB local → túnel compartido → SQL Server de lectura
                                       └────────→ otros MCP compatibles
```

| Recorrido | Responsable | Límite |
|---|---|---|
| Inicio y WhatsApp | El [motor común](../decisions/0020-motor-unico-de-ia-con-capacidades.md) selecciona herramientas y reúne evidencias. | El canal comprueba quién recibe. Las reglas de Formularios por recepción, aprobación y rechazo siguen en su módulo. |
| MCP ArquitecturaBase, por ejemplo `/mcp/arquitecturabase` | Publica únicamente capacidades propias habilitadas. Reutiliza permisos, validaciones y servicios de Formularios, Catálogos y otros módulos instalados. | Sin llamadas HTTP de la app a sí misma, sin segunda inferencia y sin republicar un MCP ajeno. |
| MCP de gestión, por ejemplo `/mcp/gestion` | La API autoriza el recurso y llama al contenedor DAB privado de su réplica. El acceso HTTPS autorizado llega al mismo servicio desde Claude y el cliente MCP de la app. | SQL permanece privado. Sin lanzar procesos por turno, bifurcar DAB ni presentar al usuario un tercer conector. |
| Claude | El cliente selecciona y puede combinar los resultados de sus dos conectores autorizados. | Cada servidor controla lo que expone y acepta. La app no controla el razonamiento ni la transferencia posterior entre herramientas dentro de Claude. Publicar solo datos aptos para ese uso. |

**Reglas vigentes.** El [ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md) restringe el consumo actual a Inicio, una tanda externa, sin mezcla sensible ni propuestas. Las ampliaciones requieren las enmiendas y pruebas de este plan antes de habilitarlas. El [piloto integrado](../decisions/0052-piloto-sql-mcp-server.md) se retiró en `2397db780`. No reintroducirlo. El cliente local en `60ecaff55` y el front en `2a38a0e4` ya contemplan esquemas compuestos. Falta comprobar la cadena completa.

**Relación con CQ y BX.** CQ1 usa Bases externas para aprobar fuentes y una vista común para permisos y canales. [BX](2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13) conserva la copia de listas para catálogos. CQ consulta en vivo. Compartir definición y prueba con BX-E1 donde corresponda, según el [ADR 0047 en propuesta](../decisions/0047-lecturas-definidas-sobre-bases-externas.md) y la [revisión de CQ](../reviews/2026-12-13-codex-lecturas-definidas-bx-cq.md). El uso por empleados vinculados queda incluido. CQ2, acceso de clientes finales solo a sus propias filas, requiere que el origen imponga la identidad verificada y un ADR propio. No inferirla de un teléfono o parámetro del modelo.

## Orden único de implementación

| Paso | Entrega y referencias anteriores | Dependencia para activar |
|---|---|---|
| 0 | Contratos, riesgos de auditoría y prueba del túnel (MCP-0) | Se puede ensayar con datos ficticios desde el comienzo. |
| 1 | Identidad de la app y permisos para ambos recursos, cuentas externas | Antes de exponer datos privados. |
| 2 | Servidor propio, acceso protegido a gestión y guía para Claude (MCP-4) | 0 y 1. Una lectura interna existente basta para probar publicación. |
| 3 | Cliente por URL, OAuth saliente, catálogo unificado e Inicio (MCP-3, CQ-E2) | 0 y 1. El cliente puede probar servidores independientes mientras se prepara 2. |
| 4 | Lecturas combinadas, continuaciones y memoria | 3 y enmienda de aislamiento. |
| 5 | WhatsApp con respuesta fundamentada y entrega privada (MCP-5) | 3 y 4. Probar la salida del canal en paralelo con dobles. |
| 6 | Editor sin código, fuentes y paquetes (CQ-E0/E1, MCP-1/2/6/7) | Una definición nueva requiere fuente probada. No bloquea herramientas nativas. |
| 7 | Transferencias controladas, propuestas y acciones confirmadas | 1 a 5 y permisos específicos según el canal. |
| 8 | Pruebas cruzadas, activación gradual y reversión | Validar cada recorrido con sus dependencias. |

## 0 · Verificación inicial y red

### Auditoría del 17/12/2026

Cruce con la auditoría independiente de Antigravity en `docs/reviews/2026-12-17-auditoria-cliente-mcp-y-dab-antigravity.md`, sección 7, sobre `60ecaff55` y `2a38a0e4`. Cada ID conserva su prueba de cierre. Una recomendación de la auditoría requiere confirmación en el código y sus pruebas. A1 y A2 se resuelven separando la comparación local de la transferencia entre servidores. Se necesita el servidor propio desde el comienzo para ofrecer capacidades internas en Claude.

| ID | Paso | Prueba y cambio |
|---|---|---|
| A1 | 4 | Probar descripción, lectura, detalle y cursor con un proveedor que emite una sola llamada por respuesta. Conservar aislamiento por cadena. |
| A2 | 4 | Reproducir artículo 10 y depósito 2 en dos turnos. Recuperar solo una referencia autorizada y volver a leer. Bloquearla al cambiar titular, permisos o fuente. |
| A3 | 4 | En `AiAssistantEvidenceVerifier` probar una aclaración con el identificador exacto del pedido. Rechazar cifras nuevas, subcadenas y totales inventados. No admitir respuestas fácticas sin evidencia. |
| A4 | 3 | En `StreamableHttpMcpClient` y `McpResponseReader` distinguir 401, 403, error JSON-RPC, `isError`, formato inválido y caída. Errores locales saneados, sin reflejar instrucciones del servidor. |
| A5 | 3 | Probar texto mayor a 1.500 caracteres, descripción remota mayor a 300, Unicode y presupuesto en bytes. Marcar truncamiento explícito, preservar lectores previos, revisar el resumen aprobado y prohibir totales parciales. |
| A6 | 0 | En `McpAddressPolicy` y `McpTransportPolicyTests` intentar la siguiente IP pública ya validada si falla la conexión inicial. Una sola resolución y plazo. Rechazar cualquier mezcla con IP privada antes de conectar. Probar cancelación, fallo total y ausencia de reenvío HTTP. |
| A7 | 5 | Probar una respuesta de lectura verificable en WhatsApp, los números sustentados, la privacidad en bandeja y la revocación durante el envío. |
| M1 | 3 | En `McpToolSchema` y su editor distinguir nulo de ausente, probar formato, longitudes, enumeraciones amplias y texto multilínea. Validar toda restricción admitida y explicar incompatibilidades sin ignorarlas. |
| M2 | 3 | Separar capacidad administrativa y ofertas por turno. Alcanzar la herramienta 28 con 16 definiciones totales incluyendo el cierre. |
| M3 | 3 | Reproducir coincidencias de un secreto corto sin exponerlo. Validar altas y rotación sin romper credenciales existentes. Probar cierre de sesión HTTP cuando se negocie, incluidos cancelación, 405 y servidor sin sesión. |
| B1 | 3 | En `McpTools` y `McpToolDialog` distinguir herramienta retirada de esquema incompatible mediante un motivo explícito del servidor en el contrato. Un esquema nulo por sí solo es ambiguo. Probar aviso y deshabilitación sin reaprobar una herramienta ausente. |
| B2 | 0 | Retirar referencias activas al piloto y contrastar `git status` de ambos repositorios. Excluir binarios temporales, archivos ajenos y trabajo concurrente de los commits. |

### Contenedor SQL MCP en la misma Container App

**[ADR 0053](../decisions/0053-sql-mcp-en-la-replica-de-la-api.md) del 17/12/2026.** Mantener una entrada HTTPS en la API. Las dos rutas MCP públicas se distinguen por recurso y audiencia. La API es responsable de la autorización de gestión antes de acceder a DAB. El cliente genérico de MCP remotos mantiene la prohibición de destinos privados. El acceso interno se limita al destino fijo de la réplica, sin URL elegida por el usuario o el modelo.

```text
Container App de la instalación · una réplica
  API :8080 ─┬─ /mcp/arquitecturabase → servicios internos
             ├─ /mcp/gestion → SQL MCP Server en 127.0.0.1:8090/mcp ─┐
             └─ Bases externas ─────────────────────────────────────┤
                                            cloudflared local ◄─────┘
                                                ↓
                                      Túnel existente → SQL Server
```

[AB-357](2026-12-07-modulos-por-empresa-tuneles-y-mcp.md#10-salida-de-red-restringida-antes-de-la-primera-base-externa) queda fuera del desarrollo de AB-352. Su propio plan conserva la red virtual, las reglas de salida y cualquier mudanza de entorno. Se puede desarrollar y validar con datos sintéticos en paralelo. Para autorizar datos reales rige la decisión de producción del [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).

- [x] Revisar [provisión](../deploy/provision-azure.sh), [generador](../deploy/external-db-tunnels.py) y [receta del túnel](../guides/conectar-base-externa-por-tunel.md). Identificar la réplica, el puerto local y las referencias a secretos. Un contenedor listo acredita su arranque. Se necesita una consulta para verificar todo el camino.
- [x] Integrar al [provisionador](../deploy/sql-mcp.md) un contenedor DAB persistente por réplica con imagen fijada, configuración y certificado privados por instalación. Exigir un túnel administrado ya presente en la plantilla resultante. Evitar duplicados al reaplicar y al apagar retirar solo DAB y su montaje. Conservar el puerto de entrada de la API, los demás contenedores y las credenciales de Cloudflare.
- [x] Ensayar arranque en frío, túnel tardío, SQL caído, reinicio y cierre en laboratorio local con la imagen fijada por digest.
- [ ] Probar en Dev el montaje de secretos de Azure, el arranque con el túnel de Cloudflare, el certificado, la presión de memoria y la reversión de revisión. El ciclo de vida de los contenedores se comparte. Comprobar que el servicio externo indisponible no interrumpa el resto de la app antes de habilitar el conjunto en producción.
- [ ] Preparar el perfil privado y cargar los secretos de cada instalación. Verificar cifrado y certificado SQL, permisos efectivos solo de lectura, entidades, vistas y campos permitidos. Deshabilitar interfaces y operaciones sobrantes. No habilitar procedimientos que requieran `EXECUTE` con la cuenta de lectura. Habilitar la ruta HTTPS de la API únicamente tras las comprobaciones de identidad del paso 1.
- [ ] Contrastar el catálogo mediante el cliente real de la aplicación desde su red. Verificar negociación, `tools/list`, `tools/call`, lectura y agregado contra SQL, revocación y corte de conectividad. El laboratorio local por loopback no habilita una excepción a la política HTTPS pública.

### Evidencia de desarrollo

- [x] 17/12/2026 · Provisión en `965413215`. Pasaron las 11 pruebas de plantilla, las cinco simulaciones del provisionador, el build, 1.806 pruebas de Domain, 7.637 de Application, 295 de arquitectura y 29 integraciones de MCP. El control documental dejó los mismos 20 avisos del informe anterior. Este paso cubre la preparación local de la réplica y verificación con datos ficticios.

- [x] 17/12/2026 · Simulación local de una réplica compartida con DAB 2.1.7 y SQL Server 2022 en Docker. Un reenvío TCP sustituyó a Cloudflare. La plantilla usó 0,5 CPU y 1 GiB para DAB, ligado únicamente a `127.0.0.1:8090`. Con el reenvío demorado, el arranque directo de DAB falló y el contenedor se recuperó sin recrearse al restablecerlo. Se observaron esperas de 2 y 4 segundos, cierre limpio, REST y GraphQL inactivos y tres herramientas de lectura. Total de referencia 2.040. El ingreso de usuarios y la API real no participaron.
- [x] 17/12/2026 · Sobre una copia local de la plantilla alojada, con referencias de perfil ficticias, la simulación mantuvo la API primera y un túnel y agregó un DAB. No cambió el ingreso. Aplicar otra vez la misma configuración produjo cero cambios. No se publicaron revisiones ni se cargaron credenciales.

- [x] 17/12/2026 · Inspección del generador y de la topología de una instalación. El cliente local del túnel junto a la API estaba en ejecución, con referencias de credenciales configuradas y sin puertos TCP adicionales publicados.
- [x] 17/12/2026 · Comprobación inicial del generador de túneles con plantillas ficticias. Se comprobó escucha solo local, referencias a secretos, segunda ejecución sin cambios, dos puertos simultáneos, rechazo de entradas inválidas y retiro que conserva el contenedor principal. Sin cambios en el entorno hospedado.
- [x] 17/12/2026 · A6 en `cfe1e82d7`. Se reprodujo el fallo y se agregó la alternativa de conexión ante error de socket. Build sin advertencias, 23 pruebas de transporte y 23 de esquema en verde. La prueba de doble pila simuló las conexiones.
- [x] 17/12/2026 · Validación local del cambio de transporte. Pasaron 1.806 pruebas de Domain, 7.637 de Application, 295 de arquitectura, 29 integraciones de MCP y 30 de Bases externas, sin omisiones. El arnés `mcp-read -Mock` pasó los cinco casos de la política vigente, incluido el bloqueo del canal sin autorización. El control documental global conserva 20 avisos previos, sin hallazgos nuevos al comparar informes. Esta validación no habilita todavía los pasos 1 a 7.
- [x] 17/12/2026 · Laboratorio temporal con SQL Server, DAB 2.1.7 independiente y HTTPS local. Negociación `2025-11-25`, notificación de inicio, sesión y resultado SSE. Catálogo de tres herramientas de lectura. Tres filas del artículo 10 y sumas por zona de 1.200 y 840, total 2.040, coincidentes con SQL. Sin datos reales ni cliente de producción.
- [ ] Pendientes de validación real. Probar el acceso de Claude a ambos recursos, el cliente de la aplicación al recurso de gestión, DAB a través del mismo puerto local que usa la API y la entrega mediante Meta.
- [x] Laboratorio de fallos · La cuenta SQL pudo leer y no pudo insertar, actualizar ni borrar. Con certificado SQL fijado y HTTPS local verificado, revocar SELECT y detener SQL devolvieron HTTP 200 con `isError: true` sin filas. El catálogo siguió disponible. Restaurar SELECT recuperó la lectura. La descripción de entidad devolvió campos vacíos incluso con selección explícita. No dar por probado el descubrimiento de columnas. El recurso de prueba usó lectura anónima limitada a loopback, sin OAuth, túnel ni Meta.

### Convenciones y decisiones previas

Rutas relativas a `src/ArquitecturaBase.<Capa>/Modules/Mcp/` para Domain, Application, Infrastructure y Api.
IA y WA indican `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/` y
`src/ArquitecturaBase.Application/Modules/WhatsApp/Services/`. Front indica
`../ArquitecturaBaseFront/src/features/mcp/`. IT indica `tests/ArquitecturaBase.Api.IntegrationTests/Modules/`.
Cada corte empieza reproduciendo el caso indicado en rojo y termina con su prueba en verde, revisión de diff,
actualización de este estado y commit chico en español.

- [ ] Revisar la versión integrada de IA y WhatsApp al empezar. Cubrir en `IT/Mcp/McpEndpointsTests.cs`
  las tres autenticaciones actuales y el fallo genérico ante un 401 con metadatos. Preparar un doble HTTP con dos
  cuentas, catálogo diferente por cuenta, recurso con subruta, renovación y revocación. Usar otro servidor simulado
  con herramientas y esquemas distintos para detectar dependencias de nombres.
- [ ] Preparar ADR separados para OAuth y titularidad, WhatsApp y escrituras como pide el 0042. Enmendar además su
  límite de herramientas y la regla de una tanda con el aislamiento del paso 4. Contrastar los ADR 0014, 0017, 0018,
  0020, 0030 y 0034. Aprobar cada cambio de regla antes de habilitarlo. Mantener lo demás vigente.
- [ ] Dibujar la ampliación de [Conexiones MCP](../../../ArquitecturaBaseFront/docs/design/conexiones-mcp.md),
  Mis conexiones, elección de cuenta y confirmaciones según la [base visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md).
  Incluir celular, cancelación, proveedor incompatible, permisos insuficientes, conexión sin herramientas, revocación y 409.
- [ ] Fijar contratos de alta, diagnóstico, autorización, retorno, desvinculación y revisión en
  `Api/Controllers/McpConnectionsController.cs`, nuevos `McpAuthorizationsController.cs` y `MyMcpConnectionsController.cs`
  en la misma carpeta, con DTO de `Api/Contracts/`. Documentar rutas, permisos y errores localizados. Exportar
  OpenAPI y ejemplos sin secretos. Probar inventario y módulo apagado.

- [ ] Dibujar modelo, editor, catálogo común, publicación, guía y consentimiento antes de programar pantallas. Documentar los límites entre módulos y la publicación en ADR. Mantener el [ADR 0041](../decisions/0041-bases-externas-de-solo-lectura-por-tunel.md). Sin SQL libre ni expansión de privilegios si una operación carece de soporte.

## 1 · Cuenta de la aplicación y autorización por recurso

**17/12/2026 · Autenticación entrante implementada y probada localmente.** [Configuración e instalación](../features/mcp.md#dos-recursos-publicados-para-claude). La API registra dos clientes públicos OAuth con PKCE y callback fijo sólo al publicar lecturas. La conexión de la aplicación a otros proveedores y los vínculos personales siguen como trabajo separado dentro de este paso.

**Verificación local del corte.** Build de la solución sin advertencias. Pasaron 1.806 unitarias de Domain y 7.659 de Application. De 295 reglas de arquitectura, dos señalaron nombre de respuesta y formato numérico. Corregidos ambos, pasaron las 11 pruebas de las clases afectadas. La última corrida de Auth y MCP pasó 165 pruebas con el laboratorio SQL habilitado. En el front pasaron 124 pruebas de acceso, build, lint con 71 pruebas de arquitectura y la escena de ingreso móvil.

- [x] Identidad de la app, retorno protegido, registro bloqueado en código y Google, ficha de consentimiento individual, cancelar y prevenir la reutilización. El front oculta las dos ofertas de alta en el ingreso delegado.
- [x] Separar las audiencias y los permisos. Se probaron los dos recursos, el rechazo por cuenta sin permiso, los intentos de mezclar recursos y alcances, el uso contra la API web y la pérdida del rol. Al revocar una autorización se invalidan sus accesos y renovaciones. Una consulta en curso descarta las filas y el otro recurso sigue conectado.
- [x] Servidor MCP de lectura en `/mcp/arquitecturabase` y `/mcp/gestion`, con descubrimiento del emisor. El primero publica un resumen de usuarios con `users.read`. El segundo publica las lecturas nativas de Microsoft con `mcp.query`. Conserva el catálogo, los filtros y la paginación de DAB. Pasaron 15 pruebas unitarias y 42 integraciones MCP. El certificado y la conexión SQL por el túnel se comprobaron localmente. DAB 2.1.7 en modo producción y por stdio descubrió el catálogo real en 698 s y respondió al agregado. El catálogo de 369.118 bytes supera el presupuesto general del cliente. La recepción de `describe_entities` del DAB privado admite 1 MiB. Falta contrastar el agregado desde Claude.
- [ ] Activación real. En la inspección de Azure del 17/12 la instalación tenía emisor y módulo correctos y un túnel en la réplica, todavía sin DAB ni las lecturas configuradas. Faltan la revisión desplegada, el ensayo con el túnel real, datos autorizados, Claude y la prueba de desconexión desde Claude. Evitar marcar como completa la entrega de Inicio y WhatsApp con la prueba del cliente de integración.

### Ingreso compartido con la aplicación

- [ ] En `tests/ArquitecturaBase.Api.IntegrationTests/Auth/OpenIddictServerTests.cs` reproducir el acceso con y sin sesión previa, cuenta sin validar, desconocida, pendiente, dada de baja, desactivada y válida sin permiso. Incluir registro abierto y acceso por Google. La conexión de un MCP nunca da de alta una cuenta ni confirma automáticamente su identidad.
- [ ] Reutilizar [Identidad](../features/identidad.md), `src/ArquitecturaBase.Api/Controllers/ConnectController.cs` y OpenIddict como emisor. Si el navegador conserva una sesión de la instalación, comprobar usuario y mostrar consentimiento. Si falta, volver por el flujo normal de ingreso en modo de cuenta existente, ligado en servidor a la autorización original. Exigir el identificador de acceso confirmado y la habilitación vigente. Mostrar cuenta, empresa, aplicación solicitante, recurso, alcance y cancelar. Sin compartir la cookie con Claude ni requerir que el usuario mantenga abierta la app.
- [ ] Cubrir el regreso al autorizador. Hoy `ConnectController.Authorize` puede emitir el código al encontrar una sesión y acepta `screen_hint=signup`. Para consentir un recurso MCP exigir aprobación del usuario ante un permiso nuevo, rechazar altas desde ese flujo y evitar saltos por `prompt=none` o un retorno falsificado. Vincular el consentimiento a la solicitud, validar antifalsificación, impedir reutilización y comprobar que el ingreso normal del SPA sigue igual.
- [ ] En `OpenIdPrincipalFactory`, el alta de clientes y los alcances de OpenIddict, comprobar que los permisos mínimos producen exactamente la audiencia solicitada. Solicitar dos recursos a la vez, mezclar el alcance general de la API o intentar ensanchar la audiencia durante la renovación debe fallar. Probar que el token MCP de cada recurso recibe 401 en la API general y que un usuario válido sin permiso recibe 403 en el recurso solicitado.
- [ ] Separar el registro OAuth de Claude del registro de la aplicación que consume gestión. Vincular consentimiento y credenciales a instalación, usuario, cliente, recurso y alcance. Reutilizar inicio de sesión para el segundo conector y solicitar su propio consentimiento. Renovación, desconexión y revocación por recurso. Una sesión web no concede por sí sola un acceso MCP.
- [ ] En ambos recursos, comprobar emisor, audiencia específica, cliente, vigencia, autorización vigente, estado del usuario y permisos efectivos derivados de sus roles en `tools/list` y `tools/call`. Validar también campos, filas, argumentos y operación aunque se invoque por nombre. No tomar el rol, la cuenta ni la empresa del pedido del modelo. Invalidar sesiones MCP, cursores, memoria y pendientes al retirar acceso. Probar revocación con token aún no vencido.

### Acceso al servidor de gestión

Para este paso el [modo de autenticación de DAB](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/how-to-configure-authentication) es interno a la réplica. DAB acepta lecturas anónimas restringidas dentro de esa frontera. La API verifica el token con OpenIddict y rechaza `X-MS-API-ROLE`. La cuenta SQL de lectura y el catálogo de DAB determinan los datos comunes a los titulares de `mcp.query`. El filtrado dinámico por persona sigue pendiente.

- [ ] Contrastar la [autenticación admitida por DAB](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/how-to-configure-authentication) con los tokens emitidos por la instalación. Distinguir ingreso de la persona al recurso y conexión del servicio a SQL. Verificar formato y firma, claves públicas, audiencia, metadatos de recurso protegido, desafío 401, selección del permiso, visibilidad por entidad y revocación durante sesiones existentes.
- [ ] Implementar el ingreso de gestión en la API de la instalación con comprobación de permisos actuales. Dejar DAB accesible solo desde ese ingreso. Imponer operación, entidad y campos permitidos incluso en descripción, filtros y agregados. Rechazar encabezados de rol de terceros. Usar identidad interna de mínimo privilegio para el siguiente salto, sin reenviar tokens ajenos. Probar que ninguna ruta alternativa evite el control. Sigue siendo un único recurso de gestión.
- [ ] Para Inicio y WhatsApp usar la autorización del mismo titular en gestión con audiencia propia. Si se usa OAuth del cliente saliente, resolver el vínculo de ese usuario en la app. Nunca usar el token de Claude, el de la API general ni la cuenta del administrador. Las cuentas empresariales que siguen aplican a otros destinos expresamente compartidos.

### Conexiones personales y empresariales

| Caso | Cuenta que usa el proveedor | Regla propuesta |
|---|---|---|
| Personal | La que vinculó el usuario autenticado | El administrador autoriza el destino y las herramientas. Solo el titular conecta y usa su cuenta. |
| Empresarial | Una identidad común autorizada para la instalación | Cada usuario necesita permiso local y canal habilitado. Limitar a datos que puedan ver todos los autorizados. Registrar también quién pidió la operación. |
| Ambas en el mismo servicio | La elegida por la persona | Para «mis» usar la personal. Para «de la empresa» usar la compartida. Si hay ambigüedad, aclarar antes de consultar. Mostrar el origen de la respuesta. |
| Falta acceso, expiró o se revocó | Ninguna sustitución automática | Pedir vinculación o reconexión. Nunca resolver «mis datos» con la cuenta compartida o con la de quien administra. |

- Un permiso local no reduce las filas que devuelve una cuenta compartida. Si el proveedor debe filtrar por persona,
  exigir vínculo personal. No pasar un nombre o teléfono inventado por el modelo como comprobante de identidad.
- Aislar por instalación, conexión, modalidad, titular y revisión del vínculo. Aplicar la intersección de catálogo remoto
  vigente para esa cuenta, aprobación local, permiso efectivo, operación y canal. Repetir antes de invocar, continuar
  una conversación y entregar. La IA nunca elige el titular ni recibe claves.
- Conservar referencias verificables a la fuente y al vínculo para respuestas, historial, resúmenes y operaciones
  pendientes. Si cambia la cuenta o se quita el acceso, bloquear reutilización y lectura protegida. Una respuesta ya
  entregada en el teléfono no puede retirarse con esa garantía. Explicarlo al habilitar WhatsApp.

- [ ] Probar que A no pueda consultar, listar, reemplazar ni desconectar el vínculo de B manipulando un identificador.
  Probar que administrar el catálogo no otorgue permiso de ejecución. Cubrir baja de usuario y dos altas concurrentes.
- [ ] En `Domain/McpConnection.cs`, nueva `Domain/McpAuthorization.cs` y `Domain/McpConnectionTool.cs` separar destino
  y política, autorización de cuenta y aprobación de herramienta. Una autorización vigente por conexión y titular,
  o una empresarial sin titular personal. Exigir unicidad también para la fila empresarial sin usuario. Obtener al titular
  de la sesión. Una misma URL admite conexiones distintas. Separar revisión de acceso de la rotación normal de tokens.
- [ ] Adaptar `Infrastructure/Persistence/Configurations/`, repositorios, `Persistence/Readers/McpReader.cs` y
  `Security/McpKeyRing.cs`. Vincular el cifrado al contexto de uso. Migrar las conexiones actuales como empresariales
  de Inicio con los mismos permisos, secretos, herramientas y estado. Probar copia, descifrado y reversión con datos
  sintéticos antes de retirar campos anteriores. Seguir la [receta de migración](../guides/migracion.md).
- [ ] En `Domain/McpPermissions.cs` y `Application/Services/McpConnectionService.cs` conservar lectura y administración,
  separar vincular cuenta propia, proponer destinos y ejecutar por herramienta y canal. Seguir
  [permiso nuevo](../guides/permiso-nuevo.md). Actualizar con revisión y 409. Cambiar de destino o de modalidad
  invalida autorizaciones y aprobaciones anteriores. Pausar deja de ofrecer y ejecutar al instante.

## 2 · Servidor de ArquitecturaBase y conexión de los dos recursos en Claude

Para este paso, las rutas de publicación parten de los módulos `Mcp` de cada capa. IT parte de `tests/ArquitecturaBase.Api.IntegrationTests/Modules/Mcp/`. Usar un puerto neutral de Application para obtener las herramientas propias que el módulo dueño admite publicar. Resolverlas con el mismo caso de uso, validación y permisos que en la aplicación. Con el módulo apagado dejar de ofrecerlas. Probar una lectura de formularios y una de catálogos. El servidor propio funciona sin un proveedor de IA activo.

- [ ] Verificar en la [guía de Claude](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp) que la cuenta y la organización permiten dos conectores remotos y que ambos recursos son alcanzables desde la infraestructura de Claude. Probar primero cliente OAuth explícito con el retorno exacto admitido. Verificar luego identidad publicada o registro dinámico según compatibilidad. En cada recurso probar una sesión vigente y otra nueva, rechazo, revocación y reconexión. Documentar solo combinaciones validadas.

- [ ] Probar en `IT/McpPublicationTests.cs` dos servidores lógicos dentro de la misma instalación, permisos distintos y una segunda instalación independiente. Una herramienta compartida conserva su identidad y versión. Un token del primer recurso no accede al segundo. Cubrir acceso directo por nombre, publicación pausada, cambio entre descubrimiento y llamada y permiso revocado durante SQL.
- [ ] Crear `Domain/McpPublication.cs`, `Application/Services/McpPublicationService.cs`, su persistencia y `Api/Controllers/McpPublicationsController.cs` para administración bajo `api/mcp-publications`. Crear `Front/pages/McpPublicationsPage.tsx` con ruta única, selector de revisiones, permisos, prueba de visibilidad, copiar URL, pausar y revertir. Cambios atómicos y auditoría de publicación. Rutas estables por instalación como `/mcp/comercial`.
- [ ] Antes de exponer el transporte, ampliar `tests/ArquitecturaBase.Api.IntegrationTests/Auth/OpenIddictServerTests.cs`, `src/ArquitecturaBase.Infrastructure/Identity/OpenIddict/OpenIddictRegistration.cs` y `src/ArquitecturaBase.Api/Authentication/OpenIdPrincipalFactory.cs`. Resolver con las extensiones del host la [autorización MCP](https://modelcontextprotocol.io/specification/latest/basic/authorization). Exigir descubrimiento de recurso protegido y emisor, código con PKCE S256, redirecciones validadas, consentimiento explícito, recurso y audiencia exactos, alcance de lectura, expiración y revocación. Probar que la sesión web y el token normal de la API no conceden acceso MCP y viceversa. Mantener la identidad del núcleo independiente del módulo.
- [ ] Probar primero un cliente registrado explícitamente. Para conectar pegando solo la URL, probar con Codex el registro dinámico restringido de clientes públicos, límites de alta y redirecciones loopback válidas. Confirmar cancelación, renovación y revocación sin afectar al cliente web. No dar por terminado el flujo de URL hasta probarlo con un perfil limpio. Documentar los requisitos de cada cliente adicional.
- [ ] Implementar en `Api/Controllers/McpServerController.cs` el borde de protocolo propio, separado del CRUD, con servicios de Application. Evaluar el SDK de C# en el ADR y probar la versión negociada con el cliente. Cubrir inicio, notificaciones, [descubrimiento y ejecución](https://modelcontextprotocol.io/specification/latest/server/tools), cursores ligados a usuario y revisión, errores de protocolo, tipo de contenido, origen, límites y cancelación. Evitar capturar la ruta con la SPA. Aplicar [prefijo de backend](../guides/prefijo-de-backend.md), inventario de rutas y pruebas del proxy. Las llamadas resuelven la definición vigente y su contrato. Un cambio incompatible exige nombre nuevo o retirar el anterior.
- [ ] En Dev conectar Claude y luego Codex por HTTPS, autorizar, listar, llamar con datos sintéticos y repetir tras pausar y revocar. Comprobar con contadores que no se invoca a OpenRouter, OpenAI ni otro proveedor desde el servidor. Avisar que el cliente autorizado recibe el resultado y puede compartirlo con su propio proveedor. Registrar matriz de clientes y versiones realmente probadas.

### Página de presentación e instalación del MCP

Cada empresa comparte una guía desde su aplicación. Al publicar un servidor, la misma plantilla genera su página sin programar ni desplegar un sitio por empresa. Instalar consiste en conectar un asistente a ese servidor. Para reutilizar definiciones en otra empresa con su propia base, ver la fila 7B.

- [ ] Dibujar la página en escritorio y móvil según la [guía visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md). Distinguir **Compartir guía** (`/integraciones/mcp/comercial`, página web) de **Copiar URL del servidor** (`/mcp/comercial`, dirección para el asistente). Generar la guía y el recurso propio con el origen público de la instalación. Usar el mismo origen para gestión y la ruta pública aprobada. Nunca mostrar la dirección local de DAB. Mostrar ambos accesos por separado sin crear una copia de las herramientas de gestión.
- [ ] En `IT/McpPublicationTests.cs` probar dos instalaciones con la misma ruta y marcas distintas, dos publicaciones en una instalación y dos usuarios con permisos diferentes. Sin sesión mostrar solo la marca y el acceso para iniciar sesión. Tras el ingreso, volver a la guía y mostrar únicamente las herramientas permitidas por el mismo criterio que usa `tools/list` de cada recurso. Si no se conoce el catálogo remoto de la cuenta, mostrar solo cómo autorizarla. Una publicación pausada, inexistente o sin acceso deja la guía sin catálogo ni opción de conexión.
- [ ] En `Application/Services/McpPublicationService.cs` y `Api/Controllers/McpPublicationsController.cs` ofrecer la presentación al usuario autorizado sin exigir permisos de administración. Reutilizar nombre, descripción y revisión de la publicación. Incluir la URL del servidor y las descripciones aprobadas de sus herramientas. Excluir credenciales, datos de conexión SQL y resultados reales. Abrir la guía no ejecuta consultas ni concede acceso OAuth.
- [ ] Crear `Front/pages/McpInstallationPage.tsx` y enlazarla desde `Front/pages/McpPublicationsPage.tsx`. Reutilizar la [marca de la instalación](../features/administracion.md) de `api/settings/presentation`, con el nombre si falta el logo. Mostrar para qué sirve el servidor, qué puede consultar la cuenta y los pasos para copiar la URL, agregarla en Claude o Codex, autorizar el acceso y comprobar la conexión. Explicar qué datos recibe el asistente y cómo revocar el acceso. Ofrecer instrucciones solo para clientes verificados.
- [ ] Probar en `Front/pages/McpInstallationPage.test.tsx` y en escenas de escritorio y móvil la marca con y sin logo, el regreso tras iniciar sesión, la copia de cada enlace, el acceso denegado y la pausa. En Dev abrir la guía compartida con un perfil limpio sin permisos de administración, seguirla hasta la primera consulta de prueba en Claude, revocar el acceso y comprobar que el cliente ya no puede consultar.

**Salida del primer recorrido.** Publicar y retirar desde pantalla sin despliegue. Cada empresa puede compartir su guía con su propia marca, dominio y herramientas. Un operador puede conectar su asistente siguiendo la guía y usar las dos consultas según sus permisos. Las llamadas no autorizadas se rechazan antes de leer. Mantener apagada la exposición remota en otras instalaciones.

## 3 · Cliente común, catálogo e Inicio

### Recorrido de la persona

1. En **Conexiones MCP**, Administración pega una dirección HTTPS y elige **Cada persona usa su cuenta** o
   **Usar una cuenta de la empresa**. El nombre se puede completar con el del servidor. Puede ofrecer ambas modalidades
   para la misma dirección con autorizaciones y políticas independientes.
2. **Conectar** comprueba el servidor. Si pide OAuth, muestra el sitio al que va a entrar y abre su autorización.
   Si es público, continúa. Cuando hace falta una clave manual, **Opciones avanzadas** ofrece Bearer, encabezado
   personalizado o los datos de registro que el proveedor exige. Mostrar el motivo preciso si no se puede continuar.
3. Administración revisa el catálogo, permite consultas por permiso y canal, y prueba la conexión. Puede aprobar varias
   lecturas juntas. Ve por separado conectividad, cuenta vinculada, última comprobación y cantidad de herramientas utilizables.
4. En **Mi cuenta › Mis conexiones**, cada persona elige **Vincular**, autoriza en el proveedor y ve qué cuenta usa,
   cuándo debe reconectar y cómo desconectarla. Puede pegar una URL nueva si tiene permiso de alta. Para un destino
   todavía no autorizado, solicita aprobación sin enviar credenciales ni datos al sitio. El alta empresarial requiere
   administración y una cuenta destinada a uso compartido.
5. En Inicio pregunta «¿Qué tengo pendiente para hoy?». En su WhatsApp vinculado puede hacer la misma pregunta sin
   volver a iniciar sesión. Si falta el vínculo, recibe una indicación para abrir Mis conexiones en la app autenticada.
   Ninguna clave, código de autorización o enlace con sesión viaja en el chat.
6. «Buscá los pendientes y mostrame el detalle del más antiguo» ejercita dos lecturas sobre la misma cuenta.
   «Asigname ese pendiente» prepara una acción distinta, con resumen y confirmación antes de cambiar algo.

### Conectar por URL y mantener la sesión

- [ ] En `IT/Mcp/McpTransportPolicyTests.cs` ensayar servidor público, 401 con y sin metadatos, 403 por alcance,
  sitios con subruta, respuesta HTML, versión incompatible, SSE, timeout y redirección privada. Distinguir fallas
  de red, autenticación, catálogo y compatibilidad sin mostrar respuestas remotas crudas.
- [ ] Ampliar `Infrastructure/Transport/StreamableHttpMcpClient.cs` y `McpAddressPolicy.cs` de la misma carpeta.
  Conservar negociación de las revisiones 2025 existentes, cubrir 2025-06-18 y probar el transporte 2026-07-28
  con metadatos por solicitud y detección de revisiones anteriores. Negociar con operaciones de descubrimiento
  sin efectos. Nunca repetir una acción para averiguar la versión. Acotar DNS, conexión, tiempo, bytes y páginas.
- [ ] Implementar el descubrimiento OAuth en `Infrastructure/Transport/McpOAuthClient.cs` detrás de un puerto
  de Application. Leer el desafío del recurso y los metadatos estándar, contemplar la ruta del recurso y del emisor,
  validar emisor, recurso y destinos. Aplicar HTTPS y protección de red a **cada** URL, resolución y salto,
  incluidos metadatos, registro, token y revocación. Bloquear destinos privados y reenvío de credenciales entre sitios.
- [ ] Usar registro previo si está configurado, documento de identidad del cliente si el servidor lo admite y registro
  dinámico cuando esté anunciado y permitido. Si exige un alta manual, mostrar la dirección de retorno exacta y
  qué dato falta. No prometer conexión automática a un servidor que exige registro previo.
- [ ] En el nuevo `Application/Services/McpAuthorizationService.cs` iniciar autorización con código y PKCE S256.
  Atar el estado aleatorio de un uso y vencimiento corto a sesión, instalación, conexión, modalidad, usuario, emisor,
  recurso y retorno exacto. Validar todo al volver, pedir los alcances mínimos y canjear en backend. Probar cancelación,
  sesión cambiada, retorno adulterado, código repetido y confusión entre dos emisores. Ocultar parámetros en trazas,
  limpiar la URL de retorno y no exponer tokens en DTO, navegador, modelo o logs.
- [ ] Renovar a demanda, coordinando por vínculo entre réplicas con rotación atómica. Si se pierde una renovación
  de resultado incierto, pedir reconexión sin reutilizar el secreto anterior. Al desvincular, bloquear localmente
  aunque falle la revocación remota, informar el resultado y descartar secretos. Sin sondeos periódicos.
- [ ] En `Front/components/McpConnectionDialog.tsx`, `Front/pages/McpConnectionPage.tsx` y la nueva
  `Front/pages/MyMcpConnectionsPage.tsx`, completar el recorrido de este paso. Probar dos ventanas, volver desde
  el proveedor, vínculo vencido, falta de permiso y desconexión. El diagnóstico de un 401 debe ofrecer **Conectar**
  cuando el servidor publique OAuth.

### Herramientas de IA

- [ ] En la vista común mostrar nombre, origen, permiso, efecto, revisión e interruptores independientes **Inicio**, **WhatsApp** y **Publicar en MCP propio**. Para herramientas remotas desactivar la tercera opción. Mostrar el motivo de bloqueo. Una aprobación en un canal nunca abre otro. Reutilizar `IAssistantCapabilitySource` para herramientas locales y remotas, sin registrar dos veces un mismo origen ni permitir ciclos.
- [ ] Diferenciar ejecución local, externa de lectura, propuesta y acción. En el registro identificar cada herramienta por instalación, origen, conexión, cuenta, nombre estable y versión según corresponda. Mantener el presupuesto compartido con terminales y herramientas internas. Probar el mismo catálogo en dos órdenes y con módulos opcionales apagados.

- [x] **Parámetros compuestos (17/12/2026).** El cliente acepta objetos declarados, listas tipadas, límites numéricos y de cantidad y negocia también `2025-06-18`. Revisa los campos internos antes de invocar. El [alcance actual](../features/mcp.md) sigue siendo de lectura en Inicio con las tres autenticaciones existentes. OAuth, identidad por usuario y WhatsApp continúan pendientes.

- [ ] En `Domain/McpToolSchema.cs`, `Application/Services/McpDiscoveryPolicy.cs` y `McpToolReviewService.cs` probar
  un catálogo de 28 herramientas con dos nombres iguales en servidores distintos, una exclusiva de B, paginación,
  altas, bajas y cambios. Descubrir con la credencial del titular. Para una conexión personal sin catálogo inicial,
  el primer vínculo permite revisar solo metadatos de herramientas para la aprobación local, sin compartir resultados
  ni credenciales. Explicar esta visibilidad al vincular. Un permiso adicional de B nunca amplía lo que A puede usar.
- [ ] Conservar revisión de descripción y sello del esquema. Incluir tipo de efecto y canales.
  Marcar lo incompatible con motivo y mantener el resto disponible. Altas y cambios relevantes
  quedan sin ejecutar hasta aprobación. Revisar al vincular, a pedido y al usar. Sin descargar el catálogo en reposo.
- [ ] En `Front/components/McpTools.tsx` y `McpToolDialog.tsx` permitir buscar, filtrar y aprobar lecturas por lote con
  permiso y canales explícitos. Las indicaciones de escritura o efecto dudoso requieren el paso 7. Una etiqueta remota
  por sí sola no demuestra que una herramienta sea segura. Preferir cuentas con alcance de solo lectura.
- [ ] Separar la cantidad habilitada del presupuesto por turno. Migrar el tope actual de cuatro a la cantidad ofrecida
  simultáneamente, respetando las 16 definiciones totales y los límites del proveedor. En
  `IA/AiAssistantCapabilityCatalogPolicy.cs` y `Application/Channels/McpAssistantCapabilitySource.cs` filtrar permisos
  primero. Permitir al modelo buscar en el catálogo aprobado por nombre y descripción y cargar otra selección
  acotada antes de leer. Sellar el conjunto autorizado por revisión y las selecciones concretas antes de usarlas.
  Los alias identifican conexión, modalidad y herramienta sin exponer el secreto. No truncar siempre a las primeras cuatro.
- [ ] Probar desde Inicio que la herramienta 28 es alcanzable por su propósito, que una oculta es inaccesible incluso
  por nombre y que quitar permiso entre oferta y ejecución bloquea la llamada. En `IA/AiAssistantExecutionService.cs`
  verificar el sello contra la sesión real. Tratar resultados como datos externos, limitar contenido y mostrar el origen.
  Verificar que la misma pregunta con A y B devuelva resultados distintos y que la empresa no sustituya a ninguno.

- [ ] Repetir la matriz de pruebas del paso 0 desde el cliente genérico con revisión cambiada, adjunto, entradas no confiables y permiso revocado.
- [ ] Descubrir, revisar y habilitar las herramientas por URL. Comprobar que la API no necesite instalar DAB ni conocer credenciales SQL para llamarlas.
- [ ] Repetir el ejemplo en Inicio con perfil de conversación simulado. Probar una segunda pregunta que requiere evidencia nueva, una lectura parcial y un modelo sin herramientas. Desplegar primero lectores de versiones selladas con oferta apagada y comprobar turnos antiguos antes de activar la nueva versión (I4).

**Salida.** El resultado de Inicio coincide con la consulta de referencia en SQL y, cuando exista la herramienta propia, con el editor. No se duplican consultas en un turno ni se pierde el historial anterior.

## 4 · Combinar sin transferir datos entre fuentes

- [ ] Antes de habilitar cruces, enmendar el ADR 0042 y M11. En `IT/Mcp/McpHomeShutdownTests.cs` reproducir un solo pedido de resumen local y externo con fuentes distintas. Probar también dos MCP de proveedores distintos con el mismo nombre de herramienta. Verificar una llamada por fuente y que el servidor remoto reciba solo el período pedido. Cubrir orden invertido y proveedor de una sola llamada por respuesta.
- [ ] En `IA/AiAssistantCapabilityCatalogPolicy.cs`, `IA/AiAssistantChannelPolicy.cs` y `IA/AiAssistantExecutionService.cs` crear un plan de lectura inmutable antes de entregar resultados al modelo. Sellar instalación, titular, canal, permisos, revisiones, herramientas y parámetros derivados del pedido actual. Seleccionar sin adjuntos, historial privado ni precargas sensibles. En proveedores secuenciales preparar las selecciones antes de ejecutar la primera. No basta con retirar la condición de conflicto.
- [ ] Separar cada cadena de lectura. Revalidar al invocar y antes de entregar. Una observación puede alimentar solo una continuación tipada aprobada dentro de su misma cadena. El resultado de otra fuente nunca completa argumentos de una llamada, instrucciones de sistema, URL ni acciones. La síntesis final recibe solo las proyecciones autorizadas, sin herramientas disponibles. Probar inyección desde texto, metadatos y filas, cambios de titular y datos de otra instalación.
- [ ] En `IA/AiAssistantEvidenceVerifier.cs` y los contratos del motor exigir evidencia distinta y vigente de cada fuente citada. Para «Compará los litros registrados en formularios con los liquidados en gestión» usar una clave de negocio aprobada, mismo período, zona, unidad y granularidad. Con 1.250 L y 1.200 L el cálculo local de registrados menos liquidados da 50 L. Señalar duplicados, claves ausentes o unidades incompatibles. Sin correspondencia confiable mostrar resultados separados. Si falta una fuente, identificar el parcial autorizado sin inferir un cero ni calcular una diferencia.
- [ ] En `IA/AiAssistantContextPolicy.cs` conservar solo la referencia necesaria para una repregunta, con origen, revisión, titular y vencimiento. Revalidar y consultar de nuevo. No reinyectar texto externo completo. Si cambió el alcance, descartar la referencia y pedir precisión. Probar A2 y A3 con soporte de los dos idiomas y casos negativos.

### Continuaciones dentro de una fuente

- [ ] En `IA/AiAssistantExecutionService.cs` y `IA/AiAssistantContextPolicy.cs` reproducir búsqueda y detalle rechazados
  por la regla actual. Leer la nueva versión del sello antes de empezar a escribirla en un despliegue posterior.
  Un turno antiguo conserva sus restricciones. El primer acceso fija conexión, cuenta, canal y revisión para esa cadena.
- [ ] Habilitar continuación solo entre lecturas aprobadas para esa fuente. Definir en Configuración qué resultados
  estructurados pueden alimentar qué argumentos tipados, por ejemplo identificador de detalle o cursor. El servidor
  valida procedencia y límites. Texto libre remoto no habilita llamadas, destinos, permisos ni acciones. Si falta
  una continuación verificable, pedir precisión. Bloquear el traslado de resultados a otra cuenta, servidor, archivo o escritura. Las ramas independientes aprobadas de la comparación pueden ejecutarse en el mismo turno.
- [ ] Limitar pasos, páginas, bytes, tiempo y costo por turno. Detectar argumentos repetidos y cursor circular.
  Reservar margen para redactar la respuesta. Probar dos proveedores con políticas de paralelismo distintas,
  instrucciones maliciosas en una respuesta, timeout, resultado parcial y cambio de esquema. Informar qué se pudo
  comprobar sin presentar un parcial como total.

## 5 · WhatsApp con identidad vinculada y respuesta de lectura

- [ ] En `IT/WhatsApp/WhatsAppAssistantIsolationIntegrationTests.cs` reproducir el pedido mixto del paso 4 en modo automático. Hoy `IA/AiAssistantSubmissionPolicy.cs` acepta propuestas de texto y el alcance externo las retira. Agregar una salida de lectura versionada, autorizada solo para ese recorrido, con texto, referencias de evidencia y resultado verificable. Mantener los recorridos previos de propuestas.
- [ ] Extender `src/ArquitecturaBase.Application/Models/Assistant/AssistantOperationModels.cs` del núcleo y `src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Channels/AiAssistantOperations.cs` para recuperar la respuesta autorizada tras un reinicio, sin filtrar datos a otras operaciones. Reutilizar el flujo durable existente. Evitar precarga de candidatos e historial privado en la selección externa. En `WA/WhatsAppDraftedReplyPolicy.cs` aceptar cifras respaldadas por la evidencia seleccionada y rechazar las inventadas.
- [ ] Verificar la [intervención humana](2026-10-21-casos-del-asistente.md#conversación-natural-e-intervención-humana) sobre la misma revisión. Probar el catálogo con agente, soporte, formularios y cierre en el límite 16/17. Rechazar la oferta opcional sobrante antes de sellar. Fijar el máximo de filas por canal en el servidor y probar límite omitido, 1, 3, 4 y 10. Probar saludo independiente, ausencia de resultados, aclaración, fuente caída sin derivación involuntaria y un mensaje nuevo en plena lectura.

- [ ] Probar dos servidores MCP activos y una cuenta personal y empresarial en la misma instalación. En
  `WA/WhatsAppAssistantCapabilityPolicy.cs` y `WA/WhatsAppAssistantAccessPolicy.cs` resolver las capacidades
  instaladas por identificador y versión con permisos por oferta. Extender el contrato común en
  `src/ArquitecturaBase.Application/Models/Assistant/AssistantCapabilityModels.cs` con la selección opaca que permita
  revalidar una lectura al entregar. Reutilizar `IAssistantCapabilitySource`. Rechazar claves duplicadas.
  Preservar turnos anteriores sin elegir la primera fuente por orden de registro ni depender del piloto SQL.
- [ ] Adaptar el catálogo y la ejecución de IA al contexto `whatsapp-assistant` con modo automático, actor igual al
  titular vinculado, permiso efectivo, canal habilitado y sin adjuntos. Permitir tanto conexión personal como empresarial
  al usuario autorizado. Mantener fuera grupos, contactos sin vínculo, pruebas de operador, sugerencias, atención
  manual y datos de terceros. Comprobar las reglas del agente y la ventana de envío. No identificar por texto o
  teléfono solo. No abrir consultas a clientes anónimos por habilitar WhatsApp.
- [ ] En `WA/WhatsAppAssistantDispatchService.cs`, `WA/WhatsAppAssistantReplyPolicy.cs` y `WA/WhatsAppChatDispatchService.cs`
  verificar usuario activo, contacto, `LinkRevision`, modo, permiso, fuente y revisión al pedir, ejecutar, encolar
  y justo antes de enviar por Meta. Descartar al cambiar el vínculo, tomar el chat una persona o llegar un pedido
  que reemplace al anterior. Una falla al enviar no vuelve a llamar al MCP.
- [ ] Antes de habilitar el canal, proteger pregunta, respuesta y confirmación en la bandeja compartida. En
  `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppChatReader.cs` y las proyecciones
  de lista, búsqueda, eventos y avisos, mostrar solo una indicación neutra a quien carece de acceso. Proteger el ingreso
  desde la recepción en chats habilitados hasta clasificarlo. Mantener cifrado, retención y aislamiento al derivar.
  No incluir contenido privado en explicaciones del operador, vistas previas, notificaciones ni contexto de otro usuario.
- [ ] En `IT/WhatsApp/` probar dos empleados con la misma pregunta, un contacto sin vínculo, cambio de titular con
  mensaje en cola, operador, permiso retirado, módulo apagado y dos MCP simultáneos. Verificar que la falta de
  autorización produce una aclaración segura sin resultados y que los flujos de formularios y soporte siguen funcionando.

- [ ] Probar con dobles de Meta y del modelo. Dejar separada la prueba real iniciada por un titular autorizado en un entorno aprobado. Para permitir consultas de clientes sobre sus propios datos, resolver CQ2 y su ADR, exigir el vínculo verificado y probar dos titulares cruzados. Hasta entonces denegar ese público.

**Salida.** Mismo cálculo que en Inicio, respuesta conversacional sustentada y cero entregas a un destinatario no autorizado. La habilitación de Inicio o Claude no cambia WhatsApp.

## 6 · Herramientas visuales y fuentes aprobadas

El editor permite trabajar sin proveedor de IA. Validar las definiciones contra los recursos publicados por DAB. Configurar en el origen las entidades y vistas permitidas. Elegir una tabla en la aplicación no modifica automáticamente un servidor de terceros. Para operar sin código, versionar y aplicar en el servicio de gestión solo la configuración administrada por la instalación, probar su catálogo y revertir al anterior ante fallo. Si un servidor ajeno no permite administrar su configuración, ofrecer solo sus herramientas disponibles. Evitar un segundo origen para la misma consulta.

- [ ] En el servicio de gestión, antes del editor, implementar un catálogo versionado de definiciones aprobadas y su ejecución. El ingreso protegido del paso 1 resuelve `tools/list` y `tools/call` contra esa misma revisión. Exponer allí `stock_por_deposito`, validar la entrada cerrada y traducir la definición del lado servidor a una lectura o agregado del DAB privado con filtros y proyección obligatorios. Conservar las operaciones nativas de lectura del paso 1 con su permiso independiente. Probar invocaciones directas por nombre, campos ocultos, filtros sustituidos y llamadas al destino privado. Ningún camino debe ampliar permisos.
- [ ] Si la descripción de DAB carece de campos, exigir metadatos verificados por el lector de Bases externas, misma fuente y revisión, y cotejar el mapeo con una prueba real. Si no hay coincidencia, impedir la publicación. La prueba del editor, Claude, Inicio y WhatsApp tienen que recorrer la misma definición del servicio de gestión y devolver los mismos grupos para el mismo alcance. Publicar una nueva revisión de forma atómica, conservando la anterior si falla la validación.

### Contrato del diseñador y del ejecutor

| Pantalla | Decisión del administrador | Resultado persistido |
| --- | --- | --- |
| Bases externas → Modelo de datos | Elegir conexión, esquema, tabla o vista, clave, campos, tipo, significado, unidad, moneda, sensibilidad y qué representa una fila. | Fuente aprobada con revisión de la conexión y huella de la proyección. Las columnas nuevas quedan excluidas. |
| Herramientas de IA → Nueva | Definir nombre estable, descripción, listado, conteo o agregado, medida, agrupación, orden, tope, parámetros tipados con obligatoriedad, condiciones fijas y campos de salida. | Borrador editable y esquema de entrada y salida generado. Permiso por consulta del catálogo activo. Cambiar una condición invalida la prueba. |
| Probar | Elegir argumentos de ejemplo, ver etiquetas, filas, unidades, advertencias y el contrato que recibirá el consumidor. Comparar con el informe del sistema de origen. | Constancia de prueba por revisión, usuario y fecha. Nunca guardar la muestra en la definición. |
| Servidores MCP | Crear nombre y ruta estable, elegir herramientas y revisiones, previsualizar el catálogo por permiso, publicar, pausar o volver a una revisión. Inicio y WhatsApp se habilitan por separado. | Publicación con servidor, canales y herramientas autorizadas. Un mismo recurso lógico puede compartir una herramienta con otras publicaciones sin copiar su definición. |
| Presentación e instalación del MCP | Desde Servidores MCP, editar la descripción de la publicación, previsualizar la página con la marca de la empresa y copiar el enlace para compartirla. | Cada publicación tiene una guía en el dominio de su instalación. La página toma el catálogo vigente y respeta los permisos de quien la visita. |

**Ejemplo sintético de una definición guardada.** Los nombres comerciales apuntan a identificadores aprobados. El cliente solo envía `{"articulo":10}`. La unidad es parte de la medida aprobada. Si no está definida, el diseñador bloquea la suma.

```json
{
  "name": "stock_por_deposito",
  "description": "Consultá las existencias de un artículo por depósito en kilos.",
  "source": "existencias",
  "sourceRevision": 3,
  "inputs": [{ "name": "articulo", "type": "integer", "required": true }],
  "filters": [{ "field": "producto", "operator": "eq", "input": "articulo" }],
  "operation": "sum",
  "measure": "peso_neto_kg",
  "groupBy": ["deposito"],
  "order": ["deposito"],
  "limit": 10,
  "output": ["deposito", "peso_neto_kg"]
}
```

**Caso de aceptación reproducible.** Cargar en la fuente sintética el artículo 10 con 700 y 500 kg en Norte y 840 kg en Sur, y el 11 con 900 kg en Norte. La prueba y los consumidores autorizados deben devolver dos grupos, Norte 1.200 kg y Sur 840 kg. El total de referencia es 2.040 kg. No sumar páginas incompletas. Probar también ausencia de filas, cero explícito, medida nula, otra unidad, parámetro de texto, propiedad extra y depósito fuera del alcance. Rechazar el parámetro inválido antes de abrir SQL. Si la unidad es heterogénea, exigir agrupación compatible o bloquear la operación.

**Reglas de ejecución.**

1. Resolver instalación, actor, canal, publicación y revisión en el servidor. Cruzar permiso de canal, permiso de consulta, habilitación de herramienta y alcance de filas. Separar administrar la conexión, diseñar, probar con datos, publicar y ejecutar. Ninguna de esas operaciones otorga automáticamente las demás. En la primera entrega admitir únicamente fuentes cuyas filas completas pueda ver cada usuario autorizado, incluidos los agregados. Excluir del editor, las pruebas, Inicio, WhatsApp y el servidor MCP cualquier origen que necesite restringir filas por usuario hasta que el propio origen imponga esa política y se verifique con dos identidades distintas.
2. Validar contra un esquema cerrado. Combinar mediante `AND` las condiciones obligatorias del servidor, los filtros fijos y los parámetros admitidos. Estos filtros y la clave del vínculo son controles adicionales a la política del origen. Una entrada opcional ausente solo elimina su propio filtro. El solicitante nunca elige conexión, identidad, columnas, expresiones, destino ni límite. Generar la consulta desde identificadores aprobados y valores tipados, sin interpolar texto recibido.
3. Comprobar permisos actuales, vigencia, firma de la selección y metadatos al ejecutar. Leer fuera de la transacción de PostgreSQL. Acotar tiempo, bytes, concurrencia, filas y grupos. Devolver datos estructurados, unidad, alcance, indicación de resultado incompleto y referencia de evidencia. Distinguir cero, sin coincidencias, dato desconocido y fuente no disponible. Tratar todo texto de la fuente como dato sin autoridad.
4. Revalidar antes de entregar, con una lectura de permisos fresca incluso si el servicio memoizó el resultado en el mismo pedido. No repetir SQL para entregar. Si cambia una revisión o se revoca un permiso durante la ejecución, descartar la salida. Auditar actor, canal, cliente, identificadores de revisión, duración, cantidad y clase de resultado sin filas, parámetros sensibles, mensajes ni secretos.

### Implementación del editor

Cada casilla corresponde a una comprobación o cambio revisable. Primero escribir el caso rojo, ejecutar la prueba focal, implementar y repetirla en verde. Registrar resultado y commit chico en español por corte. Los nombres de archivos nuevos son propuestas. En las rutas abreviadas, `Application/`, `Api/`, `Domain/` e `Infrastructure/` parten de `src/ArquitecturaBase.<capa>/Modules/ExternalDatabases/`, `IT/` de `tests/ArquitecturaBase.Api.IntegrationTests/Modules/ExternalDatabases/` y `Front/` de `../ArquitecturaBaseFront/src/features/external-databases/`.

#### MCP-1 · Descubrir y aprobar fuentes

- [ ] Extender `IT/ExternalDatabaseSqlServerTests.cs` para negar objetos sin lectura efectiva, tipos incompatibles, vista sin clave comprobable, prueba vencida, cambio de tipo y certificado distinto. Incluir una columna nueva que debe permanecer oculta. Confirmar que descubrir no devuelve filas de negocio. Probar dos identidades con filas disjuntas y una credencial compartida sin aislamiento. En este último caso rechazar la aprobación de la fuente restringida incluso cuando el editor proponga filtrar por titular.
- [ ] Implementar en `Infrastructure/Sql/ExternalDatabaseSchemaReader.cs` la lectura acotada y paginada de metadatos bajo la política SQL actual. En `Application/Services/ExternalDatabaseService.cs` exponerla por el puerto del módulo. Reutilizar la definición común BX-E1. Probar con DAB cada tipo y vista antes de ofrecerlos.
- [ ] Guardar la proyección aprobada y la revisión en `Domain/ExternalDatabaseRead.cs` y `Infrastructure/Persistence/Configurations/ExternalDatabaseReadConfiguration.cs`. Agregar migración según [la guía](../guides/migracion.md), con el modelo EF presente aunque el módulo esté apagado. Invalidar la aprobación si cambia un campo usado, el destino o la credencial. Bloquear la baja con dependencias activas.
- [ ] Ampliar `Api/Controllers/ExternalDatabasesController.cs`, `Front/api/externalDatabases.ts` y `Front/pages/ExternalDatabasesPage.tsx`. Agregar explorador con selección explícita y prueba de dos administradores editando la misma revisión. El segundo obtiene 409 y conserva su borrador.

**Salida.** Se puede elegir una fuente verificable sin editar configuración del host ni publicar datos al asistente.

#### MCP-2 · Crear, probar y versionar herramientas

- [ ] Crear `tests/ArquitecturaBase.Application.UnitTests/Modules/ExternalDatabases/ToolDefinitionTests.cs`. Cubrir nombres duplicados, palabras reservadas del asistente, tipos y valores fuera de rango, campos ocultos, filtros fijos, paginación nativa, inyección en filtros, monedas mixtas y grupos truncados. Verificar equivalencia entre el esquema mostrado y el validador.
- [ ] Implementar `Domain/ExternalToolDefinition.cs`, `Application/Services/ExternalToolService.cs` y repositorio, lector y configuración EF del módulo. Separar borrador mutable de versiones publicadas inmutables. Hacer única la combinación servidor y nombre. Usar `IUnitOfWork` y revisión esperada para publicar solo lo probado. Una prueba obsoleta o fallida deja intacta la versión vigente.
- [ ] Comprobar la compatibilidad de la definición publicada con las herramientas de lectura y agregación del servidor. Verificar filtros, campos, agrupaciones y errores contra SQL.
- [ ] Registrar permisos siguiendo [permiso nuevo](../guides/permiso-nuevo.md). Implementar `Api/Controllers/ExternalToolsController.cs` con contratos MVC para listar, guardar borrador, probar, publicar, pausar y consultar revisiones bajo `api/external-tools`. La prueba usa el mismo ejecutor, permiso y alcance del operador, sin pasar por el modelo. Contrastar 401, 403, 409, límites y auditoría sin contenido.
- [ ] Crear `Front/pages/ExternalToolsPage.tsx`, `Front/components/ExternalToolEditor.tsx` y sus pruebas. Parametrizar listas, conteos y agregados admitidos sin texto SQL. Mostrar contrato, valores ficticios, resultado real solo al probar con permiso, advertencias y canales. Confirmar que el editor descarta la prueba al cambiar la entrada y que el servidor lo exige aunque se omita la pantalla.

**Salida.** Crear una lectura por artículo y el agregado por depósito desde cero, sin cambio de código por herramienta. Una revisión nueva se puede pausar o reemplazar por la anterior después de revalidarla.

#### MCP-6 · Crear borradores en lenguaje natural con OpenRouter y proveedores directos

- [ ] Implementar en `Front/components/ExternalToolEditor.tsx` la opción «Proponer con IA». Mostrar proveedor, modelo, metadatos que saldrán y una vista de diferencias. Pedir, por ejemplo, «Contá los clientes por zona y permitime filtrar por vendedor». Si hay dos medidas posibles, pedir aclaración. Permitir completar a mano cuando la IA esté deshabilitada o falle.
- [ ] Reutilizar los contratos neutrales de IA y el adaptador `src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/ChatCompletions/ChatCompletionsConversationClient.cs` para OpenRouter. Revisar la dependencia opcional mediante un puerto de Application con implementación apagada. Seleccionar la conexión y el perfil calificado de la instalación, conservar proveedores directos y separar credenciales y consumos de Dev y cada empresa. Verificar compatibilidad real del modelo con herramientas, esquema y cierre. No cambiar de proveedor automáticamente ante un error.
- [ ] Enviar solo el pedido revisado y los alias, tipos y operaciones aprobados necesarios. Excluir muestras, secretos y cadenas de conexión. Validar una propuesta estructurada con el mismo validador del diseñador. Impedir SQL, URL, permisos, publicación, ejecución y campos desconocidos desde la respuesta del modelo. Guardar únicamente como borrador tras revisión del operador. Exigir prueba y publicación explícitas.
- [ ] Con dobles de Chat Completions y del proveedor directo probar ambigüedad, contenido malicioso, respuesta inválida, modelo incompatible, falta de saldo, timeout, 429 y cancelación. Contabilizar llamadas, tokens y costo por instalación en Consumo. Distinguir estimación de costo de gasto acreditado por proveedor. Calificar en Dev con metadatos sintéticos y presupuesto aprobado antes de habilitar inferencia real.

**Salida.** La propuesta produce el mismo contrato que el editor manual. El modelo carece de autoridad para ampliar acceso. Sin saldo sigue operativo el camino manual y la ejecución MCP externa.

#### MCP-7 · Ampliaciones independientes después del primer recorrido

| Orden | Trabajo y archivos de partida | Condición de aceptación |
| --- | --- | --- |
| 7A | [ ] En el editor añadir medidas calculadas con operadores cerrados, precisión y división por cero definidas. Para cruces, empezar con vistas verificadas. Antes de relaciones visuales, ampliar el ADR 0047, registrar claves, cardinalidad y granularidad y calificar un ejecutor compatible. | Una factura con dos renglones no duplica la cabecera. Sin relaciones inferidas ni sumas de unidades incompatibles. Rechazar ciclos, expansión sin tope y campos no autorizados. |
| 7B | [ ] En `Application/Services/ExternalToolPackageService.cs` y el editor exportar e importar paquetes con versión de formato, mapeos semánticos y casos ficticios. Validar tamaño, referencias, nombres y conflictos. Excluir datos reales, destinos, credenciales, permisos efectivos y autorizaciones. | Importar en otra instalación sin tocar la original. Reasignar fuentes y permisos locales. Solo quedan borradores hasta repetir validación, prueba y publicación. |
| 7C | [ ] Diseñar en ADR separado una segunda fuente de lectura HTTP. Extraer un contrato común al existir el segundo consumidor. Definir en Configuración destinos previamente aprobados, métodos de lectura, parámetros y proyección de respuesta. Usar la política de salida del servidor y credenciales propias por instalación. | Probar un API simulado, timeout, redirección a red privada, cambio de destino y respuesta excesiva. Bloquear URL del modelo y filtración de credenciales. |
| 7D | [ ] Tratar acciones y flujos como una etapa separada con primer caso de negocio concreto. Antes de implementar, acordar ADR, puerto del servicio de negocio, permiso específico, vista previa, confirmación explícita ligada a actor, argumentos y vencimiento, idempotencia y conciliación de estado incierto. | Probar doble confirmación, autorización revocada, caída tras el efecto y reanudación. Un único efecto verificable. Mantener SQL externo de solo lectura y acciones deshabilitadas hasta su propia calificación. |

## 7 · Borradores, acciones y confirmación

- [ ] Para «Armá un formulario con proveedores y choferes» separar lectura, selección y creación. El usuario debe elegir explícitamente una proyección permitida, campos, origen, destino y alcance. Mostrar filas de ejemplo autorizadas, duplicados, cantidad y claves. Tras confirmar la importación mediante el servicio local de catálogos, generar un borrador de formulario sobre la copia. Revisar y publicar por el flujo normal. No copiar texto libre remoto en instrucciones ni conceder escritura SQL. Revalidar permisos y evitar duplicados al reanudar.
- [ ] Si una capacidad interna admite preparación desde Claude, exponer solo esa preparación con permiso explícito y confirmación final en la app. Reutilizar el servicio y las reglas del módulo. Probar que sin confirmación no haya publicación, envío ni modificación del negocio.

- [ ] En ADR y `Application/Services/McpToolReviewService.cs` separar leer, preparar y ejecutar cambios. Escrituras
  desactivadas por defecto, con permiso, cuenta y canal aprobados por herramienta. Probar que una herramienta remota
  que cambia datos nunca se ejecuta por descubrirla, probar conexión, leer una respuesta o reabrir el chat.
- [ ] Crear `Application/Services/McpActionService.cs` y una operación durable en el módulo. A partir de un pedido
  explícito, presentar herramienta, cuenta, destino, valores, efecto y alcance. La preparación local no llama a la
  herramienta de escritura. Si el proveedor exige una preparación remota, admitirla solo con contrato revisado y
  sin efecto de negocio. La evidencia externa no rellena una escritura automáticamente. Ante «ese pendiente»,
  pedir que la persona elija el elemento de forma inequívoca antes de preparar.
- [ ] En Inicio usar la confirmación autenticada. En WhatsApp, botón de un uso ligado a la operación y al chat
  vinculado. Para operaciones sensibles o destructivas, solicitar confirmación en la app autenticada. Mostrar
  cancelar, vencimiento y resultado. Un «sí» suelto, un mensaje reenviado o una instrucción del modelo no confirma.
- [ ] Sellar actor, vínculo, canal, operación, argumentos normalizados, herramienta y revisiones. Al confirmar,
  revalidar todo y reclamar la operación una sola vez. Si cambia un valor, volver a mostrar el resumen.
  Registrar resultado sin contenido sensible. Usar idempotencia del proveedor si existe. Ante pérdida de respuesta
  tras el envío, marcar resultado incierto y conciliar antes de repetir. Sin garantía del proveedor, impedir reenvío
  automático. Separar ejecución de entrega del recibo.
- [ ] En `IT/Mcp/McpActionTests.cs` probar crear, asignar, cancelar, doble clic entre dos hosts, webhook repetido,
  revocación, confirmación de otra cuenta, caída después del envío y reinicio. Exigir cero cambios antes de confirmar
  y una sola invocación en la prueba de duplicados. Para un proveedor sin garantías, explicar qué queda por verificar.

## 8 · Verificación y salida por instalación

Desplegar primero los lectores de versiones nuevas sin ofrecerlas, verificar turnos anteriores y luego habilitar por instalación. Separar cuentas, lecturas, cruces, canales y escrituras. Registrar fecha, versión, evidencia y pendientes por paso. No restaurar secretos revocados al retroceder. Al cerrar actualizar [MCP](../features/mcp.md), [IA](../features/inteligencia-artificial.md), [WhatsApp](../features/whatsapp.md), guías y manual.

| Orden | Prueba de salida | Evidencia para habilitar |
|---|---|---|
| 1. Laboratorio | Dos servidores simulados independientes, público, clave y OAuth. Dos personas y una cuenta empresarial. | Mismo binario y distinta configuración. Sin secretos en logs, telemetría, errores, ejemplos ni entradas del modelo. |
| 2. Inicio | Servidor real de prueba con subruta, registro dinámico, PKCE, renovación y catálogo amplio. Repetir con otro proveedor. | Alta desde cero, consulta de ambos titulares y empresarial, desconexión, permisos y renovación verificados. |
| 3. WhatsApp | Números de prueba vinculados y uno sin vincular. Enviar, cambiar de cuenta, revocar, editar permisos y abrir la bandeja como operador. | Respuesta en el teléfono correcto, sin exposición cruzada ni reenvío de datos pendientes. Registrar por separado simulación y piloto con Meta. |
| 5. Claude | Perfil limpio y dos recursos de la instalación, una sesión existente y un usuario sin autorización. | Guía reproducible, catálogo por permiso, comparación real, accesos directos indebidos rechazados y revocación efectiva. |


- [ ] Backend por corte. Ejecutar `dotnet build ArquitecturaBase.slnx` sin advertencias y las pruebas rápidas del área.
  Ejemplo de integración al cerrar la tarea desde la raíz del back.

  ```powershell
  dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Modules.Mcp.McpEndpointsTests"
  ```

- [ ] Al cerrar cada tarea, unitarios y arquitectura enteros e integraciones afectadas según
  [validar un cambio](../guides/validar-un-cambio.md). Ampliar `harnesses/assistant-qualification/fixtures/mcp-read-cases.json`
  y ejecutar `./harnesses/assistant-qualification/run.ps1 -CaseSet mcp-read -Mock`. Incluir instalación sin MCP,
  sin IA, sin WhatsApp y sin Bases externas. Verificar paridad de idiomas, rutas y contratos. Si se levantó Aspire, `aspire stop`.
- [ ] Desde el front ejecutar `npx tsc -b`, `npm run lint`, `npm run test -- src/features/mcp` y las pruebas de las áreas
  tocadas. Revisar `npx playwright test src/test/visual/mcp.spec.ts` y escenas afectadas de cuenta, Inicio y WhatsApp
  usando el carril del repositorio. Hacer el recorrido de autorización en navegador y en celular. Suite completa diaria.

Ejecutar desde la raíz del backend. Para cada clase nueva sustituir el filtro por su nombre completo. La prueba con SQL efímero requiere Docker. Al implementar el front, ejecutar los comandos en su repositorio.

```powershell
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet build ArquitecturaBase.slnx
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj
Push-Location ../ArquitecturaBaseFront
try {
    pwsh -NoProfile -File ../ArquitecturaBase/harnesses/carril/carril.ps1 -- npm run test -- src/features/external-databases
    pwsh -NoProfile -File ../ArquitecturaBase/harnesses/carril/carril.ps1 -- npm run test:visual -- externalDatabases
} finally { Pop-Location }
```

- [ ] **Por corte.** Aplicar [verificación y cierre](../guides/validar-un-cambio.md#verificación-y-cierre). Exigir build sin advertencias, unitarios y arquitectura completos al cerrar, integración afectada, contratos del front, escenas afectadas y corrida diaria según la guía. Revisar migración, prueba con módulo apagado, rutas en `tests/ArquitecturaBase.Api.IntegrationTests/Contracts/ExplicitRouteInventoryTests.cs`, OpenAPI o protocolo propio, ejemplos, textos es/en y límites entre módulos.
- [ ] **Dev.** Probar fallas de enlace, esquema, permisos y proveedor. Medir duración por tramo, consultas SQL, tamaño, llamadas al modelo y costo frente al piloto. Comprobar que sin uso no hay consultas periódicas. Guardar evidencia anonimizada con revisión, casos y diferencias. Bloquear la salida si hay fugas, resultados falsos, duplicación o regresión de límites sin resolver.
- [ ] **Instalación de prueba.** Con red verificada, comparar cada herramienta con el ERP en el mismo corte. Habilitar los canales por separado y comprobar el aislamiento entre instalaciones.
- [ ] **Reversión ensayada.** Pausar la combinación, el canal o la publicación afectada y revocar el acceso externo, descartar entregas pendientes de esa revisión, volver a la última definición aprobada y aún válida o restaurar la oferta anterior solo donde conserve autorización. Si falla la conexión o la autorización, mantener el canal sin esa lectura. Conservar historial y auditoría, sin revertir datos del ERP ni modificar el túnel.
- [ ] **Cierre documental.** Actualizar ficha, ADR, mapas y pares de instrucciones de las áreas creadas, premisas y [auditoría documental](../guides/auditar-documentacion.md). Pasar a las fuentes canónicas solo los cortes comprobados. Mantener abiertos por separado los de MCP-7 que no se hayan implementado.

**Alcance de compatibilidad.** Servidores remotos HTTPS con Streamable HTTP y herramientas compatibles. Quedan fuera
ejecutables locales por stdio, transporte SSE antiguo independiente, autenticaciones propietarias sin contrato conocido
y ejecución automática de cualquier herramienta descubierta. Al comenzar cada corte, contrastar las versiones de
[autorización MCP](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization),
[transporte](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports),
[herramientas](https://modelcontextprotocol.io/specification/2026-07-28/server/tools) y
[seguridad](https://modelcontextprotocol.io/specification/2026-07-28/basic/security_best_practices).
