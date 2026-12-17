# Auditoría de calidad y limpieza de ArquitecturaBase

16/12/2026 · [Plan por etapas](../plans/2026-12-16-limpieza-backend-frontend.md) · [Pedido independiente para Antigravity](2026-12-16-prompt-antigravity.md)

**Prioridad inmediata.** Proteger la sincronización de Soporte ante una página incompleta y corregir la espera de sugerencias de WhatsApp. Después conviene reducir lecturas repetidas en la purga de IA, en los documentos de WhatsApp y en la vista previa de Formularios. Las mejoras estéticas quedan para cuando se toque cada área.

| Prioridad | Qué atender | Referencias |
| --- | --- | --- |
| Alta | Sincronización y reenvío de comentarios de Soporte | Q01 |
| Media | Contador de WhatsApp y portabilidad de migraciones | Q02, Q10 |
| Media, confirmar costo | Lecturas en lote y conciliación de historiales | Q03, Q04, Q05, Q06 |
| Media, trabajo en curso | Excepciones de sondeo con retiro previsto | Q13 |
| Baja | Reutilización local, candidatos sin consumidor, complejidad y desempates | Q07, Q08, Q09, Q11, Q12, Q14 |

**Cómo leer el informe.** Para decidir el primer cambio, leer Q01, Q02 y Q10. Para ver la cobertura, ir a los recorridos por área, el inventario y el anexo de los 30 criterios. Para ejecutar cada ajuste, seguir los cortes del plan. En cada sección, la revisión distingue los escenarios comprobados de los efectos posibles.

## Alcance y evidencia

- Backend en `main`, `fb4400e72eec4deab2b8063491075de5d8500660`. Frontend en `main`, `8e59b0d7eecdbd4064a9ca0a07de3829408c579b`. Se usaron copias de Git fuera de los repositorios. El front estaba limpio. En el momento de exportar el back había 111 entradas modificadas, 12 eliminadas y 32 sin seguimiento. La cifra cambió durante la revisión. La migración local de mensajería queda fuera de los veredictos sobre el commit. Al cruzar los archivos citados con el diff de la sesión, se detectaron cambios en `Program.cs`, `AppHost.cs` y `UnitOfWork.cs`. Revalidar esos recorridos al integrar la migración.
- Revisión transversal de todos los archivos C# de producto en `src` y TS/TSX en `src` con las exclusiones detalladas al final. Lectura dirigida de recorridos, reglas y pruebas. Se comprobaron símbolos, dependencias declaradas, duplicaciones, consultas en bucles, orden y topes, errores, estado, traducciones, caché y cobertura de casos. Las referencias llevan a la copia de trabajo y la línea corresponde al commit. Para resolver una diferencia, usar `git show <sha>:<ruta>` en el repo correspondiente.
- Las conclusiones de comportamiento se limitan a las rutas comprobadas. El barrido automático es completo dentro del inventario. La inspección manual de cada rama, una prueba de carga, una revisión visual, una auditoría de seguridad y la certificación formal de los 30 criterios en tres horizontes quedan fuera de la evidencia obtenida. Se usaron como referencia las guías de [validación](../guides/validar-un-cambio.md) y [arquitectura](../guides/revisar-arquitectura.md).
- Prioridad alta si hay riesgo de deshacer información o repetir un efecto externo. Media si se observó un error visible o trabajo que se multiplica con el volumen. Baja si el beneficio es local. Esfuerzo chico si queda en una pieza y sus pruebas, mediano si cruza capas, grande si exige coordinar módulos o canales. La prioridad no equivale a una frecuencia medida.

## Verificación ejecutada

| Comprobación | Resultado en el corte auditado |
| --- | --- |
| Backend · `dotnet build ArquitecturaBase.slnx` | Correcto, 0 advertencias y 0 errores. |
| Backend · `dotnet test --no-build --project` de cada proyecto unitario | Domain 1.784/1.784 y Application 7.629/7.629. En total 9.413 unitarios pasaron, ninguno omitido. |
| Backend · ArchitectureTests | Primera corrida, 290/295. Cuatro casos de [HelpdeskRemovalGuideTests.cs · 96](../../tests/ArquitecturaBase.ArchitectureTests/Modules/Helpdesk/HelpdeskRemovalGuideTests.cs#L96) dependen de `git ls-files`, que devolvió 128 en la exportación inicial sin índice. El quinto fue Q10. Con índice Git y CRLF se repitieron las dos clases afectadas, 11/12 pasaron y el único fallo fue el SQL de la migración. Se extrajo solamente la migración del mismo commit con `git -c core.autocrlf=false archive`, se recompiló y pasaron los 7/7 casos de portabilidad con LF. No se repitió la suite entera. |
| Backend · cliente Jira | Los 106 casos existentes de `JiraHelpdeskTicketClientTests` pasaron. Tres sondas temporales con el mismo cliente y un doble HTTP dieron un control correcto y dos fallos esperados de diagnóstico. De los 109 casos combinados pasaron 107. No se envió nada a Jira. |
| Frontend · TypeScript y lint | `tsc --noEmit -p tsconfig.app.json` y Oxlint terminaron con código 0. Los seis archivos de arquitectura de la receta de lint se ejecutaron de a uno con Vitest en la copia, 71/71 correctos. Se canceló únicamente la espera del comando agrupado antes de que comenzara. |
| Frontend · Vitest | 73/73 en nueve archivos. Paridad de locales y sugerencias de WhatsApp (36). Contratos exportados de IA, catálogos y entradas de Formularios, Bases externas, Soporte, MCP y asistente de WhatsApp (37). Se usaron los ejemplos versionados. No se regeneraron en esta revisión. |
| Frontend · sonda Q02 | Falló la expectativa de estabilidad cinco segundos después del vencimiento. Reloj simulado y API doblada, en una copia externa al repositorio. |

Los ensayos diagnósticos se separan de las pruebas existentes. Los comandos pesados se serializaron mediante el carril. No se ejecutó la integración completa con Docker, la corrida diaria completa, el flujo visual de Playwright, la app con Aspire, pruebas en dispositivos ni ensayos con proveedores reales. Los casos de costo de consultas surgen del código y requieren conteos con PostgreSQL.

## Hallazgos por identificador

### Q01 · Soporte · alta · esfuerzo mediano · lectura incompleta de comentarios

**Escenario.** Jira indica que hay un comentario y responde con una página vacía. El cliente acepta el conjunto vacío. También da por terminada una página vacía tras recibir solamente una parte. Paginación de 100 en 100 en [JiraHelpdeskTicketClient.cs · 36](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L36) y [JiraHelpdeskTicketClient.cs · 345](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L345). La condición de salida en [JiraHelpdeskTicketClient.cs · 361](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L361) une dos casos diferentes. El lector de [JiraHelpdeskTicketClient.cs · 521](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L521) extrae los comentarios y el total.

**Verificación aislada.** Con HTTP 200 y `{"startAt":0,"maxResults":100,"total":1,"comments":[]}`, `ListCustomerCommentsAsync` devolvió `Listed` y `FindCommentAsync` devolvió `NotFound`. En ambos casos se esperaba `Uncertain`. Al cambiar el total a 0, la búsqueda devolvió correctamente `NotFound`. Se confirmó la clasificación errónea del cliente. Los efectos posteriores se deducen del código y no se provocaron en una base ni en Jira.

- Al sincronizar, el cliente lo devuelve como listado válido en [JiraHelpdeskTicketClient.cs · 293](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L293). [HelpdeskSyncService.cs · 168](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncService.cs#L168) y [HelpdeskSyncSteps.cs · 73](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskSyncSteps.cs#L73) lo aplican al pedido con comentarios cargados en [HelpdeskRequestRepository.cs · 48](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Repositories/HelpdeskRequestRepository.cs#L48). [HelpdeskRequest.cs · 651](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L651) quita del historial local todo identificador ausente. La relación usa la colección seguida y borrado en cascada en [HelpdeskRequestConfiguration.cs · 77](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Configurations/HelpdeskRequestConfiguration.cs#L77). Un falso vacío puede hacer desaparecer comentarios en la app hasta una sincronización completa. Jira conserva sus originales.
- Al resolver un envío incierto, [JiraHelpdeskTicketClient.cs · 319](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Jira/JiraHelpdeskTicketClient.cs#L319) puede devolver `NotFound` para el marcador omitido. [HelpdeskReplyDispatchService.cs · 123](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyDispatchService.cs#L123) corta ante encontrado o incierto. El camino restante puede volver a comentar en [HelpdeskReplyDispatchService.cs · 162](../../src/ArquitecturaBase.Application/Modules/Helpdesk/Services/HelpdeskReplyDispatchService.cs#L162).
- Contraprueba. Un error HTTP ya se trata aparte. [JiraHelpdeskTicketClientTests.cs · 614](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/JiraHelpdeskTicketClientTests.cs#L614) comprueba dos páginas completas y [JiraHelpdeskTicketClientTests.cs · 668](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/JiraHelpdeskTicketClientTests.cs#L668) una falla HTTP en la segunda. El caso de interés es HTTP exitoso con total todavía pendiente. No se observó un incidente en un proveedor real.
- Corregir en la lectura común. Si no hay progreso y faltan elementos, devolver el estado incierto existente. Mantener válido el vacío con total cero. Probar que se conserva el último historial y que la recuperación no dispara otro envío. Por separado, medir páginas, bytes y tiempo. El detalle también carga ambos historiales completos en [HelpdeskRequestReader.cs · 240](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Readers/HelpdeskRequestReader.cs#L240) y la pantalla los recorre en [RequestConversation.tsx · 61](../../../ArquitecturaBaseFront/src/features/helpdesk/components/RequestConversation.tsx#L61). Evitar truncarlos al sincronizar.

### Q02 · WhatsApp web · media · esfuerzo chico · contador de reintento

Después de un minuto sin actividad y un 429 con 30 segundos de espera, el hook entregó **91 segundos inicialmente**. Después de vencer, hubo **5 renders en 5 segundos**, con una sola lectura HTTP total. El valor visible se calcula con un reloj que quedó en el montaje. El intervalo se crea al entrar en espera y se limpia al desmontar o cambiar el plazo, nunca al alcanzar cero. Véanse [useAssistantSuggestion.ts · 46](../../../ArquitecturaBaseFront/src/features/whatsapp/hooks/useAssistantSuggestion.ts#L46), [useAssistantSuggestion.ts · 102](../../../ArquitecturaBaseFront/src/features/whatsapp/hooks/useAssistantSuggestion.ts#L102), [useAssistantSuggestion.ts · 195](../../../ArquitecturaBaseFront/src/features/whatsapp/hooks/useAssistantSuggestion.ts#L195) y el uso en [ChatComposer.tsx · 201](../../../ArquitecturaBaseFront/src/features/whatsapp/components/ChatComposer.tsx#L201).

Se reprodujo con reloj simulado sobre el caso de [useAssistantSuggestion.test.tsx · 13](../../../ArquitecturaBaseFront/src/features/whatsapp/hooks/useAssistantSuggestion.test.tsx#L13). Tras los avisos de las líneas 25–38 se leyó `waitSeconds`, se avanzaron 31 segundos y luego cinco pasos de un segundo en bloques separados de `act`. La aserción de renders estables falló, de 5 a 10. El test existente protege las peticiones de red. Conservar la espera real antes de consultar y reutilizar [useCountdown.ts · 23](../../../ArquitecturaBaseFront/src/shared/hooks/useCountdown.ts#L23) o su patrón de vencimiento. Verificar segundo inicial, cero, pestaña suspendida, cambio de contacto y consulta explícita.

### Q03 · IA · media · esfuerzo mediano · una búsqueda por dueño durante la purga

[AiAssistantRetentionService.cs · 85](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantRetentionService.cs#L85) toma el lock de presupuesto y después los de actor y conversación. En la misma transacción, la línea 105 pasa los dueños a [AiAssistantRetentionPolicy.cs · 11](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantRetentionPolicy.cs#L11). El `Distinct` evita repetir dueño. Para 100 dueños distintos quedan hasta 100 consultas de cuenta. El límite es 100 en [AiAssistantLimits.cs · 36](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Configuration/AiAssistantLimits.cs#L36) y [AiAssistantOptions.cs · 33](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/AiAssistantOptions.cs#L33). [UserReader.cs · 81](../../src/ArquitecturaBase.Infrastructure/Persistence/Readers/UserReader.cs#L81) omite deliberadamente la caché local cuando hay transacción y termina en SQL en la línea 101.

La prueba [AiAssistantRetentionTests.cs · 75](../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/ArtificialIntelligence/AiAssistantRetentionTests.cs#L75) usa cuatro turnos de una misma conversación y cuenta la consulta de herramientas. Agregar casos con varios dueños y contar por separado las lecturas de usuarios. Resolver la existencia por lote con los mismos filtros actuales, preservando el trato de cuentas eliminadas, ausentes e inactivas, el orden de locks y las cancelaciones. Hay consultas relacionadas en [AiAssistantRepository.cs · 143](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Persistence/Repositories/AiAssistantRepository.cs#L143). El impacto en latencia requiere medición.

### Q04 · WhatsApp · media · esfuerzo mediano · lectura de documentos por archivo

[WhatsAppConversationalLoadFilePolicy.cs · 23](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppConversationalLoadFilePolicy.cs#L23) obtiene ids retenidos en lote, pero vuelve a buscar cada mensaje en la línea 27. También hay búsquedas individuales en 39 y 53. [WhatsAppReceivedDocumentReader.cs · 118](../../src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppReceivedDocumentReader.cs#L118) ejecuta una consulta por búsqueda, mientras que en 125 la comprobación de retención ya admite varios ids. Son caminos distintos. No sumar sus costos como si siempre se ejecutaran juntos.

Proyectar de una vez los datos necesarios para los mensajes de un contacto por paso, manteniendo el orden de entrada, el corte de retención y la comprobación del archivo real al leerlo. Medir con uno y con el máximo admitido. Incluir ids repetidos, mensajes ausentes y archivos vencidos. Las descargas y sus validaciones siguen siendo individuales.

### Q05 · Formularios · media · esfuerzo mediano · consultas repetidas en la vista previa

[FormCatalogOptionsPolicy.cs · 119](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormCatalogOptionsPolicy.cs#L119) recorre las preguntas con catálogo. En 125 pide la cabecera por pregunta y en 138, para catálogos manuales, las opciones. [FormCatalogReader.cs · 153](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormCatalogReader.cs#L153) y [FormCatalogReader.cs · 167](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormCatalogReader.cs#L167) llegan a persistencia. La muestra de 20 opciones en [FormCatalogOptionsPolicy.cs · 16](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormCatalogOptionsPolicy.cs#L16) limita la presentación, pero se repite la búsqueda de la cabecera cuando dos preguntas usan el mismo catálogo.

Medir con catálogos repetidos y diferentes. Primero compartir cabeceras por id dentro de la operación. Las opciones pueden diferir por filtros, agrupación, idioma, persona y presentación. No compartirlas usando sólo el id. Mantener el resultado actual para catálogos inactivos, grupos y listas de personas.

### Q06 · Soporte · media · esfuerzo chico · costo de unir dos historiales

Tras armar el diccionario de comentarios entrantes en [HelpdeskRequest.cs · 651](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L651), el ciclo vuelve a recorrer la lista de guardados con `Find` por cada entrada en 656. Si los mismos N comentarios ya estaban almacenados, esa búsqueda visita en conjunto N × (N + 1) / 2 posiciones. Con 1.000 son 500.500 comparaciones potenciales. Es una cuenta del algoritmo, sin medición de tiempo. Indexar una vez por id de Jira, preservando el seguimiento de EF y los avisos por alta, edición y eliminación. Resolver Q01 primero.

### Q07 · Bases externas y MCP · baja · esfuerzo chico · escape de búsquedas duplicado

[ExternalDatabaseReader.cs · 60](../../src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/Persistence/Readers/ExternalDatabaseReader.cs#L60) y [McpReader.cs · 40](../../src/ArquitecturaBase.Infrastructure/Modules/Mcp/Persistence/Readers/McpReader.cs#L40) repiten las sustituciones para barra inversa, porcentaje y guion bajo. [LikePatterns.cs · 11](../../src/ArquitecturaBase.Infrastructure/Persistence/Extensions/LikePatterns.cs#L11) y [LikePatterns.cs · 30](../../src/ArquitecturaBase.Infrastructure/Persistence/Extensions/LikePatterns.cs#L30) ya fijan el escape y el orden. Los dos lectores importan el espacio de nombres compartido. Conservar el recorte local, usar `LikePatterns.Contains` y `EscapeCharacter` y probar literales combinados en PostgreSQL. No se encontró una diferencia actual de resultados.

### Q08 · Formularios web · baja · esfuerzo chico · medición duplicada

[FormEntryForm.tsx · 58](../../../ArquitecturaBaseFront/src/features/business-forms/components/FormEntryForm.tsx#L58) y [useEntryColumns.ts · 10](../../../ArquitecturaBaseFront/src/features/business-forms/hooks/useEntryColumns.ts#L10) repiten los dos cortes de ancho, conversión a rem, desconexión de `ResizeObserver` y cálculo de columnas. [ResponseForm.tsx · 66](../../../ArquitecturaBaseFront/src/features/business-forms/components/ResponseForm.tsx#L66) ya usa el hook. Reutilizarlo en el formulario de carga. Verificar panel, página, cambio de tamaño y navegación por teclado. Comparar capturas antes y después.

### Q09 · Soporte web · baja · esfuerzo chico · mezcla repetida de mensajes

[JoinRequestDialog.tsx · 89](../../../ArquitecturaBaseFront/src/features/helpdesk/components/JoinRequestDialog.tsx#L89), [RequestConfirmation.tsx · 65](../../../ArquitecturaBaseFront/src/features/helpdesk/components/RequestConfirmation.tsx#L65) y [RequestReply.tsx · 59](../../../ArquitecturaBaseFront/src/features/helpdesk/components/RequestReply.tsx#L59) quitan el mismo id y agregan el mensaje al final. Extraer sólo esa combinación si se intervienen las tres rutas. Cada acción conserva sus permisos, invalidaciones y manejo de estado incierto. El indicador `canConfirm` cambia específicamente al confirmar. Probar mensaje repetido, una respuesta ajena y un borrador con error de red.

### Q10 · Datos y tareas programadas · media · esfuerzo chico · portabilidad del SQL

En [20261214150721_AddScheduledJobPolicies.cs · 20](../../src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261214150721_AddScheduledJobPolicies.cs#L20) hay un literal SQL multilínea. En la copia Windows con `core.autocrlf=true`, Git informa `i/lf w/crlf` y el control falla con `AddScheduledJobPolicies:SqlOperation:Sql`. El árbol local indicaba `w/mixed`. [MigrationSqlPortabilityTests.cs · 41](../../tests/ArquitecturaBase.ArchitectureTests/MigrationSqlPortabilityTests.cs#L41) inspecciona las operaciones compiladas y la línea 87 rechaza retornos de carro. No se deduce un fallo de ejecución de PostgreSQL.

El fallo desapareció al compilar la misma revisión con LF. Normalizar la cadena de forma acotada siguiendo la convención de las demás migraciones, conservando el contenido SQL y la versión histórica. Evitar un cambio de formato global y cualquier cambio de datos.

### Q11 · Código sin referencias directas · baja · esfuerzo chico por grupo

La búsqueda de nombres completos incluyó fuentes, pruebas, herramientas y documentación textual exportada. Estos son candidatos para verificar, no una orden de borrado.

| Área | Evidencia | Acción propuesta |
| --- | --- | --- |
| Identidad | [ApplicationUserMapper.cs · 8](../../src/ArquitecturaBase.Infrastructure/Identity/ApplicationUserMapper.cs#L8) | Revisar el envoltorio estático `ToAccountOrNull`. El repositorio usa `ToAccount`. |
| Configuración | [SystemSettings.cs · 138](../../src/ArquitecturaBase.Domain/Settings/SystemSettings.cs#L138) | `SetDefaultTimeZoneId` no tiene llamadas directas. La edición conjunta asigna la zona en 202. Confirmar consumidores externos del tipo público. |
| WhatsApp | [WhatsAppSpreadsheetPreparationPolicy.cs · 37](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppSpreadsheetPreparationPolicy.cs#L37) | `CanDownloadAsync` delega en `AccessAsync`, que ya consume el despacho. Preservar la validación real. |
| Formularios | [FormPdfSecurity.cs · 27](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Documents/FormPdfSecurity.cs#L27) | `IsEncrypted` sólo envuelve `LastEncrypt`. El método que abre el PDF sigue usando esa búsqueda. Mantener las pruebas de PDF protegido. |
| Formularios web | [useResponseQueries.ts · 207](../../../ArquitecturaBaseFront/src/features/business-forms/hooks/useResponseQueries.ts#L207) | `useResponseCount` conserva una consulta y tratamiento de 429 sin importador identificado. Retirar sólo si el grafo y las escenas lo confirman. |
| Perfil | [whatsappChat.ts · 19](../../../ArquitecturaBaseFront/src/features/profile/api/whatsappChat.ts#L19) | `whatsAppChatQueryKeyRoot` repite el prefijo de la clave de la línea 22. Usar una sola definición conservando el id del usuario. |
| Soporte web | [screenRecording.ts · 219](../../../ArquitecturaBaseFront/src/shared/lib/screenRecording.ts#L219) | `setScreenRecordingPreview` cambia el estado global y está comentado como herramienta visual. No se encontró una escena que lo use. Revisar también los ensayos externos antes de quitarlo. |

**Descartes.** Las referencias de tests a `IsPdfDue`, `StateAt`, `ChangeType`, `SetDefaultPageSize`, `fetchRoles` y `exactCalculation` impiden clasificarlos como inexistentes. [ExternalDatabaseConnection.cs · 105](../../src/ArquitecturaBase.Domain/Modules/ExternalDatabases/ExternalDatabaseConnection.cs#L105) implementa una regla documentada para lecturas de bases externas. Las acciones MVC, el registro por reflexión, extensiones y contratos públicos requieren otra evidencia. El grafo del front dejó dos archivos fuera de las entradas de producción. [testData.ts · 45](../../../ArquitecturaBaseFront/src/features/users/testData.ts#L45) ofrece datos de pruebas de usuarios y [TableSectionToggle.tsx · 5](../../../ArquitecturaBaseFront/src/shared/ui/TableSectionToggle.tsx#L5) pertenece al [estándar visual](../../../ArquitecturaBaseFront/docs/guides/estandar-visual.md). Conservar ambos hasta revisar sus usos específicos.

### Q12 · Complejidad y legibilidad · baja · esfuerzo mediano por recorrido

No usar el tamaño como métrica de aceptación. Estos son lugares donde una modificación concreta cruza responsabilidades y conviene aislar una operación con una prueba. Mantener juntos los invariantes del agregado y las decisiones de cada pantalla.

| Área | Qué coincide en la misma pieza | Primer corte de bajo riesgo |
| --- | --- | --- |
| Soporte | [HelpdeskRequest.cs · 225](../../src/ArquitecturaBase.Domain/Modules/Helpdesk/HelpdeskRequest.cs#L225), 436, 509, 636, 819 y 912 reúnen creación, reservas, clasificación, sincronización, confirmación y reconocimiento de adjuntos en 1.147 líneas. | Empezar por la unión de comentarios de Q06. Caracterizar altas, ediciones y bajas antes de separar una política. |
| WhatsApp | [WhatsAppConversationalLoadTurnPolicy.cs · 52](../../src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppConversationalLoadTurnPolicy.cs#L52), 167, 238 y 314 separan ramas de turnos, archivo y respuesta en 861 líneas. | Reutilizar los datos de Q04 dentro de un paso. No prolongar su vida entre transacciones. |
| IA web | La función de [AiAssistantPage.tsx · 167](../../../ArquitecturaBaseFront/src/features/artificial-intelligence/pages/AiAssistantPage.tsx#L167) ocupa 700 líneas. En 436–465 conviven quitar archivo, enviar medio y enviar pregunta. | Separar la transición del adjunto con cancelación, cambio de conversación y resultados tardíos. |
| Verificación, usuarios y roles | [VerifyDestinationDialog.tsx · 132](../../../ArquitecturaBaseFront/src/shared/ui/VerifyDestinationDialog.tsx#L132), [UserEditDialog.tsx · 164](../../../ArquitecturaBaseFront/src/features/users/components/UserEditDialog.tsx#L164) y [RoleEditorPage.tsx · 219](../../../ArquitecturaBaseFront/src/features/roles/pages/RoleEditorPage.tsx#L219) tienen funciones de 528, 505 y 395 líneas. | Aislar por editor la comparación de revisiones y la conservación de borradores. Evitar un editor genérico. |
| Formularios | [FormEditorPage.tsx · 125](../../../ArquitecturaBaseFront/src/features/business-forms/pages/FormEditorPage.tsx#L125) concentra 471 líneas y 57 líneas del archivo exceden 200 caracteres. El salto al error de publicación se decide en 388–392. | Separar navegación y foco del guardado. Reformatear sólo el bloque intervenido. |
| Navegación y soporte | [Sidebar.tsx · 469](../../../ArquitecturaBaseFront/src/layouts/components/Sidebar.tsx#L469) contiene 441 líneas de composición y estado de ramas. [NewRequestPage.tsx · 103](../../../ArquitecturaBaseFront/src/features/helpdesk/pages/NewRequestPage.tsx#L103) contiene 385 de edición y envío. | Si cambian, probar expansión, foco, permisos y salida con borrador antes de mover lógica. |

### Q13 · Sondeo de pantallas · media · esfuerzo grande ya previsto

El [ADR 0043](../decisions/0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md) y [noPollingQueries.test.ts · 13](../../../ArquitecturaBaseFront/src/test/architecture/noPollingQueries.test.ts#L13) registran 11 archivos en transición. En LV2 están la página y el panel de Soporte. En LV3 están conversación, dictado y documento de IA, propuestas y documentos recibidos de Formularios, y las pruebas del agente de WhatsApp. En LV4 están el robot de ARCA, el flujo de respuestas y la publicación de Formularios.

Ejemplos activos en [HelpdeskPage.tsx · 141](../../../ArquitecturaBaseFront/src/features/helpdesk/pages/HelpdeskPage.tsx#L141), [RequestPanel.tsx · 88](../../../ArquitecturaBaseFront/src/features/helpdesk/components/RequestPanel.tsx#L88), [useAssistantConversation.ts · 40](../../../ArquitecturaBaseFront/src/features/artificial-intelligence/hooks/useAssistantConversation.ts#L40), [useDocumentFormProposal.ts · 79](../../../ArquitecturaBaseFront/src/features/business-forms/hooks/useDocumentFormProposal.ts#L79), [useResponseWorkflow.ts · 19](../../../ArquitecturaBaseFront/src/features/business-forms/hooks/useResponseWorkflow.ts#L19) y [robot.ts · 60](../../../ArquitecturaBaseFront/src/features/arca/connection/robot.ts#L60). Son rutas condicionadas por estado. Once excepciones no equivalen a once solicitudes permanentes por pestaña. Continuar el trabajo existente de avisos y reconciliación, quitando cada excepción al migrarla. Los relojes de presentación de Q02 y la reconexión del transporte tienen finalidades diferentes.

### Q14 · ARCA · baja · esfuerzo chico · selección de lotes empatados

[ArcaVoucherReader.cs · 32](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Persistence/Readers/Invoicing/ArcaVoucherReader.cs#L32) ordena los grupos sólo por el mínimo y recorta con `Take`. La consulta de PDF, en 40–46, ordena sólo por el próximo intento. [ArcaVoucherProcessor.cs · 46](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaVoucherProcessor.cs#L46) y 72 procesan lotes con esos resultados. Si varios empatan en el límite del lote, el subconjunto puede variar. No hay evidencia de doble emisión por esta causa. Desempatar con la clave completa del grupo y con el id del comprobante para PDF. Probar más candidatos empatados que el tamaño de lote y respetar la exclusión de secuencias ocupadas.

## Recorridos y límites por área

| Área | Comprobación y criterio de limpieza |
| --- | --- |
| API, AppHost y ServiceDefaults | [Program.cs · 135](../../src/ArquitecturaBase.Api/Program.cs#L135) ubica las páginas de estado antes de autenticación y autorización en 147 y 153. [AppHost.cs · 18](../../src/ArquitecturaBase.AppHost/AppHost.cs#L18) ordena recursos y [Extensions.cs · 19](../../src/ArquitecturaBase.ServiceDefaults/Extensions.cs#L19) define salud y vida. [CachedHealthCheckService.cs · 14](../../src/ArquitecturaBase.ServiceDefaults/CachedHealthCheckService.cs#L14) fija una ventana de 2 segundos. Revalidar el arranque al integrar el nuevo transporte. |
| Persistencia y caché | La única llamada directa encontrada a `SaveChangesAsync` en las fuentes barridas está en [UnitOfWork.cs · 73](../../src/ArquitecturaBase.Infrastructure/Persistence/UnitOfWork.cs#L73), antes del commit en 82. [RedisCache.cs · 315](../../src/ArquitecturaBase.Infrastructure/Caching/RedisCache.cs#L315) ejecuta invalidación. Estos controles no demuestran que todos los caminos que escriben abran una transacción. Q03 y Q10 tienen pruebas concretas. |
| Identidad, sesión, perfil y usuarios | [LoginCode.cs · 140](../../src/ArquitecturaBase.Domain/Authentication/LoginCode.cs#L140) controla vigencia, consumo e intentos. [authConfig.ts · 16](../../../ArquitecturaBaseFront/src/auth/authConfig.ts#L16) distingue almacenamiento del usuario en memoria y estado de retorno. [LoginCodePage.tsx · 63](../../../ArquitecturaBaseFront/src/features/auth/pages/LoginCodePage.tsx#L63) usa la cuenta regresiva común. [UserAdministrationService.cs · 207](../../src/ArquitecturaBase.Application/Services/Users/UserAdministrationService.cs#L207) bloquea y compara revisión. [ProfilePage.tsx · 64](../../../ArquitecturaBaseFront/src/features/profile/pages/ProfilePage.tsx#L64) trata el conflicto y [LoginMethodsCard.tsx · 89](../../../ArquitecturaBaseFront/src/features/profile/components/LoginMethodsCard.tsx#L89) invalida el usuario. Q11 y Q12. |
| Roles | [RoleService.cs · 37](../../src/ArquitecturaBase.Application/Services/Roles/RoleService.cs#L37) sirve la lista completa. [RoleReader.cs · 113](../../src/ArquitecturaBase.Infrastructure/Persistence/Readers/RoleReader.cs#L113) mantiene una lista paginada aparte. [RolesPage.tsx · 141](../../../ArquitecturaBaseFront/src/features/roles/pages/RolesPage.tsx#L141) y [UsersPage.tsx · 155](../../../ArquitecturaBaseFront/src/features/users/pages/UsersPage.tsx#L155) usan la tabla común. Compartir ese JSX adicional aportaría poco. Medir el uso de la lista completa y confirmar clientes antes de retirar un contrato. |
| Configuración, trabajos y apariencia | [SystemSettingsService.cs · 68](../../src/ArquitecturaBase.Application/Services/Settings/SystemSettingsService.cs#L68) toma lock, controla revisión en 75 e invalida tras éxito en 104. [SystemSettings.cs · 94](../../src/ArquitecturaBase.Domain/Settings/SystemSettings.cs#L94) evita cambios idénticos de trabajos, pero la edición general incrementa en 205 y [SettingsPage.tsx · 83](../../../ArquitecturaBaseFront/src/features/settings/pages/SettingsPage.tsx#L83) asume ese incremento. El [contrato del área](../features/administracion.md#L103) define una revisión por escritura. No cambiar una parte de forma aislada. Q10 y Q11. |
| Correo, colas y notificaciones | [DeliveryRepository.cs · 13](../../src/ArquitecturaBase.Infrastructure/Persistence/Repositories/DeliveryRepository.cs#L13) desempata con id y acota la purga en 23. [LiveNoticeHub.cs · 526](../../src/ArquitecturaBase.Infrastructure/LiveNotices/LiveNoticeHub.cs#L526) colapsa una cola saturada en resincronización. [liveNotices.ts · 94](../../../ArquitecturaBaseFront/src/shared/api/liveNotices.ts#L94) mantiene la reconciliación en el cliente. Repetir la revisión de entrega, recuperación e inactividad sobre el transporte integrado. |
| Archivos | [FileContentProcessor.cs · 16](../../src/ArquitecturaBase.Infrastructure/Files/FileContentProcessor.cs#L16) comprueba tamaño y en 35 verifica la huella. [AzureBlobFileStore.cs · 89](../../src/ArquitecturaBase.Infrastructure/Files/AzureBlobFileStore.cs#L89) limita la cabecera leída. Mantener la validación del contenido y del archivo almacenado en Q04. No se accedió a almacenamiento real. |
| ARCA | [ArcaRegistryQuota.cs · 14](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryQuota.cs#L14) guarda cupos por host, conducta expresamente documentada allí. [RobotZone.tsx · 71](../../../ArquitecturaBaseFront/src/features/arca/connection/RobotZone.tsx#L71) invalida el estado. Si hay varias réplicas, verificar el presupuesto agregado antes de considerar una cuota distribuida. Q13 y Q14. |
| IA y Consumo | [AiAssistantExecutionService.cs · 27](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantExecutionService.cs#L27) diferencia preparación, proveedor y avance. [LlmHttpTransport.cs · 59](../../src/ArquitecturaBase.Infrastructure/Modules/ArtificialIntelligence/Providers/LlmHttpTransport.cs#L59) distingue resultados inciertos. [UsagePage.tsx · 43](../../../ArquitecturaBaseFront/src/features/usage/pages/UsagePage.tsx#L43) separa permisos y consultas, [AiPriceDialog.tsx · 80](../../../ArquitecturaBaseFront/src/features/usage/components/AiPriceDialog.tsx#L80) invalida los meses después de guardar. Q03, Q12 y Q13. |
| Formularios | Revisión de catálogos, carga, editor, PDF, ajustes y estados de publicación. [FormSettingsPage.tsx · 100](../../../ArquitecturaBaseFront/src/features/business-forms/pages/FormSettingsPage.tsx#L100) usa la revisión recibida. Preservar el alcance de [etapas de formularios](../plans/formularios/README.md). Q05, Q08 y Q11–Q13. |
| Bases externas | [SqlClientExternalDatabaseConnector.cs · 142](../../src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/Sql/SqlClientExternalDatabaseConnector.cs#L142) limita el comando y el plazo. [ExternalDatabaseDialog.tsx · 151](../../../ArquitecturaBaseFront/src/features/external-databases/components/ExternalDatabaseDialog.tsx#L151) distingue el cambio de destino, en 286 relee el conflicto. Q07. No se abrió ningún túnel. |
| MCP | [StreamableHttpMcpClient.cs · 33](../../src/ArquitecturaBase.Infrastructure/Modules/Mcp/Transport/StreamableHttpMcpClient.cs#L33) recibe plazo de sesión. [McpConnectionDialog.tsx · 76](../../../ArquitecturaBaseFront/src/features/mcp/components/McpConnectionDialog.tsx#L76) vuelve a leer el estado y 126 usa la revisión. Mantener el tratamiento propio de credenciales al eliminar el escape repetido de Q07. |
| Soporte | Cruce de sincronización, respuesta con marcador, comentarios, detalle y edición. Q01, Q06, Q09 y Q11–Q13. |
| WhatsApp | [WhatsAppChatReader.cs · 29](../../src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppChatReader.cs#L29) usa orden compuesto y en 33 pide un elemento de más. Verificar los lotes de archivos sin perder el filtro de contacto. Q02, Q04 y Q11–Q13. |
| Front común, Inicio y errores | [DashboardPage.tsx · 4](../../../ArquitecturaBaseFront/src/features/home/pages/DashboardPage.tsx#L4) compone el aviso de recuperación y [NotFoundPage.tsx · 13](../../../ArquitecturaBaseFront/src/features/errors/pages/NotFoundPage.tsx#L13) ofrece salida localizada a Inicio. [queryClient.ts · 10](../../../ArquitecturaBaseFront/src/shared/api/queryClient.ts#L10) centraliza el aviso de consulta. Conservar distinción entre errores locales y comunes. Q12 para navegación y diálogos. |

## Inventario medido

**2.707 archivos C# y 682 TS/TSX** suman 217.683 líneas físicas, incluidos blancos y comentarios. Los proyectos de prueba del back aportan 1.902 archivos C# y 277.752 líneas. En el front hay 747 archivos y 105.400 líneas de pruebas, utilidades y escenas. Estos conteos miden superficie, sin estimar cobertura. El back tiene 75 archivos con sufijo `Controller.cs`.

| Área | Archivos | Líneas | Archivos de prueba asociados por ruta | ≥500 líneas | Archivo más largo |
| --- | ---: | ---: | ---: | ---: | --- |
| Back · Api | 66 | 3.106 | — | 0 | Program.cs (182) |
| Back · AppHost | 1 | 68 | — | 0 | AppHost.cs (68) |
| Back · Application | 329 | 12.228 | — | 0 | UserContactLinker.cs (322) |
| Back · Arca | 269 | 11.457 | 89 | 0 | PlaywrightArcaDelegationRobot.cs (366) |
| Back · ArtificialIntelligence | 259 | 12.602 | 199 | 0 | AiAssistantExecutionService.cs (399) |
| Back · BusinessForms | 782 | 48.695 | 671 | 2 | SkiaFormPdfRenderer.cs (584) |
| Back · Domain | 55 | 2.853 | — | 0 | LoginCode.cs (259) |
| Back · ExternalDatabases | 41 | 1.578 | 12 | 0 | SqlClientExternalDatabaseConnector.cs (244) |
| Back · Helpdesk | 165 | 10.409 | 68 | 2 | HelpdeskRequest.cs (1.147) |
| Back · Infrastructure | 140 | 9.810 | — | 1 | LiveNoticeHub.cs (659) |
| Back · Mcp | 37 | 2.318 | 6 | 0 | StreamableHttpMcpClient.cs (355) |
| Back · ServiceDefaults | 2 | 187 | — | 0 | Extensions.cs (129) |
| Back · WhatsApp | 561 | 37.807 | 471 | 6 | WhatsAppConversationalLoadTurnPolicy.cs (861) |
| Front · app | 13 | 669 | 4 | 0 | routes.tsx (239) |
| Front · arca | 23 | 1.692 | 9 | 0 | SetupZones.tsx (255) |
| Front · artificial-intelligence | 32 | 3.763 | 15 | 1 | AiAssistantPage.tsx (866) |
| Front · auth | 28 | 1.846 | 15 | 0 | LoginCodePage.tsx (266) |
| Front · business-forms | 267 | 26.392 | 302 | 2 | FormEditorPage.tsx (595) |
| Front · errors | 1 | 21 | 1 | 0 | NotFoundPage.tsx (21) |
| Front · external-databases | 8 | 971 | 2 | 0 | ExternalDatabaseDialog.tsx (375) |
| Front · helpdesk | 14 | 2.885 | 17 | 0 | NewRequestPage.tsx (487) |
| Front · home | 1 | 11 | 1 | 0 | DashboardPage.tsx (11) |
| Front · layouts | 14 | 1.942 | 10 | 1 | Sidebar.tsx (949) |
| Front · mcp | 9 | 1.167 | 2 | 0 | McpToolDialog.tsx (246) |
| Front · profile | 8 | 1.053 | 4 | 0 | ProfilePage.tsx (361) |
| Front · roles | 7 | 1.268 | 4 | 1 | RoleEditorPage.tsx (625) |
| Front · root | 3 | 25 | 1 | 0 | main.tsx (14) |
| Front · settings | 9 | 1.119 | 3 | 0 | AppearancePage.tsx (308) |
| Front · shared | 154 | 11.003 | 93 | 3 | VerifyDestinationDialog.tsx (659) |
| Front · usage | 11 | 788 | 3 | 0 | AiPriceDialog.tsx (179) |
| Front · users | 12 | 2.552 | 6 | 1 | UserEditDialog.tsx (668) |
| Front · whatsapp | 68 | 5.398 | 70 | 0 | assistantAgentDraft.ts (354) |

El núcleo del back se atribuye por proyecto y los módulos por carpeta `Modules`. El guion evita asignar a una capa los 386 archivos de pruebas transversales o del núcleo. En el front se agrupan `src/auth` y `features/auth`. Los archivos en `src/test`, los tests en la raíz o en locales y los dobles externos a cada feature no se redistribuyen. Se excluyeron 363 archivos C# de migraciones del conteo de producto, aunque se probaron reglas de portabilidad. Se excluyeron arneses independientes, dependencias instaladas y laboratorio de diseño. `index.css` (754 líneas), traducciones y manifiestos no engrosan los números de TypeScript.

### Reglas usadas para interpretar las cifras

1. Grafo construido con el parser local de TypeScript sobre los 682 archivos. Desde `main.tsx` y `silent-renew.ts` se alcanzaron 680 con 4.488 aristas locales en el grafo total, sin importaciones literales directas entre features distintas. Incluye imports de tipos y dinámicos literales. Se excluyen CSS, módulos externos y destino de mocks de `users/testData.ts`. Se detectaron 97 funciones de 100 líneas o más, incluidas funciones anidadas. Esta señal orienta la lectura.
2. Se buscaron ventanas iguales de 12 líneas recortadas de al menos cuatro caracteres, excluyendo vacías, comentarios de línea, imports y cabeceras. De 52 pares de archivos, 46 involucran clases de arranque. Conviene repetir ese recuento una vez integrada la mensajería. No fusionar DTO de respuesta y proyección de ARCA, interceptores de módulos independientes ni editores sólo porque se parezcan.
3. Las 69 versiones centrales de NuGet tenían referencia de proyecto o props. Las 26 dependencias directas de ejecución del front tenían al menos una referencia textual. El hallazgo no mide tamaño del paquete, vulnerabilidades ni uso efectivo en cada ruta.
4. Coincidieron conjuntos de claves y marcadores simples en 30 pares de recursos .NET (1.404 claves base) y 22 pares JSON es/en (5.217 hojas base). No se evaluó la calidad de la traducción de cada frase. No aparecieron lecturas directas de `DateTime.Now` o `DateTime.UtcNow` ni supresiones `@ts-ignore` o `@ts-expect-error` en el barrido de producto.
5. Los 287 usos textuales de `ToListAsync` o `ToArrayAsync` y las coincidencias de `ILike` fueron puntos de partida. Un método de materialización no implica por sí mismo una lectura sin límite. No proponer índices de búsqueda sin planes de ejecución y volumen representativo.

### Anexo de Q11 · exportaciones de tipos

34 nombres de tipo con una única aparición en la búsqueda léxica del front. Los números entre paréntesis indican la línea.

| Área | Archivo | Tipos candidatos |
| --- | --- | --- |
| artificial-intelligence | [assistant.ts](../../../ArquitecturaBaseFront/src/features/artificial-intelligence/api/assistant.ts#L192) | `AssistantAudioStatus` (192), `AssistantDocumentStatus` (193), `ContentAccess` (185) |
| business-forms | [assistantProposals.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/assistantProposals.ts#L10) | `ProposalCatalog` (10), `ProposalDraft` (9) |
| business-forms | [catalogResponse.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/catalogResponse.ts#L149) | `CatalogListItem` (149), `CatalogLookup` (143), `CatalogPage` (170) |
| business-forms | [dashboard.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/dashboard.ts#L67) | `FormDashboardDistribution` (67) |
| business-forms | [folders.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/folders.ts#L48) | `FolderForms` (48), `FormMenuSection` (61), `ItemFolders` (41) |
| business-forms | [receivedDocuments.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/receivedDocuments.ts#L144) | `ReceivedDocumentCounts` (144), `ReceivedDocumentExtraction` (150), `ReceivedDocumentFacets` (143), `ReceivedDocumentMenuCounts` (145), `ReceivedDocumentOption` (152), `ReceivedDocumentOptionPage` (153), `ReceivedDocumentState` (17), `ReceivedDocumentTopic` (154) |
| business-forms | [response.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/response.ts#L193) | `FormRecovery` (193) |
| business-forms | [rules.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/rules.ts#L29) | `FormRuleOptions` (29) |
| business-forms | [suggestions.ts](../../../ArquitecturaBaseFront/src/features/business-forms/api/suggestions.ts#L22) | `FormSuggestionOptions` (22) |
| helpdesk | [helpdesk.ts](../../../ArquitecturaBaseFront/src/features/helpdesk/api/helpdesk.ts#L139) | `HelpdeskMessageKind` (139), `HelpdeskRequestOrigin` (138) |
| whatsapp | [assistant.ts](../../../ArquitecturaBaseFront/src/features/whatsapp/api/assistant.ts#L16) | `AssistantField` (16), `AssistantRequestState` (19), `AssistantTextProposal` (29) |
| whatsapp | [assistantAgent.ts](../../../ArquitecturaBaseFront/src/features/whatsapp/api/assistantAgent.ts#L52) | `AgentAvailability` (52), `AgentButton` (43) |
| whatsapp | [chat.ts](../../../ArquitecturaBaseFront/src/features/whatsapp/api/chat.ts#L48) | `ReceivedDocumentWhy` (48) |
| whatsapp | [formReplies.ts](../../../ArquitecturaBaseFront/src/features/whatsapp/api/formReplies.ts#L20) | `FormReplyFile` (20), `FormReplyItemValue` (80) |
| whatsapp | [useAssistantAgentEditor.ts](../../../ArquitecturaBaseFront/src/features/whatsapp/hooks/useAssistantAgentEditor.ts#L177) | `AssistantAgentEditor` (177) |

Validar importaciones por alias, reexportaciones, consumidores externos y referencias de contrato antes de retirar una exportación. Mantener intactos los esquemas de validación en ejecución. Al cambiar uno de estos archivos, volver a correr TypeScript y los tests de contrato relacionados.


## Anexo de arquitectura · alcance de los 30 criterios

Lectura de apoyo para decidir qué limpiar y qué medir. La primera columna de evidencia describe casos acotados del código de hoy. Las otras dos son verificaciones propuestas para otras condiciones de operación. No se ejecutaron ensayos multihost, de capacidad o de restauración. Los identificadores remiten a la evidencia anterior.

| Criterio | Evidencia actual o reserva | Verificar con varias copias | Verificar a gran escala |
| --- | --- | --- | --- |
| 1. Estado por pedido | Perfil incluye al usuario en la clave y la sesión usa memoria del navegador. El cupo de ARCA es local al proceso. | Cambio de usuario, host y pestaña. | Memoria tras rotación de operadores. |
| 2. Edición simultánea | Usuarios y Configuración comparan revisión tomando un lock. La edición web contempla conservar el borrador. | Dos escrituras simultáneas desde hosts distintos. | Tiempo de espera por recurso caliente. |
| 3. Idempotencia | Q01 puede confundir una búsqueda incompleta y ausencia. | Recuperar una respuesta tras caída de la copia que la envió. | Reintentos de varios tickets con historial largo. |
| 4. Orden | WhatsApp desempata el historial por id. Q14 identifica empates en lotes internos de ARCA. | Reservas en paralelo sobre la misma secuencia. | Distribución de espera por secuencia. |
| 5. Atomicidad | [UnitOfWork.cs · 82](../../src/ArquitecturaBase.Infrastructure/Persistence/UnitOfWork.cs#L82) confirma la transacción. [ArcaVoucherProcessor.cs · 139](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaVoucherProcessor.cs#L139) reserva antes de la llamada. | Interrupción entre reserva y confirmación. | Duración de los locks en Q03. |
| 6. Pertenencia | Q04 exige contacto e id de mensaje. [PermissionAuthorizationTests.cs · 35](../../tests/ArquitecturaBase.ArchitectureTests/PermissionAuthorizationTests.cs#L35) verifica la convención de permisos, con alcance distinto a la propiedad del dato. | Cambio de permisos durante un trabajo. | Aislamiento de buffers y claves entre usuarios. |
| 7. Estado local | [ArcaRegistryQuota.cs · 14](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryQuota.cs#L14) es por host y [LiveNoticeHub.cs · 526](../../src/ArquitecturaBase.Infrastructure/LiveNotices/LiveNoticeHub.cs#L526) colapsa el buffer en memoria. | Presupuesto efectivo y resincronización tras cambio de host. | Memoria por conexión y por operador. |
| 8. Trabajos | [AiAssistantDispatchService.cs · 49](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantDispatchService.cs#L49) reserva y la línea 138 completa el trabajo. El transporte está cambiando en el checkout. | Vencimiento de reserva y recuperación tras caída. | Antigüedad máxima de trabajos pendientes. |
| 9. Arranque y apagado | AppHost espera base y caché. Salud y vida usan rutas diferenciadas. | Cierre con trabajo en curso y conexión reconectada. | Ráfagas de salud frente a la ventana de dos segundos. |
| 10. Despliegue | [MigrationCoexistenceTests.cs · 30](../../tests/ArquitecturaBase.ArchitectureTests/MigrationCoexistenceTests.cs#L30) recorre operaciones. Q10 documenta un problema distinto de portabilidad. | Aplicar migración con la versión anterior atendiendo. | Duración y bloqueos durante la migración. |
| 11. Consultas | Q03, Q04 y Q05 identifican lecturas dentro de bucles. | Contar comandos con trabajos competidores. | Comparar el máximo admitido con un solo elemento. |
| 12. Paginado y exportación | La bandeja de WhatsApp usa límite más uno. El detalle de Soporte materializa el hilo completo. No se midieron exportaciones. | Estabilidad ante altas entre páginas. | Memoria de detalle, XLSX y PDF. |
| 13. Búsquedas | Q07 duplica escape literal. [FormCatalogReader.cs · 106](../../src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormCatalogReader.cs#L106) permite búsqueda parcial. | Mantener semántica con diferente cultura del proceso. | Ver planes de SQL con volumen real antes de sugerir índices. |
| 14. Caché | [RedisCache.cs · 291](../../src/ArquitecturaBase.Infrastructure/Caching/RedisCache.cs#L291) contempla errores y [SystemSettingsService.cs · 104](../../src/ArquitecturaBase.Application/Services/Settings/SystemSettingsService.cs#L104) invalida tras éxito. | Lectura de otra réplica inmediatamente después del cambio. | Fallo de Redis y concurrencia sobre la misma clave. |
| 15. Trabajo pesado | Preparación y avance de IA están separados. La generación de PDF tiene selección de pendientes en Q14. | Recuperar lo pendiente si el host termina. | Latencia de cola y memoria por adjunto. |
| 16. Serialización | Q03 realiza lecturas individuales dentro de locks. | Medir espera de operaciones concurrentes. | Comparar picos con purga activa e inactiva. |
| 17. Plazos | MCP y SQL tienen plazos. [AzureBlobFileStore.cs · 29](../../src/ArquitecturaBase.Infrastructure/Files/AzureBlobFileStore.cs#L29) limita reintentos. | Costo de reintentos acumulados entre hosts. | Simular respuestas lentas y errores repetidos. |
| 18. Resultado incierto | Q01, contraste con la reconciliación de [ArcaVoucherProcessor.cs · 149](../../src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaVoucherProcessor.cs#L149) y los errores del proveedor de IA. | Retomar con la confirmación perdida. | Pendientes que exigen reconciliación manual. |
| 19. Degradación | [WhatsAppUsageZone.tsx · 34](../../../ArquitecturaBaseFront/src/features/usage/components/WhatsAppUsageZone.tsx#L34) distingue una falla de Meta. [UsagePage.tsx · 43](../../../ArquitecturaBaseFront/src/features/usage/pages/UsagePage.tsx#L43) consulta IA aparte. | Falla parcial sin perder la otra sección. | Control de reintentos y avisos en varias pestañas. |
| 20. Límites y costos | [AiAssistantLimits.cs · 33](../../src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Configuration/AiAssistantLimits.cs#L33) distingue cuotas de actor e instalación. ARCA limita por host. | Presupuesto total frente al número de réplicas. | Costos con audio y documentos grandes. |
| 21. Acceso | [LoginCode.cs · 201](../../src/ArquitecturaBase.Domain/Authentication/LoginCode.cs#L201) registra consumo y 225 verifica uso previo. [RolesController.cs · 33](../../src/ArquitecturaBase.Api/Controllers/RolesController.cs#L33) pide permiso. | Consumo simultáneo y revocación con sesión activa. | Volumen de autenticación y bloqueo legítimo. |
| 22. Validación | Archivos verifican tamaño, huella y dimensiones. Bases externas separa la identidad del destino. | Consistencia de límites entre hosts. | Memoria al procesar varios archivos dentro del tope. |
| 23. Datos sensibles | El usuario de OIDC usa memoria y la edición de Bases externas inicia la contraseña vacía en [ExternalDatabaseDialog.tsx · 56](../../../ArquitecturaBaseFront/src/features/external-databases/components/ExternalDatabaseDialog.tsx#L56). | Compartición y rotación de claves sin perder datos. | Revisar trazas de fallos con datos sintéticos. |
| 24. Integridad | [HelpdeskSupportCommentConfiguration.cs · 18](../../src/ArquitecturaBase.Infrastructure/Modules/Helpdesk/Persistence/Configurations/HelpdeskSupportCommentConfiguration.cs#L18) impone unicidad por pedido y comentario. Q01 muestra el límite de esa garantía. | Dos sincronizaciones sobre el mismo pedido. | Costo del índice en escrituras y borrados. |
| 25. Privacidad y respaldo | Q03 y Q04 cubren retención. No hay evidencia de restauración en esta revisión. | Consistencia de purga y almacenamiento. | Ensayo de copia y recuperación en entorno aislado. |
| 26. Idioma | Paridad de claves y marcadores en el inventario. | Idioma efectivo en trabajos delegados. | Revisar mensajes y documentos representativos. |
| 27. Fechas y números | [DisplayNumbers.cs · 14](../../src/ArquitecturaBase.Application/Common/Formatting/DisplayNumbers.cs#L14) y [numberFormat.ts · 12](../../../ArquitecturaBaseFront/src/shared/lib/numberFormat.ts#L12) comparten regiones. Q02 afecta duración visible. | Relojes y zona asignada a la operación. | Límites diarios y cambios de fecha. |
| 28. Errores | Q02 ilustra un 429. Los editores contemplan conflictos. El cliente común permite dueño local del aviso. | Conflicto entre dos editores. | Evitar ráfagas de avisos repetidos. |
| 29. Observabilidad | [OperationLoggingTests.cs · 31](../../tests/ArquitecturaBase.ArchitectureTests/OperationLoggingTests.cs#L31) contrasta los emisores de mensajes de operación. No acredita una traza completa entre procesos. | Correlacionar petición, trabajo y proveedor simulado. | Volumen y costo de trazas y métricas. |
| 30. Separabilidad | [ModuleBoundaryTests.cs · 39](../../tests/ArquitecturaBase.ArchitectureTests/ModuleBoundaryTests.cs#L39) examina nombres de módulos y el grafo TS no encontró imports directos cruzados. | Validar activación uniforme por instalación. | Medir transacciones compartidas antes de separar servicios. |

## Nota separada sobre el trabajo local de mensajería

Lectura puntual del árbol en curso del 16/12/2026, fuera de los conteos y los resultados sobre el commit. Los identificadores siguientes son prefijos de `git hash-object` para reconocer el contenido aunque siga cambiando.

- `src/ArquitecturaBase.Infrastructure/Persistence/UnitOfWork.cs` (f5c5ab9243, líneas 73 y 82–83) captura cambios de calendario y guarda el aviso dentro de la transacción antes del commit.
- `src/ArquitecturaBase.Infrastructure/Messaging/RabbitDelivery.cs` (d0936c5f11, líneas 47, 65 y 79) en el camino con cuerpo ejecuta el handler y termina el recibo antes de confirmar la entrega. Queda por verificar caída entre esos pasos, redelivery, reconexión y limpieza de recibos en la versión integrada.
- `src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20261216005819_AddDispatchOutbox.cs` (07f9c0c5ec, líneas 166 y 203) ya usa `ReplaceLineEndings("\n")` sobre SQL multilínea. Es una referencia local para Q10. No incorporar nada de esa migración al arreglo salvo la técnica que corresponda.

La conclusión sobre clases de arranque duplicadas pertenece al corte exportado. Las pruebas aisladas de esta auditoría no califican la migración local a RabbitMQ.
