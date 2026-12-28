# Filtrar, exportar y enviar desde cualquier pantalla

**Aprobado por el titular el 22/12/2026. Están programadas dos etapas: los filtros, y ver y exportar un [reporte](../features/reportes.md).** Pidió que un filtro pueda aceptar varias
opciones donde haga falta, que exportar y enviar sean capacidades que cualquier pantalla pueda prender, y que el correo de cada
empresa se configure desde la aplicación. Al aprobarlo sumó el [MCP](#el-asistente-y-el-mcp). Cada etapa empieza por su tablero: el de
los filtros está en el lienzo [Filtros con varias opciones](https://claude.ai/artifact/Xr6G3iF8vojQEoHQh5s4PE) y el de la segunda, en
[Exportar a Excel y PDF](https://claude.ai/artifact/MX1j6QmmtxLaS5h6cyVLDg). Las dos decisiones de arquitectura están en el
[ADR 0054](../decisions/0054-casilla-de-correo-de-cada-empresa.md) y el [ADR 0055](../decisions/0055-reportes-declarados-con-una-ficha.md).

## La idea

Una pantalla con datos trae una **ficha**: qué columnas tiene, por qué se filtra, qué se suma y qué se puede hacer con el
resultado. La base lee esa ficha y pone todo lo demás.

| La persona puede | La ficha dice | La base pone |
| --- | --- | --- |
| **Filtrar** | Sus filtros, cuáles aceptan varias opciones y cuáles van a la vista | La barra, «Filtros», los recuadritos, «Limpiar todo», la dirección que se comparte y el filtrado en el servidor |
| **Exportar** | Qué archivos ofrece: Excel, PDF o los dos | La vista previa, los archivos, su nombre, los topes y el permiso |
| **Enviar** | Si se manda, si se puede repetir y la frase que resume los datos | El correo, la casilla, la cola, los envíos programados y el registro |

Lo que una ficha no prende no aparece en su pantalla. Una pantalla puede tener sólo los filtros.

Se probó en una maqueta con dos reportes de temas distintos, uno de existencias y otro de comprobantes emitidos. El segundo salió
escribiendo sólo su ficha.

## Qué ya existe

| Pieza | Qué se aprovecha | Qué falta |
| --- | --- | --- |
| [`Picker`](../../../ArquitecturaBaseFront/src/shared/ui/Picker.tsx) | Ya elige varias | Nada |
| [`useFilters`](../../../ArquitecturaBaseFront/src/shared/hooks/useFilters.ts) | Los filtros viven en la dirección y vuelven a la página 1 | Guarda un valor por filtro |
| Consultas de la Api | El servidor filtra, ordena y pagina. En Respuestas, las preguntas con opciones, quién cargó y la versión ya reciben varios valores | El resto recibe uno por filtro, también el estado de Respuestas |
| [Exportar respuestas](../../src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormExportService.cs) | Permiso aparte, tope de registros, plazo y una sola hoja | Los escritores de Excel y de PDF viven adentro de Formularios |
| [Correo](../../src/ArquitecturaBase.Application/Interfaces/Integrations/Emails/IEmailSender.cs) | Cola cifrada, adjuntos, reintentos, resultado clasificado y plantillas | La cuenta está en variables del despliegue: cambiar su contraseña pide entrar a Azure y reiniciar |
| [Entrega a su hora](../../src/ArquitecturaBase.Application/Interfaces/Integrations/Messaging/IMessageOutbox.cs) | Un mensaje sale en una fecha exacta sin consultar la base mientras tanto ([ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md)) | Nada |
| [Conexión de IA](../decisions/0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md) | El patrón a copiar: proveedor elegido en Configuración, clave cifrada, revisión y «Probar» | Es sólo para la IA |

## Filtros con varias opciones

**Cada filtro declara si acepta una opción o varias.** Acepta varias cuando juntar dos responde una pregunta real, como «pendientes
y rechazadas». Acepta una cuando las opciones se excluyen, cuando son sólo dos o cuando elegir cambia qué es la pantalla, como
«Míos» o «Todos».

- Adentro de un filtro alcanza con una de las elegidas. Entre filtros se tienen que cumplir todos.
- Sin nada elegido, el combo dice «Todos». Una lista de varias no lleva la opción «Todos»: alcanza con destildar.
- Hay un recuadrito por filtro, con sus valores en el mismo orden que el combo. Con más de tres dice «Compras, Consulta y 3 más», como
  el combo.
- El «y N más» no se corta nunca, aunque los nombres sean largos: el botón de la barra mide cuántos entran, como los campos.
- Tocar una barra, un total o un dato de la tabla deja sólo ese valor, y tocarlo de nuevo lo quita. Para sumar está el combo.

**Contrato.** El parámetro se repite: `?state=Approved&state=Rejected`. Un enlace guardado con un solo valor sigue valiendo, así que
no rompe a quien ya consume la Api. El validador acepta hasta 50 valores por filtro y no admite repetidos. En Respuestas y en Documentos
recibidos los filtros siguen en memoria y no en la dirección, porque pueden tener datos personales.

**Cuidado con los clics rápidos.** Medido en la maqueta: con la pantalla ocupada, elegir dos opciones seguidas perdía la primera,
porque el segundo clic se apoyaba en lo que todavía no se había redibujado. Pasaba también entre dos filtros distintos: al elegir
«Activos» y enseguida un rol, se perdía «Activos». Por eso `useQueryUpdate` parte de la dirección del router y no de la dibujada, y la
lista recuerda lo tildado mientras está abierta.

**En el celular los combos no se apilan.** El titular lo rechazó el 22/12/2026: con cuatro filtros la lista empieza a mitad de la
pantalla. Cambia para toda la app lo que se había aprobado el 07/12 con dos filtros. Eligió la A de tres propuestas: un botón al lado del
buscador que abre los filtros y el orden a pantalla completa, y lo elegido en un renglón que se desliza. La barra ocupa siempre lo mismo.
El detalle está en el [contrato visual](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#filtros-con-varias-opciones--2026-12-22).

### Dónde está prendido

| Pantalla | Varias opciones | Una sola |
| --- | --- | --- |
| Usuarios | Rol | Estado, «Creado» |
| Respuestas de un formulario y su Tablero | Estado, cada pregunta con opciones, «Cargó», Versión | Canal, las preguntas de sí o no |
| Documentos recibidos | Estado, formulario, quién lo mandó | — |
| Soporte | Estado | Tipo, «Míos» o «Todos» |
| Diseñar formularios, Formularios, Catálogos, Biblioteca, Formularios que faltan, Bases externas, MCP, Tareas automáticas | — | Los que tienen |

## La ficha de un reporte

| Parte | Para qué se usa |
| --- | --- |
| Nombre y unidad («comprobante», «comprobantes») | Títulos, avisos y nombre de los archivos |
| Columnas con su tipo: texto, número con sus decimales, fecha o estado | La tabla, el orden, el Excel y el PDF |
| Filtros | La barra. Cada filtro también sirve para dibujar un gráfico «por …» |
| Medidas | Qué se suma en los totales y en los gráficos |
| Detalle, si tiene renglones adentro | El Excel con una fila por renglón |
| Resumen | La frase y las barras del correo |
| Permisos | Ver y exportar, por separado. Quien puede exportar puede enviar |
| Salidas | Excel, PDF, correo y repetir |

**Un solo cálculo.** La pantalla, los archivos, el correo y el asistente leen de la misma fuente con los mismos filtros. Con dos
consultas para el mismo total, algún día no van a coincidir.

**La ficha se escribe una sola vez, en el servidor.** Viaja a la pantalla, que se arma con ella: un reporte nuevo no toca el front. Cómo se
escribe está en la [receta](../guides/agregar-un-reporte.md).

```text
Ficha + filtros ──► IReportSource, en su módulo ──► filas con tipo
                                                        │
                     ┌───────────────┬─────────────────┼────────────────┐
                 Pantalla          Excel              PDF             Correo
```

El núcleo publica el puerto `IReportSource` y cada módulo registra los suyos con `TryAddEnumerable`, como ya se hace con
[`IAssistantCapabilitySource`](../decisions/0020-motor-unico-de-ia-con-capacidades.md). Un módulo privado usa el mismo puerto
([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md)). El núcleo no nombra a ninguno.

- **Topes.** Un archivo tiene los que hoy tiene exportar respuestas: 10.000 registros, 100.000 filas con el detalle y 30 segundos. Al
  pasarse, avisa y pide filtrar. No corta en silencio. La pantalla muestra más, hasta 100.000, porque quien se pasa necesita ver las
  opciones para acotar.
- **Excel.** Una sola hoja, con números y fechas de verdad. Si el dato viene de otro sistema, cada fila dice cuándo se leyó. Con una fila por
  renglón de adentro no van los números del registro: repetidos, darían de más al sumarlos.
- **PDF.** Los totales, los gráficos de la pantalla y la tabla, con el logo de la empresa. La persona elige qué partes lleva.
- **Los filtros van completos.** El «y 3 más» es sólo de la pantalla. El PDF, el correo y la lista de programados nombran todos los valores,
  porque quien los lee no puede abrir el combo.
- **Exportar respuestas no se migra.** Tiene lo suyo: bloques, fotos y campos de catálogo. Comparte los escritores y sigue con su
  diálogo.
- **Armar un reporte sin programar** es otro tema ([ADR 0033](../decisions/0033-motores-configurables-para-procesos.md), propuesta).
  Acá la ficha la escribe quien desarrolla.

## El correo de cada empresa

**Hay dos cuentas, a propósito.**

| Correo | De dónde sale | Por qué |
| --- | --- | --- |
| Códigos para entrar, invitaciones y avisos técnicos | La cuenta de la instalación, como hoy | Si alguien carga mal una contraseña en Configuración, nadie se queda afuera. Y mandar reportes no gasta el cupo de los códigos |
| Lo que manda una persona, los envíos programados y las copias que Formularios le manda a un cliente | La casilla de la empresa | Quien lo recibe ve a la empresa |

Mientras la empresa no conecte su casilla, las copias de Formularios salen como hoy y «Enviar» ofrece abrirlo en el correo de cada
persona.

**Configuración › Correo** repite el armado de Configuración › IA: proveedor, dirección, credencial, nombre del remitente, tope por
día, «Probar» y estado. Pide `settings.manage`.

| Proveedor | Cómo se conecta | Por qué así |
| --- | --- | --- |
| Google, con Gmail o Workspace | Dirección y [contraseña de aplicación](https://support.google.com/accounts/answer/185833) | Anda hoy con el envío que ya tenemos. El botón de Google pide que Google verifique la aplicación, [salvo que sea interna de esa organización](https://support.google.com/cloud/answer/13464323) |
| Microsoft 365 | «Conectar con Microsoft»: se entra con la casilla y se acepta el permiso de mandar | [Microsoft apaga el envío con usuario y contraseña](https://techcommunity.microsoft.com/blog/exchange/reminder-smtp-auth-basic-authentication-will-be-disabled-by-default-soon/4583078) desde fines de enero de 2027, de a poco |
| Otro servidor | Servidor, puerto, seguridad y contraseña | El correo del hosting, o un servicio de envío |

- **Microsoft va por su API de correo, no por SMTP.** El SMTP con permiso también depende de un interruptor, que
  [queda apagado con la seguridad predeterminada](https://learn.microsoft.com/en-us/exchange/clients-and-mobile-in-exchange-online/authenticated-client-smtp-submission)
  de la organización. Es otra implementación de `IEmailSender`, que ya nació para eso.
- **La credencial va sólo a su destino.** Se cifra con el anillo externo del [ADR 0014](../decisions/0014-credenciales-de-ia-fuera-de-la-base.md),
  atada al proveedor, al servidor y a la dirección. Con otro destino no se puede leer y hay que volver a ponerla. Nunca vuelve a la
  pantalla ni va a los logs.
- **El servidor se valida como la URL de la IA:** público, con TLS y sin redes privadas.
- **Estados:** sin conectar, conectada, sin probar, no se pudo entrar, y hay que volver a conectar. El permiso de Microsoft
  [vence a los 90 días sin uso](https://learn.microsoft.com/en-us/entra/identity-platform/refresh-tokens), y la contraseña de
  aplicación de Google se anula al cambiar la de la cuenta. La pantalla dice cuál de las dos pasó y qué hacer.
- **Tope por día.** Pasado su límite, Google frena la cuenta hasta 24 horas. La empresa pone un número menor y la pantalla dice cuántos
  salieron hoy.

## Enviar

| | Que lo mande la aplicación | Abrirlo en tu correo |
| --- | --- | --- |
| Sale de | La casilla de la empresa, con tu nombre | Tu propia cuenta |
| Si responden | Te llega a vos | Te llega a vos |
| Archivos | Van adjuntos | Se descargan y los adjuntás vos: un enlace no puede llevarlos |
| Repetir | Sí | No |
| Queda registrado | Quién, a quién, con qué filtros y si salió | No: lo terminás afuera |

**Qué se manda.** Hasta 10 direcciones, un mensaje propio opcional, el resumen con sus barras y los archivos elegidos, hasta 10 MB. Cada
dirección recibe su propio correo, así nadie ve las de los demás. Las barras se dibujan con celdas de tabla, porque muchos programas de
correo bloquean las imágenes. Microsoft pide
[subir en partes los adjuntos desde 3 MB](https://learn.microsoft.com/en-us/graph/outlook-large-attachments).

**Qué programa se abre.** Se elige solo, por el correo de quien está usando la aplicación: una cuenta `@gmail.com` abre Gmail y una
`@outlook.com`, `@hotmail.com` o `@live.com` abre Outlook. Con el dominio de la empresa, manda el proveedor de su casilla. En los
demás casos se abre el programa de correo de la computadora.

**Envíos programados.** Todos los días, cada semana o cada mes, a una hora de la instalación. En cada uno:

1. Se vuelve a comprobar que quien lo programó siga activo y con permiso.
2. Se leen los datos de ese momento, con los filtros guardados.
3. Si no hay filas, el correo lo dice y va sin archivos. Que no llegue nada se confunde con una falla.
4. Si la fuente no responde, esa vez no sale nada viejo, se le avisa a quien lo programó y la próxima sigue en pie.
5. Si se perdió el permiso o la casilla está desconectada, queda frenado con su motivo a la vista.

Cada persona ve y corta los suyos. Con `settings.manage` se ven y se cortan todos.

**Registro.** Guarda quién mandó qué, a quién, con qué filtros, qué archivos y cómo terminó. No guarda los archivos. Las direcciones no
van a los logs.

Los avisos por correo del [centro de avisos](2026-12-15-notificaciones-design.md) usan esta misma casilla, sin un segundo transporte.

## El asistente y el MCP

Hay tres piezas parecidas que conviene no mezclar. Dos usan los reportes.

| Pieza | Quién pregunta | ¿Usa los reportes? |
| --- | --- | --- |
| [Capacidades del asistente](../decisions/0020-motor-unico-de-ia-con-capacidades.md) | Nuestro asistente, en Inicio y en WhatsApp. No salen de la aplicación | Sí |
| [MCP de ArquitecturaBase](../features/mcp.md#servidor-de-arquitecturabase-para-claude) | Claude, desde afuera, con la cuenta de cada persona | Sí |
| [Conexiones MCP](../features/mcp.md#conexiones-y-herramientas) | Nuestro asistente de Inicio, a otros sistemas | No. Traen datos de afuera |

- **Una sola lectura para todos los reportes**, no una por reporte: el motor ofrece hasta dieciséis a la vez. Recibe qué reporte y qué
  filtros. Devuelve los totales, las agrupaciones y las primeras filas, y dice cuántas faltan.
- **El mismo permiso y el mismo cálculo que la pantalla.** La IA no arma la consulta: pide el reporte.
- **La ficha dice si se ofrece al asistente y si se ofrece por MCP.** Las dos empiezan apagadas, y el MCP se habilita por instalación, como
  hoy.
- **Para mandar un correo no hace falta MCP.** La aplicación ya sabe hacerlo. El asistente puede preparar el envío y lo confirma una persona
  en su pantalla ([ADR 0034](../decisions/0034-acciones-del-asistente.md)). Las conexiones MCP son sólo de lectura
  ([ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md)).

## Etapas

Cada una se puede usar sin esperar a la siguiente. Todas empiezan por su tablero.

| Etapa | Qué entra | Ticket |
| --- | --- | --- |
| 1 | Filtros de varias opciones y una sola barra para toda la app. Programada el 22/12/2026, en `main` desde el 23/12/2026 y en las instalaciones de clientes desde el 25/12/2026 | [AB-447](https://ezequielellena0003.atlassian.net/browse/AB-447) |
| 2 | Excel y PDF en el núcleo, el PDF con totales y gráficos, y la ficha con su pantalla y su diálogo de exportar. Elegida, programada y en `main` el 23/12/2026. Desde el 24/12/2026, con las solapas, los totales y las barras que filtran y el registro abierto que pidió el tablero del primer reporte. En las instalaciones de clientes desde el 25/12/2026; la prueba a mano va con el primer reporte real, [AB-443](https://ezequielellena0003.atlassian.net/browse/AB-443) | [AB-444](https://ezequielellena0003.atlassian.net/browse/AB-444), [AB-445](https://ezequielellena0003.atlassian.net/browse/AB-445), [AB-450](https://ezequielellena0003.atlassian.net/browse/AB-450) y [AB-456](https://ezequielellena0003.atlassian.net/browse/AB-456) |
| 3 | Configuración › Correo con Google y otro servidor, enviar una vez y abrirlo en el correo propio | [AB-448](https://ezequielellena0003.atlassian.net/browse/AB-448) y [AB-446](https://ezequielellena0003.atlassian.net/browse/AB-446) |
| 4 | Envíos programados | [AB-446](https://ezequielellena0003.atlassian.net/browse/AB-446) |
| 5 | Microsoft 365. Cerrada sin hacer el 28/12/2026: se retoma cuando una empresa lo use | [AB-449](https://ezequielellena0003.atlassian.net/browse/AB-449) |
| 6 | El asistente y el MCP consultan los reportes | [AB-451](https://ezequielellena0003.atlassian.net/browse/AB-451) |

La 5 se adelanta si la primera empresa que lo pida usa Microsoft 365. La 6 puede ir después de la 2. Antes de la 4 se pasa la
[guía para evaluar un aviso](../guides/evaluar-un-aviso.md).

## Fuera de este diseño

- **Un enlace para que alguien sin cuenta vea una parte.** Es una puerta pública y pide su propio diseño.
- **Dejar el borrador con el adjunto en la cuenta de cada persona.** Cada una tendría que autorizar la suya. En Gmail es un permiso
  [restringido](https://developers.google.com/workspace/gmail/api/auth/scopes), con una evaluación de seguridad.
- **Leer la casilla:** respuestas y rebotes.
- **Limitar a qué dominios se manda.** Se suma si una empresa lo pide.

## Decisiones

| Decisión | Cómo quedó |
| --- | --- |
| ¿La casilla de la empresa va separada de la cuenta de la instalación? | Sí. Elegida por el titular el 22/12/2026 |
| ¿Cómo se ven los filtros en el celular? | Un botón al lado del buscador (FV2-A). En la compu, un recuadro por filtro (FV1-A). Elegidas por el titular el 22/12/2026 |
| ¿Cómo se acomoda el PDF? | Como la pantalla ([XP1-A](../../../ArquitecturaBaseFront/docs/design/visual-baseline.md#exportar-a-excel-y-pdf--2026-12-23)). Si las columnas no entran, la hoja se acuesta sola. Elegida por el titular el 23/12/2026 |
| ¿Cómo se exporta desde el celular? | Con la hoja a la vista (XP2-A). Elegida por el titular el 23/12/2026 |
| ¿Se puede compartir el PDF desde el celular? | Sí, con «Compartir», que abre el menú del teléfono. Donde el navegador no puede, queda la descarga |
| ¿Quién puede programar envíos? | Quien puede exportar ese reporte. Se confirma con su tablero |
| ¿Cuánto se guarda el registro de envíos? | 12 meses, configurable. Se confirma con su tablero |
| ¿Una aplicación registrada en Microsoft por instalación o una para todas? | Una por instalación, como las demás [credenciales](../deploy/produccion-por-cliente.md#credenciales-propias-de-cada-instalación). Se confirma al empezar esa etapa |

## Alternativas descartadas

- **Una sola cuenta para todo.** Una contraseña mal cargada dejaría a todos sin poder entrar, también a quien la tiene que corregir.
- **Pedir la contraseña también para Microsoft.** La apaga desde fines de enero de 2027.
- **Sólo abrir Gmail u Outlook.** No lleva los archivos ni permite repetir.
- **Todos los filtros con varias opciones.** En «Activos» o «Inactivos» elegir las dos es lo mismo que no elegir.
- **Un botón de exportar propio en cada pantalla.** Es lo que hay hoy, y cada pantalla nueva repite el diálogo, los topes y el nombre.

## Fuentes externas

Consultadas el 22/12/2026 desde los extractos del buscador, sin abrir cada página. Hay que volver a leerlas antes de programar la etapa 5.

- Microsoft: [aviso del 16/12/2026](https://techcommunity.microsoft.com/blog/exchange/reminder-smtp-auth-basic-authentication-will-be-disabled-by-default-soon/4583078),
  [calendario del 27/01/2026](https://techcommunity.microsoft.com/blog/exchange/updated-exchange-online-smtp-auth-basic-authentication-deprecation-timeline/4489835)
  y [permisos de Graph](https://learn.microsoft.com/en-us/graph/permissions-reference).
- Google: [mandar desde una aplicación](https://knowledge.workspace.google.com/admin/gmail/send-email-from-a-printer-scanner-or-app),
  con su límite diario.
- Enlaces para abrir un borrador: [Gmail](https://til.simonwillison.net/google/gmail-compose-url) y
  [Outlook](https://learn.microsoft.com/en-us/answers/questions/4619953/). Son fuentes de la comunidad.
