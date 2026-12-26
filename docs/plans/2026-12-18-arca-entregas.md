# Entregas y pruebas de los trámites fiscales

[Plan principal](2026-10-31-arca-formularios-estandar.md) · [Homologación](2026-12-18-arca-homologacion.md) · [Servicios](2026-12-18-arca-catalogo.md) · [Agro](2026-12-18-arca-agro.md) · [Canales](2026-12-18-arca-asistente.md)

Propuesta del 18/12/2026. Cada casilla se cierra con evidencia. Los identificadores son locales al plan. Los tamaños comparan alcance técnico y excluyen la espera de cuentas, convenios y validación fiscal. **S** es una comprobación o ajuste acotado, **M** un recorrido que cruza capas y **L** un conjunto que debe dividirse por operación antes de programar. La primera semana de trabajo se organiza por disponibilidad de accesos, sin prometer fechas al proveedor.

## Primer tramo ejecutable

| Tarea | Quién y dónde | Depende de | Resultado de aceptación |
| --- | --- | --- | --- |
| [ ] 01 · S · Separar el laboratorio | Operación, parámetros de la Api, base, Redis, archivos y canales | Instalación sin actividad real | Se identifica Testing en la pantalla. Ni correos ni mensajes salen a terceros. Se puede reiniciar sin perder el pedido |
| [ ] 02 · S · Adherir WSASS y obtener CRT | Titular con clave fiscal en el portal y operador en Configuración | 01 | El pedido de la app y el titular coinciden. El usuario conserva su clave fiscal. Constancia y facturación autorizadas |
| [ ] 03 · M · Ejecutar H01 | Operación y backend en Connection, Registry e Invoicing | 02 y V1 | Conexión activa, respuesta de padrón, tablas y punto de venta. Si la lista de puntos viene vacía, aplicar V4 y repetir. Si falta otro dato, documentar el bloqueo y no emitir |
| [ ] 04 · M · Ejecutar H02 y H03 | Responsable funcional en biblioteca, app y WhatsApp | 03, V2, V5 y cuenta de prueba del canal para H03 | Cancelar sin emitir, luego factura, consulta, PDF y nota vinculada. Repetición del mensaje sin segunda emisión |
| [ ] 05 · M · Ejecutar H04 | Titular y responsable de la instalación de representación | 02, otra CUIT autorizada y laboratorio aislado | El firmante sigue siendo personal, la operación corresponde al representado. Control negativo de otra empresa con una llamada autenticada, nunca con `FEDummy` |
| [ ] 06 · M · Verificar perfiles | Especialista fiscal y pruebas de integración | 04 | C, A y B con los casos posibles por perfil. Detallar los que requieran otra condición de IVA. Probar redondeo y distintas alícuotas |
| [ ] 07 · S por servicio · Pedir accesos | Responsable de integraciones con el titular | Puede avanzar desde 01 | Registrar disponibilidad de prueba, titular, delegación, contacto oficial, restricciones, manual vigente y datos de ensayo por servicio |
| [ ] 08 · M · Resolver bloqueos encontrados | Equipo dueño de la falla y pruebas en su capa | Caso reproducible de 03–06 | Prueba roja, arreglo mínimo, prueba verde y repetición del mismo caso en homologación |

## Arreglos de la verificación del 20/12

La [verificación de la auditoría](../reviews/2026-12-20-verificacion-auditoria-arca.md) dejó estos defectos con evidencia en el código. Cada uno empieza con su prueba en rojo. Los demás hallazgos quedaron en las tareas de los tres tramos.

| Tarea | Hallazgo | Depende de | Resultado de aceptación |
| --- | --- | --- | --- |
| [x] V1 · S · Padrón propio incompleto (backend 25d85f826 y 8ce0e72db, front 4ffa776a; AB-423, cerrado el 26/12) | NV-01, R1-01 y R1-02 | Antes de 03 | Una constancia propia con errores no guarda la condición frente al IVA ni deja la conexión activa. Una empresa no inscripta en IVA ni en el monotributo no deja lista Facturación. La pantalla dice qué falta según el código de la prueba, no «ARCA rechazó la consulta» |
| [ ] V2 · S · Emisor entero en el PDF (2a989f3ad; la revisión R1 la reabrió, AB-424: el 26/12 faltan R1-04 y R1-03, que es muy poco probable) | AUD-06, R1-03 y R1-04 | Antes de revisar el PDF en 04 | La razón social y el domicilio del emisor se parten en renglones, sin «…». Ninguna hoja queda con el encabezado de la tabla sin renglones, ningún renglón pisa los subtotales ni el pie, y la condición frente al IVA del receptor y los ingresos brutos se parten dentro de su columna. Con datos de largo normal el PDF no cambia |
| [ ] V3 · M · Confirmación atada a lo mostrado | AUD-16, NV-04 a NV-07 y R1-06 | Tablero de la vista previa y revisión de diseño de Antigravity | La vista previa muestra ambiente, CUIT emisora y punto de venta, y devuelve un sello del pedido armado (conexión, clase, receptor, fecha e importes) con vencimiento. El encolado exige el sello: si cambió o venció, vuelve a preguntar en la app y en WhatsApp. Un botón viejo después de cambiar de conexión no emite. El vencimiento se mide con el momento en que la persona confirmó, no con el del worker. La fecha vista viaja fijada con la confirmación. El sello cubre también los datos del receptor que se completan por su CUIT. Si el sello falla, se vuelve a preguntar también a quien cargó en la app. Con la emisión «Cuando se aprueba», la vista previa la ve quien aprueba. En Formularios el emisor viaja como datos neutros de visualización (ADR 0025). Va antes de 28 y de reconectar una instalación con confirmaciones pendientes |
| [ ] V4 · S · Punto de venta en homologación (AB-33) | AUD-01 | Sólo si H01 no recibe ningún punto elegible para CAE. Tablero antes | En Homologación, si ARCA no devuelve ningún punto elegible para CAE (vigente, sin bloquear y del tipo CAE), se puede escribir un número de prueba. El guardado vuelve a comprobar el ambiente bajo el lock, así que en Producción es imposible guardar un punto que no esté en la lista. La conexión activa muestra que el punto es de prueba. Nunca crear un punto real para resolverlo |
| [ ] V5 · S · Detalles de la conexión (AB-33) | AUD-10, AUD-15 y AUD-33 | Puede ir con V1 | No se elige un punto CAEA para emitir con CAE, y el punto guardado muestra su tipo. El comentario del paso del robot describe la conducta vigente. La CUIT inexistente se reconoce con el fault real capturado en 03 |
| [ ] V6 · S · La reserva de la secuencia con varias réplicas | AUD-18 | Antes de correr más de una réplica, en 28 | La reserva se renueva al numerar y al conciliar, y una respuesta de ARCA que llega con la reserva perdida no se registra como guardada: se deja para la conciliación |

Mientras V3 no esté cerrada, en H03 se completa «Fecha», se confirma el mismo día y se contesta «No emitir» a todo «¿La emito?» pendiente antes de cerrar o reconectar el laboratorio.

**Antes de ampliar**, contrastar los puntos del código donde una divergencia con ARCA puede bloquear la prueba.

- [ ] `Domain/Modules/Arca/Connection/ArcaConnection.cs` define `SignerCuit => PlatformCuit ?? Cuit`. Probar que el pedido y la inspección usen al firmante y que `ArcaVoucherService` conserve la CUIT emisora. No persistir la identidad del receptor como emisor.
- [ ] En `Infrastructure/Modules/Arca/Connection/Security/ArcaCredentialService.cs` comprobar el emisor real, sujeto, vigencia y correspondencia de clave. En `Api/appsettings.json` contrastar servicios y hosts con los manuales. El 20/12 el manual WSFEv1 4.8 publicaba `wswhomo.afip.gov.ar` y los hosts `arca.gob.ar` de homologación no resolvían. No ampliar emisores ni cambiar autoridades de confianza a partir de un único error.
- [ ] En `Application/Modules/Arca/Services/Connection` y el lector de tickets verificar el alcance por certificado y servicio, renovación y delegación revocada. Analizar una respuesta negativa sin guardar token ni firma. Probar caché caída, reinicio y dos réplicas para solicitudes de ticket.
- [ ] En el front `src/features/arca/connection/SetupZones.tsx` comprobar que el recorrido de Testing guíe a WSASS, que nunca indique crear un punto productivo ante una lista de prueba vacía y que el robot no se habilite. Si el texto induce a error, abrir corrección con escena visual y traducción.

## Segundo tramo, documentos y pedidos en lenguaje natural

| Tarea | Quién y dónde | Depende de | Resultado de aceptación |
| --- | --- | --- | --- |
| [ ] 09 · M · Original privado | Archivos, Formularios y pantalla de detalle | 01, revisión de conservación y permisos, y la decisión del módulo dueño de los recibidos (AUD-29) | Guardar un PDF, encontrarlo por referencia, denunciar duplicado, descargar sólo con permiso y conservar su huella |
| [ ] 10 · M · Constatar recibido | Nueva familia WSCDC y pruebas con adaptador simulado | 07 para WSCDC y 09 | Comparar datos revisados con la consulta. Distinguir coincidencia, diferencia, rechazo y falta de respuesta. No crear venta |
| [ ] 11 · M · Separar intenciones | Asistente y canales, AS1–AS2 | Casos sintéticos desde 01 | «Guardá», «verificá», «prepará», «emití», «anulá» y «pagá» activan recorridos distintos. Lo ambiguo produce una pregunta |
| [ ] 12 · L · Completar factura | Formularios y cliente web, AS2–AS3 | 11 y contrato de Factura vigente | Resolver cliente por inicial, altas por CUIT, dos renglones y correcciones. La propuesta no ejecuta la regla de emisión |
| [ ] 13 · L · Retomar en otro canal | Identidad, WhatsApp e Inicio, AS3 | 12, vínculo autenticado | Mismo borrador al retomar. Un teléfono compartido, baja de vínculo o cambio de usuario no entrega datos a otra persona |
| [ ] 14 · L · Usar evidencia | Archivos y asistencia, AS4 | 09 y 11 | PDF nativo, escaneado, varias páginas, foto y audio. Mostrar origen, contradicciones y campos inciertos. Instrucciones dentro del documento no ejecutan acciones |
| [ ] 15 · L · Confirmar y recuperar | Dueño de la acción y canales, AS5 | 04, V3, 12 y 13 | Dos confirmaciones concurrentes producen un solo efecto. Editar invalida el resumen anterior. PDF o notificación fallidos se recuperan por separado. La 04 prueba el recorrido actual y esta, el nuevo entre canales |
| [ ] 16 · M por familia · Repetir AS6 | Equipos funcional, backend y front | 15 y familia disponible | Misma validación con y sin IA. Acción no habilitada deriva al paso permitido. Verificar app, asistente y WhatsApp de forma independiente |

## Tercer tramo, ampliación por familia

Abrir cada fila como entregas sucesivas de consulta, borrador, efecto, consulta posterior, excepción y corrección. Desarrollar las operaciones externas primero con simulador y probar con el organismo cuando el acceso esté listo. El alcance sectorial lo fija el [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md), de la tarea 29. Las filas L se parten antes de programar. La 19 se divide en catálogos, compraventa directa, consignación con su saldo, ajustes con `generarAjuste` y avícola. La 21, en carta de porte, certificación, liquidación primaria y liquidación secundaria, que comparten el servicio `wslpg`, y remitos. La 22 no espera a la 17 ni a la 18: puede ir apenas terminan la 06 y la 07.

| Tarea | Dependencias y responsable | Prueba que la cierra |
| --- | --- | --- |
| [ ] 17 · L · Exportación E | 07, 08 si aplica, especialista de comercio exterior y familia WSFEXv1 | Un servicio y una exportación de bienes con sus datos distintos, autorización recuperada, nota vinculada y rechazo controlado |
| [ ] 18 · L · Turismo T | 07, [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md) y familia WSCT | Caso alcanzado, pago y reintegro revisados, caso no elegible bloqueado y recuperación tras corte |
| [ ] 19 · L · Liquidación pecuaria | 07, [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md) y AG0–AG1 | Caso bovino y porcino separados, roles, cantidades, importes y ajustes. Repetir para la avícola con sus métodos propios. El registro del operador va en `nroRUCA` aunque hoy sea SIOCAL |
| [ ] 20 · M · Seguimiento de DT-e | AG2a, su propia decisión de alcance (el ADR 0057 no cubre a SENASA), responsable sanitario y archivos | Preparar, realizar paso oficial, vincular constancia y verificar vigencia y cierre. Emisión directa requiere AG2b y pruebas propias |
| [ ] 21 · L · Otros documentos agropecuarios | 07, [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md) y AG3–AG5 | Un ciclo completo por tipo, incluyendo recepción o ajuste si existe. No acreditar una familia por probar otra. Las retenciones de granos dependen del estado SISA. Una carta de porte vencida sin resolver frena la siguiente: avisar antes del vencimiento |
| [ ] 22 · L · Otros comprobantes | 06–07, equipo de facturación | Débito y crédito parcial donde correspondan, clase y comprobante asociado, totales acumulados, límites por documento y rechazo del exceso |
| [ ] 23 · L · Crédito MiPyME | 07, 22, especialista fiscal y financiero | Separar comprobante, registro, estados y plazos. Consultar antes de aceptar, rechazar o cancelar. Verificar evento posterior y constancia |
| [ ] 24 · L · Detalle, bonos y contingencia | 07, servicio correspondiente según catálogo y operador habilitado | Para cada régimen, probar autorización específica. Para CAEA incluir solicitud, consulta, uso, información y ausencia de movimiento cuando proceda |
| [ ] 25 · M · VEP asistido | Puede iniciarse con 09 y 11, responsable de pagos | Identificar obligación y período, preparar datos, guiar al portal, registrar volante, vencimiento y constancia de pago como evidencias distintas |
| [ ] 26 · L · VEP integrado | 07 y 25, sólo titular con convenio y credenciales admitidas | Pruebas de autorización, idempotencia, consulta y recuperación según contrato. Sin convenio permanece bloqueado y disponible el recorrido asistido |
| [ ] 27 · L por servicio · Resto del catálogo | 07, perfil fiscal o institucional y organismo correspondiente | Desglosar por método DDJJ, retenciones, notificaciones, registros, aduana y demás entradas. Enumerar datos, efectos y reversión. Clasificar individualmente los accesos denegados o retirados |
| [ ] 28 · M por operación · Pasar a piloto | Caso homologado, V3, 16 si usa conversación y autorización explícita del titular | Credenciales de producción separadas, responsable de soporte, primera operación legítima cotejada y mecanismo de suspensión probado |
| [x] 29 · S · ADR del alcance sectorial | Coordinador, con la decisión D-01 del titular | Antes de 19, 20 y 21 | Hecha el 26/12/2026: [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md). ADR que acote AB-145 con alcance, distribución, apagado por defecto, neutralidad del núcleo, pruebas de retirada y dónde viven los catálogos compartidos, y las enmiendas a las fuentes que cambie |
| [ ] 30 · M · Archivos oficiales sin servicio web | Decisión D-07 del titular y AUD-29 resuelto | Importar el CSV de Mis Comprobantes como lectura y, después de la revisión fiscal, exportar lo que pida Portal IVA. Sin servicio web: no se presenta nada en nombre de la empresa (AUD-35) |
| [ ] 31 · M · Remito con CAI y traslado provincial | Decisión del titular sobre organismos provinciales | Remito de la RG 5678/2025 como documento con CAI y conformidad del destinatario, sin CAE. El COT provincial es otro organismo y otra credencial, fuera de `Modules/Arca` (AUD-37) |

### Ensayo E

Usar el [manual de WSFEX](https://www.arca.gob.ar/fe/documentos/WSFEX-Manual-para-el-desarrollador.pdf) y el descriptor vigente del [catálogo](2026-12-18-arca-catalogo.md).

1. Ante «facturá USD 900 afuera», preguntar qué se exportó, a quién y a qué país. Resolver país y datos tributarios del destino, domicilio, idioma, moneda, cotización y condiciones comerciales. Confirmar punto habilitado para el servicio. No asumir exportación por la moneda.
2. Diferenciar bienes y servicios. Para bienes, determinar permisos de embarque e Incoterms según la operación. Para servicios, validar los campos y fechas del contrato correspondiente. Revisar descripción, cantidad, unidad, precio, bonificación y total por renglón.
3. Consultar parámetros, último identificador y último comprobante del tipo y punto. Mantener separados el identificador del requerimiento y la numeración fiscal. Solicitar mediante `FEXAuthorize` tras revisar el resumen. Consultar `FEXGetCMP` si hay incertidumbre.
4. Probar moneda inactiva, dato de destino faltante, permiso inválido cuando aplique y respuesta perdida con autorización existente. Recuperar la misma E, generar PDF y asociar la corrección permitida. Una respuesta no coincidente queda en revisión.

### Ensayo T

Seguir el [manual de WSCT, en particular la página 17](https://www.arca.gob.ar/ws/documentacion/manuales/Manual_Desarrollador_WSCT_v1.6.4.pdf).

1. Ante «facturá tres noches a un extranjero», establecer si corresponde el régimen. Identificar prestador, huésped y contratante, residencia, documentación, alojamiento, estadía y medio de pago. No inferir elegibilidad sólo por nacionalidad.
2. Separar alojamiento y conceptos adicionales. Resolver catálogos del servicio, moneda, importes e información del pago aplicable. Verificar el reintegro elegible con reglas deterministas. Mostrar por separado neto, tributos, reintegro y total.
3. En prueba, el manual permite un punto de venta de ensayo aunque la consulta no devuelva opciones y omite validaciones del emisor. Modelar esta excepción únicamente para WSCT en Testing. En producción exigir el perfil, el punto de venta y las validaciones correspondientes.
4. Autorizar con `autorizarComprobante` y contrastar mediante consulta por tipo, punto y número. Probar falta de documento, pago incompatible, mezcla de ítems, discrepancia de importes y una respuesta perdida. Verificar que la corrección conserve la referencia.

## Contrato de entrega por operación

Copiar esta ficha al abrir cada método en el seguimiento del trabajo. Las consultas auxiliares pueden agruparse en una entrega, pero requieren resultados propios.

| Campo | Información necesaria para aceptar |
| --- | --- |
| Identificación | Organismo, familia, servicio y método literal, versión del contrato y norma pertinente, fecha de contraste y responsable |
| Acceso | Ambiente, identidad firmante y representada, permiso de la aplicación, titular habilitado, mecanismo de autenticación, alta externa y datos de prueba |
| Canal y datos | App, Inicio, WhatsApp, adjuntos, dato obligatorio o condicional, procedencia, catálogo y vigencia, repregunta, redondeo y resultado de ejemplo anonimizado |
| Efecto | Lectura, archivo, emisión, ajuste, aceptación, presentación, generación de volante o pago. Qué resumen se confirma, quién puede hacerlo y qué queda registrado |
| Recuperación | Clave natural, correlación, plazo y errores del organismo, consulta posterior, criterio de coincidencia, recuperación segura o derivación a revisión |
| Evidencia | Caso exitoso y negativo, observaciones, referencia privada a constancia, resultado por ambiente y canal, bloqueo concreto y responsable del siguiente paso |
| Operación | Vencimientos, procedimiento ante indisponibilidad, cómo suspender nuevas altas, quién concilia pendientes, permisos y conservación de documentos |

### Encaje técnico y migración

- Mantener `Modules/Arca` en cada capa. Implementar `IArcaServiceDefinition` para familias nuevas que usen Connection. En Domain ubicar reglas puras y errores. En Application, servicio, validadores, modelos y contratos. En Infrastructure, adaptador, lectores y persistencia. En Api, contratos HTTP, permisos e inventario de rutas. En el front, diseñar primero estados, escritorio y móvil.
- Separar el canal de ejecución del pedido. Resolver la propuesta por acción declarada y recuperar las opciones permitidas en servidor. No agregar una ruta de emisión directa para el modelo ni hacer depender dos módulos opcionales. La desactivación de IA mantiene los formularios. La de ARCA impide ofrecer operaciones ARCA.
- Versionar borradores y propuestas cuando cambie su esquema. Conservar comprobantes, archivos y claves de solicitudes ya aceptadas. Para nuevas columnas definir lectura de registros anteriores y migración reversible o plan de restitución. No reinterpretar solicitudes históricas con reglas fiscales nuevas.
- Registrar una sola intención durable por operación externa confirmada. Conservar el mismo identificador ante reentrega. Si el contrato no permite determinar el resultado, pasar a revisión y bloquear sólo lo que pueda duplicarse. Despertar trabajo por evento o plazo conocido, sin búsquedas periódicas de pendientes. Para una preferencia interna bastan revisión, límite y conflicto 409.
- Medir tiempos de servicio, espera de cola, errores por categoría, edad de pendientes, rechazos, duplicados evitados, recuperación de PDF y costo de lectura por documento. Comparar con la línea de base antes de aumentar el volumen. No registrar documentos, CUIT, tokens, claves ni mensajes completos. Definir umbrales con datos del piloto.

### Verificación automática

Empezar con la prueba que falla por el comportamiento nuevo. En cada corte correr el build y las pruebas rápidas del área. Al cerrar un cambio de producto aplicar la [guía de validación](../guides/validar-un-cambio.md), incluidas las integraciones afectadas, el contrato exportado y sólo las escenas de front tocadas. Comandos base desde la raíz del backend.

```powershell
dotnet build ArquitecturaBase.slnx
dotnet test --project tests/ArquitecturaBase.Domain.UnitTests/ArquitecturaBase.Domain.UnitTests.csproj
dotnet test --project tests/ArquitecturaBase.Application.UnitTests/ArquitecturaBase.Application.UnitTests.csproj
dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj
```

- [ ] Unitarias para casos válidos, límites y fechas con reloj controlado. Simulador con datos sintéticos, respuestas válidas, faltantes, errores de negocio y de transporte.
- [ ] Integración con `ApiFactory` y PostgreSQL. Permisos 401/403, conflicto 409, dos confirmaciones, caída antes y después de la aceptación, sesión revocada, archivo inaccesible y mensaje repetido.
- [ ] Arquitectura con familias aisladas, rutas registradas, módulos apagados y recursos en ambos idiomas. Comprobar ausencia de secretos y datos personales en errores, logs, trazas y artefactos.
- [ ] Dos hosts sólo para efectos externos donde exista carrera real. Probar reinicio, reserva vencida, consulta y conciliación sin repetir el acto. Una lectura caída no cambia un borrador confirmado.
- [ ] Interfaz y accesibilidad. Identificar ambiente y empresa antes de confirmar, revisar con teclado y en móvil, corregir líneas, retomar y descargar. Probar con IA apagada y ante salida del modelo que no respeta el contrato.

### Verificación manual y producción

- [ ] En homologación, cotejar valores contra la consulta oficial separando autorización de entrega. Repetir con permiso ausente, corrección y documento anterior cuando aplique. Si el organismo no ofrece prueba, documentar la limitación y el método alternativo de validación antes de decidir un piloto.
- [ ] Revisar con responsable fiscal comprobantes, leyendas, impuestos, topes, plazos, conservación y autorización de la empresa. El dato de prueba no se copia a producción. Nunca enviar una operación ficticia para comprobar credenciales reales.
- [ ] Habilitar de a una operación por empresa y canal. Comenzar por lecturas. Observar el primer acto real expresamente aprobado por su titular. Verificar comprobante, respuesta consultable, acceso al archivo y ausencia de duplicados.
- [ ] Ante discrepancia, suspender nuevas acciones afectadas, mantener consulta y conciliación de lo enviado, preservar evidencia y avisar al responsable. Reanudar tras reproducir, corregir, probar y resolver los pendientes. Volver a una versión anterior del sistema no revierte un acto fiscal.
