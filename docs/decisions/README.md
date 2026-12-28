# Decisiones de arquitectura (ADR)

Un ADR (*Architecture Decision Record*) registra una decisión que cambia cómo se escribe el código de la plantilla: qué se decidió, por qué y qué se descartó. Sirve para que una persona o un agente no reabra una discusión cerrada ni invente una variante propia. El contrato vigente se detalla en arquitectura o features y su aplicación, en las guías. Los planes conservan trabajo pendiente y se retiran al consolidarse según la [rutina documental](../guides/auditar-documentacion.md).

## Formato

- Un archivo por decisión: `NNNN-titulo-corto.md`, con número correlativo de cuatro cifras. Un número no se reutiliza.
- Secciones, en este orden:
  1. el título, con su número;
  2. **Estado**: `Propuesta`, `Aceptada` o `Reemplazada por NNNN`, con la fecha;
  3. **Contexto**: qué pasaba y por qué había que decidir;
  4. **Decisión**: qué se hace, en una o dos frases;
  5. **Consecuencias**: lo que cambia, lo que cuesta y lo que obliga a futuro;
  6. **Alternativas descartadas**: cada una con su motivo.
- Un ADR aceptado no se reescribe. Si la decisión cambia, se escribe uno nuevo y el anterior pasa a `Reemplazada por NNNN`.
- En español rioplatense y corto: si hace falta más de una pantalla, el detalle va a la fuente canónica correspondiente.

## Índice

Las siete primeras salen de las decisiones D1 a D7 del plan de estandarización de 2026-09-26, que a su vez sale del code review del 2026-09-26. El usuario las confirmó ese día tal como estaban recomendadas.

| ADR | Decisión | Estado |
|---|---|---|
| [0001](0001-transaccion-explicita-por-caso-de-uso.md) | Una sola forma de guardar: transacción explícita por caso de uso | Aceptada, 2026-09-26; implementada el 2026-09-27 |
| [0002](0002-contratos-http.md) | Todo body y query de entrada tiene un contrato en `Api/Contracts/<Área>` | Aceptada, 2026-09-26 |
| [0003](0003-sin-eventos-de-dominio.md) | Sin eventos de dominio: se quitan `AggregateRoot` e `IDomainEvent` | Aceptada, 2026-09-26 |
| [0004](0004-roles-como-area-de-referencia.md) | Roles es el área de referencia para copiar | Aceptada, 2026-09-26 |
| [0005](0005-sin-versionado-de-api-por-ahora.md) | La API no se versiona por ahora; el primer cambio incompatible introduce `Asp.Versioning` | Aceptada, 2026-09-26 |
| [0006](0006-migraciones-y-seed-fuera-de-development.md) | Seed idempotente en todos los ambientes y migraciones con bundle fuera de Development | Aceptada, 2026-09-26; implementada el 2026-09-28 |
| [0007](0007-whatsapp-como-modulo-opcional.md) | WhatsApp es un módulo opcional dentro del mismo repo | Aceptada, 2026-09-26; implementada el 2026-09-29; enmendada por el 0040 el 2026-12-07 (se prende por instalación) |
| [0008](0008-nombres-de-repositorios-y-lectores.md) | Los métodos de repositorios y lectores se nombran por lo que devuelven | Aceptada, 2026-09-27 |
| [0009](0009-redis-como-unico-cache-de-datos.md) | Redis directo es el único caché de datos compartidos | Aceptada, 2026-09-30; enmendada por el 0032 el 2026-11-16 (los permisos sin caché y sin Redis la app sigue) |
| [0010](0010-catalogo-de-permisos-extensible.md) | Catálogo compuesto por el núcleo y fuentes de módulos opcionales | Aceptada e implementada, 2026-10-02; enmendada por el 0032 el 2026-11-16 (el seed no invalida permisos) |
| [0011](0011-separacion-acceso-y-atencion-whatsapp.md) | Acceso explícito independiente de la atención Manual, con eventos y botones históricos | Aceptada, 2026-10-02 |
| [0012](0012-azure-blob-como-primer-proveedor-de-archivos.md) | Azure Blob Storage como primer proveedor, con prueba desde local contra Azure real | Aceptada, 2026-10-02; implementada con su primer consumidor y verificada con Azure real el 2026-10-15 ([archivos privados](../architecture/backend.md#archivos-privados)) |
| [0013](0013-composicion-de-modulos-en-tests.md) | Contribuciones extensibles de módulos en el arnés de tests | Implementada, 2026-10-02 |
| [0014](0014-credenciales-de-ia-fuera-de-la-base.md) | AES-GCM y HMAC con anillo externo por instalación | Implementada, 2026-10-02 |
| [0015](0015-colas-transaccionales-cifradas.md) | Colas transaccionales cifradas | Aceptada, 2026-10-03 |
| [0016](0016-proteccion-de-claves-data-protection.md) | Protección de claves Data Protection | Aceptada, 2026-10-03 |
| [0017](0017-inicio-asistente-y-operaciones-durables.md) | Inicio con assistant-ui y operaciones durables | Aceptada, 2026-10-04; enmendada por el 0042 el 2026-12-07 (MCP externo gobernado en Inicio) |
| [0018](0018-robustez-proporcional-al-efecto.md) | Robustez proporcional al efecto y verificación por paso | Aceptada, 2026-10-11 |
| [0019](0019-sql-de-configuracion-acotado-a-catalogos.md) | SQL de configuración acotado a catálogos | Aceptada, 2026-10-11; sin SQL configurable por ahora: Query/K5 se retoma si Filters no alcanza |
| [0020](0020-motor-unico-de-ia-con-capacidades.md) | Motor único de IA con capacidades por módulo | Aceptada, 2026-10-16; rige desde la Etapa 5 de formularios; enmendada por el 0034 desde la etapa 1 de su plan (para crear, editar o eliminar, acciones declaradas y una propuesta común); enmendada por el 0042 el 2026-12-07 (capacidades MCP de lectura en Inicio); precisada por el 0059 el 2026-12-26 (cada función declara dónde se ofrece) |
| [0021](0021-respuestas-redactadas-por-el-asistente.md) | Respuestas redactadas por el asistente, con límites | Aceptada, 2026-10-21; rige desde Casos del asistente. Enmendada por el [0046](0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md): su punto 8 (calificación por perfil) se reemplaza. Enmendada el 2026-12-28 (AB-352): también redacta sin un caso, y no saber no deriva |
| [0022](0022-lectura-de-documentos-con-ia.md) | Lectura de documentos con IA | Aceptada, 2026-10-22; rige desde Documentos por WhatsApp |
| [0023](0023-arca-como-modulo-opcional.md) | ARCA como módulo opcional y sus credenciales | Aceptada, 2026-11-03; rige desde la etapa 1 de ARCA |
| [0024](0024-ia-arma-formularios-y-catalogos.md) | La IA arma formularios y catálogos a pedido | Aceptada, 2026-11-04; rige desde la etapa 1 de [su plan](../features/formularios.md#la-ia-arma-formularios-y-catálogos--etapa-1-2026-11-04) |
| [0025](0025-familias-de-servicios-arca.md) | Familias de servicios dentro del módulo ARCA | Aceptada, 2026-11-04; rige desde la etapa 1 de ARCA |
| [0026](0026-robot-de-delegacion-arca.md) | Robot de delegación sobre la página de ARCA y la clave fiscal en memoria | Aceptada, 2026-11-09; rige desde la etapa 6 de ARCA ([su plan](../features/arca.md#delegación-con-robot-modo-3)) |
| [0027](0027-delegacion-guiada-arca.md) | Delegación guiada en ARCA | Aceptada, 2026-11-09; rige desde la [etapa 5 de ARCA](../features/arca.md#delegación-guiada-etapa-5) |
| [0028](0028-emision-de-comprobantes-arca.md) | Emisión de comprobantes en ARCA: cola, numeración y reconciliación | Aceptada, 2026-11-09; rige desde la [etapa 3 de ARCA](../features/arca.md#emisión-de-comprobantes-etapas-3-y-4); el 0031 reemplaza su decisión 5 en lo que dice del 10016 |
| [0029](0029-biblioteca-de-estandares.md) | La biblioteca de estándares, aportada por los módulos como datos | Aceptada, 2026-11-09; rige desde la etapa 2 de ARCA ([regla](../features/formularios.md#biblioteca-de-estándares--bi1-a-2026-11-09)) |
| [0030](0030-contenido-del-chat-cifrado.md) | El contenido del chat de WhatsApp se guarda cifrado | Aceptada, 2026-11-14; rige desde la tarea 20 del [plan de la bandeja](../plans/2026-10-01-bandeja-whatsapp.md) |
| [0031](0031-fecha-rechazada-y-numero-adelantado-arca.md) | La fecha que ARCA rechaza y el número que ARCA tiene adelantado van a una persona | Aceptada, 2026-11-14; la fecha rige desde el arreglo de H1 (0385b59b) y el número adelantado, desde el de H3 (6ee20368), según la [revisión de ARCA](../reviews/2026-11-14-arquitectura-arca.md#cómo-seguir) |
| [0032](0032-sin-redis-la-app-sigue.md) | Sin Redis la app sigue, y los permisos se leen de la base | Aceptada, 2026-11-14; rige desde el 2026-11-16 (N9 de la [revisión del núcleo](../reviews/2026-11-14-arquitectura-nucleo.md)); enmienda el 0009 y el 0010 |
| [0033](0033-motores-configurables-para-procesos.md) | Los procesos se arman con motores configurables, a mano o con la IA | Propuesta, 2026-11-19, en espera desde el 2026-12-26 (AB-40); sale de [procesos cargados a mano](../plans/2026-11-19-procesos-cargados-a-mano.md); su punto 4 sigue al [0034](0034-acciones-del-asistente.md) |
| [0034](0034-acciones-del-asistente.md) | Acciones del asistente: la IA prepara y la pantalla de siempre confirma | Aceptada, 2026-11-19; rige desde la etapa 1 de [su plan](../plans/2026-11-19-procesos-cargados-a-mano.md#acciones-del-asistente); enmienda el 0020; enmendada el 2026-12-02: el pedido al soporte de la app se crea en el chat de WhatsApp (regla 6); enmendada el 2026-12-13: la respuesta de un formulario marcado «Conversando» se guarda en el chat (regla 6) |
| [0035](0035-bot-de-desarrollo-en-github-actions.md) | Un bot de desarrollo en GitHub Actions lleva un ticket de Jira a sus PR | Aceptada, 2026-11-29; rige desde su piloto (AB-88); su rama y su PR son el «pedido explícito» que admite `AGENTS.md` |
| [0036](0036-soporte-como-modulo-opcional.md) | Soporte es un módulo opcional y su conexión con Jira la fija el despliegue, con una sola cuenta | Aceptada, 2026-11-29; rige desde la fase 1 de [Soporte](../features/soporte.md). Enmendada el 2026-12-02: la fase 2 consulta Jira a pedido, sin avisos que lleguen solos; la fase 3 sube el video directo al Storage y borra los pedidos cerrados; la fase 4 deja abrir los pedidos abiertos de la empresa y seguirlos con «A mí también me pasa», y la fase 5 clasifica los pedidos con la IA de la app, con los componentes y las prioridades de Jira, y la fase 6 deja reabrir un pedido resuelto (la cuenta mueve tickets en `SOP`) y crea pedidos «Sistema» con las fallas que la app anota; la fase 7 crea pedidos desde el chat de WhatsApp, con un puerto del núcleo. Enmendada por el 0040 el 2026-12-07: además, `Modules:Helpdesk:Enabled` lo apaga entero; enmendada por el [0045](0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md) |
| [0037](0037-respuesta-propuesta-una-forma-un-validador.md) | La respuesta propuesta tiene una forma, un validador y un manejador por tipo de pregunta | Aceptada, 2026-12-01; rige desde la etapa 1 de [C1](../plans/2026-11-19-procesos-cargados-a-mano.md#c1-varios-ítems-de-un-solo-mensaje) |
| [0038](0038-los-workers-esperan-un-aviso.md) | Los workers esperan un aviso de PostgreSQL, no preguntan cada tanto si hay trabajo | Reemplazada el 2026-12-07 por la [0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md); había sido aceptada el 2026-12-06 y enmendada el 2026-12-07 (AB-288) |
| [0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) | Mensajería con Wolverine y jobs con Hangfire | Reemplazada para transporte y calendario por el ADR 0050. |
| [0040](0040-modulos-habilitados-por-instalacion.md) | Los módulos opcionales se prenden por instalación con `Modules:<Módulo>:Enabled` | Aceptada, 2026-12-07; rige desde la Etapa 1 de [su plan](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md); enmienda el 0007 y el 0036 y precisa MO1-B del 0033 |
| [0041](0041-bases-externas-de-solo-lectura-por-tunel.md) | Bases externas de sólo lectura, por túnel | Aceptada, 2026-12-07; rige desde la Etapa 3 de [su plan](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md) |
| [0042](0042-conexiones-mcp-gobernadas-para-el-asistente.md) | Conexiones MCP gobernadas para el asistente de Inicio | Aceptada, 2026-12-07; rige desde la Etapa 4 de [su plan](../plans/2026-12-07-modulos-por-empresa-tuneles-y-mcp.md); enmienda el 0017 y el 0020 |
| [0043](0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) | Avisos en vivo por SSE, sin sondeo de pantallas | Aceptada, 2026-12-08; rige por los cortes `LV1` a `LV5` de [su diseño](../reviews/2026-12-08-antigravity-avisos-en-vivo.md) (AB-305) |
| [0044](0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md) | Índice transaccional de referencias de catálogos, locks por definición y lecturas acotadas en Formularios | Aceptada, 2026-12-08; rige desde `EC-3` (locks por definición, caché de ajustes e índices base) y `EC-6` / `EC-7` del [plan de escalabilidad](../plans/2026-12-08-escalabilidad-consultas-y-carga.md) |
| [0045](0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md) | Sincronización de Jira en segundo plano y video en streaming | Aceptada, 2026-12-09, desde EC-8 |
| [0046](0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md) | Proveedor y modelo de texto elegidos por cada instalación, sin calificación previa por modelo | Aceptada, 2026-12-12; rige desde P4 de [su plan](../plans/2026-10-04-panel-conversaciones-inicio.md#proveedores-y-modelos-elegidos-por-cada-instalación--2026-12-12); enmienda el 0021. Enmendada el 2026-12-28 (AB-352): su punto 6 nombra `whatsapp.draft-reply@2` y ya no cuenta la derivación ante la duda |
| [0047](0047-lecturas-definidas-sobre-bases-externas.md) | Lecturas definidas sobre bases externas, para catálogos y para el asistente de Inicio | Propuesta, 2026-12-13; sale de los [catálogos con orígenes externos](../plans/2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13) y de las [consultas a la base de la empresa](../plans/2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13); completa el punto 6 del 0041 |
| [0048](0048-codigo-propio-de-cada-empresa.md) | Código exclusivo en módulos privados por instalación dentro de la misma app | Aceptada, 2026-12-15. AB-283 y AB-291. El [armado y la composición por instalación](../guides/codigo-propio-de-una-empresa.md), programados el 2026-12-23; faltan [tablas, pantallas y publicación](../plans/2026-11-27-produccion-por-cliente.md#etapas-de-implementación). |
| [0049](0049-cero-consultas-de-descubrimiento-en-reposo.md) | Cero consultas periódicas para descubrir trabajo en reposo | Reemplazada el 2026-12-27 por el [0058](0058-nada-se-despierta-solo-sin-gente.md); había sido aceptada el 2026-12-15. Reemplaza en parte al [0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md). |
| [0050](0050-rabbitmq-y-calendario-por-eventos.md) | RabbitMQ y calendario por eventos | Implementación local, 2026-12-15. Corte por instalación. |
| [0052](0052-piloto-sql-mcp-server.md) | Piloto de SQL MCP Server con fuentes de lectura aprobadas | Retirada el 17/12/2026. Se conserva el cliente MCP por URL. |
| [0053](0053-sql-mcp-en-la-replica-de-la-api.md) | SQL MCP Server en la réplica de la API con el túnel existente | Retirada el 17/12/2026. Las consultas usan Bases externas. |
| [0054](0054-casilla-de-correo-de-cada-empresa.md) | La casilla de correo de cada empresa se conecta desde Configuración, aparte de la cuenta de la instalación | Aceptada, 2026-12-22. Sin programar. [Diseño](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md). |
| [0055](0055-reportes-declarados-con-una-ficha.md) | Un reporte se declara con una ficha y el núcleo lo exporta y lo manda | Aceptada, 2026-12-22. Ver y exportar, programados el 2026-12-23 ([reglas](../features/reportes.md)); el correo y el asistente, sin programar. [Diseño](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md). |
| [0056](0056-piezas-y-recorridos-en-un-diagrama.md) | Circuitos del asistente y recorridos de formularios con piezas de un catálogo cerrado | Propuesta, 2026-12-22; falta confirmar la lista de piezas (CI10) |
| [0057](0057-servicios-de-arca-de-un-sector.md) | Los servicios oficiales de ARCA de un sector van en la base, apagados; el cálculo propio de cada empresa, en su carpeta privada | Aceptada, 2026-12-26 (AB-428). Sin programar. Acota AB-145 y complementa el [0025](0025-familias-de-servicios-arca.md) |
| [0058](0058-nada-se-despierta-solo-sin-gente.md) | Sin gente usando la app, nada se despierta solo, tampoco dentro de una dependencia | Aceptada, 2026-12-27 (AB-373); falta corregir los [desvíos](../architecture/backend.md#trabajo-en-reposo). Reemplaza al [0049](0049-cero-consultas-de-descubrimiento-en-reposo.md) |
| [0059](0059-limites-entre-canal-asistente-y-conocimiento.md) | Límites entre el canal, el asistente y el conocimiento del negocio | Aceptada, 2026-12-26 (AB-352); se aplica por etapas en [su plan](../plans/2026-12-17-ab-352-herramientas-del-asistente.md). Precisa el punto 3 del 0020 |

Un enlace a un plan dice desde cuándo rige; al retirar ese plan, la auditoría documental lo cambia por la regla que quedó en `features` o en la arquitectura.
