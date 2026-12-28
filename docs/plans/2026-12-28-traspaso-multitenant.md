# Traspaso 23 al multitenant · Cambios del back y del front

**Estado:** insumo para revisión del 28/12/2026. Destino: ArquitecturaBaseMutitenant y ArquitecturaBaseMutitenantFront. Retirar cuando el destino registre qué incorporó, qué descartó y qué queda en sus planes.

Trae todo lo hecho desde el [traspaso 22](2026-12-16-traspaso-multitenant.md), aplique o no. La columna «Sugerencia» es una opinión para ordenar la lectura. **Qué entra lo decide el titular en el otro proyecto.** Se llevan reglas, pantallas y experiencia, no código para copiar.

Si hay poco tiempo, mirar en este orden:

1. Los [arreglos cortos](#1-arreglos-cortos-para-comprobar-allá). Son fallas que tuvimos acá y que el destino puede tener.
2. Los [filtros con varias opciones y los reportes de pantalla](#2-filtros-y-reportes). No encontré equivalente allá.
3. Los [choques](#6-choques-con-decisiones-del-destino). Acá se decidió distinto y no conviene copiar sin resolverlos.

## Alcance y criterio

| Repo | Desde | Hasta | Commits sin merges |
| --- | --- | --- | --- |
| Back de origen | `5407226e8` | [`c3ca5d66c`](https://github.com/ezeellena2/ArquitecturaBase/commit/c3ca5d66c) | 285 |
| Front de origen | `8e59b0d7` | [`afc439c5`](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/afc439c5) | 77 |
| Back del destino, como estaba | | [`fc6931873`](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/commit/fc6931873) | |
| Front del destino, como estaba | | [`09a981ea4`](https://github.com/ezeellena2/ArquitecturaBaseMutitenantFront/commit/09a981ea4) | |

- El back de origen tiene además commits locales, sin subir. Son la reorganización interna del motor de IA y su documentación. Van aparte, en [en curso](#7-diseño-o-trabajo-en-curso).
- La revisión fue de historial, documentos y código. **No se ejecutó ninguna aplicación ni prueba para armar este traspaso.**
- «No encontré» quiere decir que la búsqueda por nombre no dio resultado. Allá puede existir con otro nombre: comprobarlo antes de crear un ticket.
- El 22 ya está adoptado allá como [decisiones 317 a 324](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/plans/traspasos/22/plan.md). Este no las reabre. Lo que cambió desde entonces está en [la sección 5](#5-lo-que-el-22-decía-y-cambió).

**Cómo leer la sugerencia.** *Comprobar*: puede ser la misma falla. *Aplica*: la necesidad parece la misma. *Adaptar*: sirve la idea, pero cambian el alcance por organización, los permisos o las piezas. *Probablemente no*: nació de tener una instalación por cliente. *Ya está*: el destino lo tiene.

## 1. Arreglos cortos para comprobar allá

Cada uno se comprueba con una prueba que falle si el problema existe. Si pasa, se descarta y listo.

| Falla que tuvimos | Qué vi en el destino | Sugerencia |
| --- | --- | --- |
| **Se perdía una elección en los filtros.** Dos cambios seguidos, mientras la pantalla se redibujaba, se pisaban. [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/27f5f6c8). | [`useQueryUpdate.ts`](https://github.com/ezeellena2/ArquitecturaBaseMutitenantFront/blob/09a981ea4e2dcaec86f09b36702f95ae7da3fd55/src/shared/hooks/useQueryUpdate.ts) lo dice en su comentario: dos llamadas en el mismo tick no se acumulan. Allá se evita mandando todo en una sola llamada. Falta probar dos toques rápidos de la persona. | Comprobar |
| **Aprobaba quien había fijado valores en una versión anterior** de la respuesta (AB-66). [Arreglo](https://github.com/ezeellena2/ArquitecturaBase/commit/0fb990798). | [`FormApprovalTask.Excludes`](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/src/ArquitecturaBaseMultitenant.Domain/Forms/FormApprovalTask.cs) mira a quien cargó, a quien hizo la **última** corrección y a quien la pasó. Por lo leído, si A corrige y después corrige B, A podría aprobar. | Comprobar primero |
| **Se exigía una foto o un documento que su condición ocultaba** (AB-384). [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/e6bb118de) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/ebbc6122). | [`FormRecordService`](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/src/ArquitecturaBaseMultitenant.Application/Modules/Forms/Services/FormRecordService.cs) ya descarta los archivos de campos ocultos. Probar también la carga web, WhatsApp y dentro de un ítem. | Comprobar |
| **Una cuenta borrada recibía un código que no servía.** Ahora recibe un aviso (AB-395). [Arreglo](https://github.com/ezeellena2/ArquitecturaBase/commit/5217f7452). | No encontré el caso. Revisarlo contra el borrado de cuentas y sin revelar a un tercero si la cuenta existe. | Comprobar |
| **El listado de roles contaba permisos que ya no existen** (AB-397). [Arreglo](https://github.com/ezeellena2/ArquitecturaBase/commit/2c863017b). | [`RoleReader`](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/src/ArquitecturaBaseMultitenant.Infrastructure/Persistence/Readers/RoleReader.cs) cuenta los códigos guardados y sólo aparta los de empresa. Probar con un permiso retirado. | Comprobar |
| **Una cuenta veía el error de otra en el mismo navegador** (AB-406). [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/0d22c1b3). | No lo revisé. Allá importa más: hay organizaciones y accesos distintos en un mismo navegador. | Comprobar |
| **El código de ingreso no se podía corregir casilla por casilla** (AB-383). [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/ebbc6122). | El [backlog](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/backlog.md) ya anota que escribir encima de una casilla puede no hacer nada. | Aplica |
| **El foco se perdía** al cerrar el asistente o el menú, y el menú cerrado seguía en el Tab (AB-383, AB-408). [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/25f67288). | Hay `useRestoreFocusOnClose`. Falta mirar el menú cerrado. | Comprobar |
| **Íconos chicos para el dedo.** Zona de 44 px sin agrandar el dibujo ni desplazar la tabla (AB-87). [Íconos](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/cd0b34b7), [cabecera](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/6abfb84e) y [tabla](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/afc439c5). | El [backlog](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/backlog.md) lo tiene pendiente. El último arreglo sirve de aviso: la zona ampliada hizo desplazar la tabla. | Aplica |
| **Recargar el chat perdía la búsqueda, el filtro y la página** (AB-111). [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/b493b30c). | No lo revisé en la pantalla. | Comprobar |
| **Un 503 mostraba un texto genérico** aunque el servidor explicara qué sistema no respondía. [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/42553acb). | No lo revisé. | Comprobar |
| **La invitación por WhatsApp se confirmaba sin mostrar el número** (AB-92). [Arreglo](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/a2f241b2). | No lo revisé. | Comprobar |
| **«Ver» y «Editar» no se podían abrir en otra pestaña.** En Roles ahora son enlaces (AB-109). [Cambio](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/3b0bc00a). | No lo revisé. | Comprobar |
| **Catálogos grandes:** validar contaba todas las opciones, los desplegables pedían de más y volver a la pestaña releía el detalle (AB-358 a 360, 362 a 364 y 429). [Validación](https://github.com/ezeellena2/ArquitecturaBase/commit/1ed81fa9c), [resumen](https://github.com/ezeellena2/ArquitecturaBase/commit/da8f8c19e), [bloqueo compartido](https://github.com/ezeellena2/ArquitecturaBase/commit/8863d160e), [desplegables](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/908ede52), [chat](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/d713d568) y [editor](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/b9542894). | Ya tiene desplegables remotos de a 10 y bloqueo compartido. Contar las consultas al validar una respuesta con varios catálogos. | Comprobar |
| **Soporte perdía historial si Jira devolvía una página incompleta.** [Arreglo](https://github.com/ezeellena2/ArquitecturaBase/commit/dcd798af8). | Soporte está en plan. Sumarlo a sus casos de error. | Aplica al programarlo |
| **ARCA:** una constancia incompleta activaba la conexión, faltaba la condición frente al IVA y el PDF cortaba el nombre y el domicilio. [Constancia](https://github.com/ezeellena2/ArquitecturaBase/commit/25d85f826), [IVA](https://github.com/ezeellena2/ArquitecturaBase/commit/8ce0e72db), [PDF](https://github.com/ezeellena2/ArquitecturaBase/commit/2a989f3ad) y [guía de homologación](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/4ffa776a). | ARCA está pendiente, en siete etapas. | Aplica al programarlo |

## 2. Filtros y reportes

| Tema | Qué se hizo acá | Qué hay en el destino | Sugerencia |
| --- | --- | --- | --- |
| **Filtros con varias opciones** · AB-447 | Una sola barra para todos los listados. Dentro de un filtro alcanza con una opción; entre filtros se cumplen todos. Viaja como parámetro repetido, hasta 50 valores. En el celular, un botón abre los filtros a pantalla completa. [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/73d202947), [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/4a8d3198) y [reglas](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/specs/2026-12-22-filtrar-exportar-y-enviar-design.md). | [`useFilters.ts`](https://github.com/ezeellena2/ArquitecturaBaseMutitenantFront/blob/09a981ea4e2dcaec86f09b36702f95ae7da3fd55/src/shared/hooks/useFilters.ts) guarda **un valor por filtro**. La pantalla completa en el celular [ya está](https://github.com/ezeellena2/ArquitecturaBaseMutitenantFront/blob/09a981ea4e2dcaec86f09b36702f95ae7da3fd55/docs/rules/responsive.md) (143 y 144). | Aplica. Toca contratos de listado: decidirlo antes de sumar pantallas |
| **Reportes de pantalla** · AB-444, 445 y 450 | Un reporte se declara con **una clase** y el núcleo pone filtros, totales, gráficos, tabla, Excel y PDF. Permisos separados para ver y exportar. Totales sobre todo lo filtrado, no sobre la página. Vista previa de la hoja real. Topes que avisan y nunca cortan en silencio. [Reglas](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/features/reportes.md), [receta](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/guides/agregar-un-reporte.md), [ADR 0055](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0055-reportes-declarados-con-una-ficha.md), [back](https://github.com/ezeellena2/ArquitecturaBase/commit/b377be829) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/7b39daee). | Tiene [reportes por chat](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/features/reportes.md) con conjuntos de datos declarados, y descarga. No encontré una pantalla general con gráficos, solapas y PDF. | Adaptar. La ficha de pantalla debería apoyarse en los conjuntos ya declarados: dos motores darían dos totales distintos |
| **Solapas, tocar para filtrar y abrir una fila** · AB-456 | Una pantalla, un permiso y una lectura para varias preguntas. Tocar un total o una barra filtra. Lo vencido va en rojo **y rayado**. Un dato que falta dice «Sin dato», nunca cero. [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/69d7bd515) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/a98d5712). | No encontré equivalente. | Aplica si entran los reportes |
| **El reporte aparece solo en el menú de su área** · AB-455 | No hay un menú «Reportes». Si el área se llama igual que una carpeta de formularios, comparten la entrada. [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/9a1f0a45f) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/1d027f63). | Hay carpetas en el menú y un orden acordado para la Administración. | Adaptar |

## 3. Asistente

| Tema | Qué se hizo acá | Qué hay en el destino | Sugerencia |
| --- | --- | --- | --- |
| **Preguntar cualquier cosa a la base externa** · AB-352 | La IA explora tablas, escribe la consulta, la corrige y contesta. El servidor sólo deja pasar **un `SELECT` validado** sobre objetos descritos en ese turno, con una cuenta de sólo lectura y un permiso propio (`externaldatabases.query`). Desde Inicio y desde WhatsApp con cuenta vinculada. [Reglas](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/features/bases-externas.md#consultas-personales), [validación](https://github.com/ezeellena2/ArquitecturaBase/commit/35308d111) y [permisos al entregar](https://github.com/ezeellena2/ArquitecturaBase/commit/a73c424a8). | Lo contrario: constructor declarativo, sin SQL libre. | [Choque 1](#6-choques-con-decisiones-del-destino) |
| **SQL MCP Server de Microsoft** | Se probó y se retiró. El acceso directo desde el motor lo reemplazó. [ADR 0052](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0052-piloto-sql-mcp-server.md) y [0053](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0053-sql-mcp-en-la-replica-de-la-api.md). | [P0](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/plans/inteligencia-artificial/etapas/ia-p0-preparacion/spec.md) va a comparar DAB, el constructor y Text-to-SQL restringido. | Aplica como experiencia para P0 y K0 |
| **Respuestas de consultas en la bandeja** · AB-434 | El operador sólo las ve si él también puede consultar. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/e7cecc570). | P6 propone no mandar filas por WhatsApp en modo estricto. | Aplica como caso de P6 |
| **Contestar sin caso** · CO4-B | Se quitó «Cualquier otra cosa». Lo que no entra en un caso se contesta con lo que haya o se dice en qué puede ayudar. Deriva si la persona lo pide o si está configurado. Una falla técnica no deriva (AB-432). [Sin caso](https://github.com/ezeellena2/ArquitecturaBase/commit/55bc3677e), [pedir más detalle](https://github.com/ezeellena2/ArquitecturaBase/commit/50aec3b5c) y [falla técnica](https://github.com/ezeellena2/ArquitecturaBase/commit/db321f5ea). | Lo que no puede contestar [deriva](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/features/asistente-whatsapp.md), también cuando falla la IA. Conserva «Cualquier otra cosa» en los textos. | [Choque 2](#6-choques-con-decisiones-del-destino) |
| **Mensajes con dos cosas a la vez** | Un «hola» o un «gracias» no hace perder la pregunta que viene al lado. [Saludos](https://github.com/ezeellena2/ArquitecturaBase/commit/c4bc138b2) y [lo demás](https://github.com/ezeellena2/ArquitecturaBase/commit/abebca150). | Admite de 1 a 3 acciones y un formulario va solo. Probar un saludo junto con una pregunta y un formulario. | Comprobar |
| **Archivos que llegan junto con otra cosa** | Quedan en Documentos recibidos. No se guarda el de quien no puede cargar. Un comprobante repetido dice «ya llegó», no «ya se cargó». [Recibidos](https://github.com/ezeellena2/ArquitecturaBase/commit/945bc7828), [sin permiso](https://github.com/ezeellena2/ArquitecturaBase/commit/63711a80d) y [repetido](https://github.com/ezeellena2/ArquitecturaBase/commit/7878257b5). | Tiene documentos por WhatsApp. No revisé estos tres casos. | Comprobar |
| **«Escribiendo…» en WhatsApp** · AB-437 | Aparece mientras el asistente prepara la respuesta. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/91c0c6cd8). | No encontré `typing_indicator`. | Aplica |
| **Conectar Claude a la aplicación** | El servidor MCP acepta clientes con permiso delegado de una persona (OAuth con PKCE), un alcance y un recurso fijos. [Autorización](https://github.com/ezeellena2/ArquitecturaBase/commit/905302004), [recursos](https://github.com/ezeellena2/ArquitecturaBase/commit/1247a82c8) y [reglas](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/features/mcp.md). **Falta la prueba real desde Claude.** | Usa credenciales por organización. P5 prevé la delegación y espera su comprobación. | Adaptar: el permiso tiene que fijar organización y empresa |
| **Cliente MCP** · AB-386 | Parámetros anidados, versión 2025-06-18 del protocolo y motivo por el que una herramienta pide revisión. [Esquemas](https://github.com/ezeellena2/ArquitecturaBase/commit/60ecaff55), [motivo](https://github.com/ezeellena2/ArquitecturaBase/commit/bc70b52e7) y [pantalla](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/06ab313c). | KAN-476, pendiente. | Aplica al programarlo |
| **OpenRouter, costos y cuota** | Catálogo público de modelos, comparador, gasto real por proveedor y cuota diaria configurable. El gasto se lee aparte para no frenar la tabla (AB-441). [OpenRouter](https://github.com/ezeellena2/ArquitecturaBase/commit/bdac2e1bc), [costos](https://github.com/ezeellena2/ArquitecturaBase/commit/d0d6b3188), [lectura aparte](https://github.com/ezeellena2/ArquitecturaBase/commit/dfd1f7550) y [cuota](https://github.com/ezeellena2/ArquitecturaBase/commit/a1179fba9). | P2 ya prevé OpenRouter con destinos y modelos permitidos. | Adaptar: separar clave y gasto de Plataforma y de cada organización |
| **Cuánto pesa cada paso** · AB-433 | Se registran bytes y tokens por paso y qué límite cortó el turno. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/033ac6412). | No encontré equivalente con ese detalle. | Aplica |
| **Examen del asistente** | Guarda las respuestas y sigue si un caso falla o el modelo se niega. [Guardar](https://github.com/ezeellena2/ArquitecturaBase/commit/018da1e02) y [seguir](https://github.com/ezeellena2/ArquitecturaBase/commit/7637ab589). | Tiene calificación propia. Comparar esos dos comportamientos. | Comprobar |

**Al publicar un cambio de capacidades.** Acá se hizo en dos pasos: primero una versión que *lee* la capacidad nueva y después otra que la *ofrece*. Así un turno empezado no se rompe al convivir dos versiones. Sirve igual allá.

## 4. Formularios, bases externas y plataforma

| Tema | Qué se hizo acá | Qué hay en el destino | Sugerencia |
| --- | --- | --- | --- |
| **Emoji en formularios y catálogos** | Además de las carpetas, y también en los mensajes de WhatsApp. Si otra persona lo cambió, avisa con 409. [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/6779d7f00) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/a2f2cb42). | Las [carpetas ya lo tienen](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/features/formularios-carpetas.md), con `EmojiField`. No lo encontré en formularios ni catálogos. | Aplica: la pieza ya existe |
| **Planilla que no espera a nadie** | Las filas quedan para el equipo en lugar de perderse. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/03d315b57). | No revisé el caso. | Comprobar |
| **Prueba de conexión de SQL Server** | `tempdb` se revisa sin recorrer su catálogo, porque la prueba quedaba trabada detrás de otras sesiones (AB-371). El certificado admite 16 KiB y borrar exige la revisión vista. [tempdb](https://github.com/ezeellena2/ArquitecturaBase/commit/afbf08818) y [revisiones](https://github.com/ezeellena2/ArquitecturaBase/commit/342905cdf). | KAN-477, en K0. | Aplica: sumar el bloqueo de `tempdb` a los ensayos |
| **Lecturas fijas de un módulo** · AB-442 | Un módulo lee otra base con consultas propias, escritas en el código. La IA no participa. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/8fe8ca80f). | D3 no lo contempla con ese nombre. | Adaptar, si hay un reporte con datos externos |
| **Mensajería y reposo** | RabbitMQ con calendario por eventos reemplazó a Wolverine. Después se fijó una regla más dura: sin gente usando la app, nada se despierta solo, tampoco un reloj de adentro de una librería. [ADR 0050](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0050-rabbitmq-y-calendario-por-eventos.md), [ADR 0058](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0058-nada-se-despierta-solo-sin-gente.md) y [cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/0c376197b). **Quedan desvíos en nuestro código.** | [ADR 0083](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/decisions/0083-transporte-rabbitmq.md) ya cubre RabbitMQ. Hangfire todavía consulta cada 30 y 60 segundos ([opciones](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/src/ArquitecturaBaseMultitenant.Application/Configuration/Background/ScheduledJobOptions.cs)). | Adaptar. Con muchas organizaciones casi siempre hay alguien usando la app: medir si el ahorro lo justifica |
| **Código privado por empresa** | Una carpeta por empresa en un repo privado, encendida sólo en su instalación. [ADR 0048](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0048-codigo-propio-de-cada-empresa.md) y [guía](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/guides/codigo-propio-de-una-empresa.md). | KAN-808 debe clasificar esas extensiones antes del pase de clientes. | Probablemente no, como mecanismo. Sí como inventario |
| **ARCA de un sector** | Los servicios oficiales van en la base, apagados; el cálculo propio, afuera. [ADR 0057](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0057-servicios-de-arca-de-un-sector.md). Sin programar. | ARCA pendiente. | Aplica como regla |
| **Administración separada por tema** | Los accesos se agrupan por asunto. [Cambio](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/1f7778e3). | Tiene su propio orden de menú, ya acordado. | Probablemente no |
| **Estado de la conexión de WhatsApp** · AB-361 | La pantalla muestra lo último que contestó Meta y vuelve a preguntar sólo a pedido. [Back](https://github.com/ezeellena2/ArquitecturaBase/commit/2ce27f9ec) y [front](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/91b016da). | No lo revisé, y allá se multiplica por la cantidad de números. | Comprobar |
| **Motivo de cada respuesta a pedido** | En la bandeja se despliega por qué cada respuesta del asistente fue así, sin ocupar lugar siempre. [Cambio](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/6eb48b28). | No lo revisé. | Comprobar |
| **Qué queda de una persona** · AB-17 | Una tabla dice qué dato queda, dónde y hasta cuándo después de una baja. [Tabla](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/features/administracion.md). | «Exportar mis datos» (KAN-65) y el borrado de cuentas tienen reglas propias. | Aplica como lista de control |
| **Límite de complejidad** | Una función de más de 25 caminos no compila. Los archivos viejos están exceptuados en una lista. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/1e227bebc). | [CA1502 en 50](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/CodeMetricsConfig.txt). | Adaptar: bajarlo por etapas, con lista de excepciones |
| **Integración repartida en partes** · AB-439 | Seis partes según lo que tardó cada clase. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/d0d877c40). | El [CI](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/.github/workflows/ci.yml) ya reparte por tiempo medido. | Ya está |
| **Aviso de seguridad de YamlDotNet** | Versión 18.1.2. [Cambio](https://github.com/ezeellena2/ArquitecturaBase/commit/5cc1cd1a5). | Tiene la misma versión. | Ya está |

## 5. Lo que el 22 decía y cambió

| El 22 decía | Ahora |
| --- | --- |
| Carga conversacional con E6 abierta | [Terminada](https://github.com/ezeellena2/ArquitecturaBase/commit/d715626d3) el 21/12 y [disponible](https://github.com/ezeellena2/ArquitecturaBaseFront/commit/ddab8cec). El piloto con uso real sigue pendiente. Dato para la decisión 317. |
| RabbitMQ y los ADR 0049 y 0050, sólo locales | Publicados. El 0058 reemplaza al 0049. |
| Extensiones privadas, con integración pendiente | [Armado](https://github.com/ezeellena2/ArquitecturaBase/commit/145319a59) y [encendido](https://github.com/ezeellena2/ArquitecturaBase/commit/920a11190) publicados. |
| Consultas de Inicio a bases externas en estudio | Programadas, con el camino descrito en la sección 3. |
| Salida de red restringida como control de las bases externas | Se decidió **no** restringirla acá. No trasladar esa decisión: en el destino la red es compartida entre organizaciones. |

## 6. Choques con decisiones del destino

Acá se eligió distinto. Ninguno se resuelve copiando.

1. **La IA escribe SQL.** El destino lo prohíbe en la [ADR 0074](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/decisions/0074-ia-integral-reportes-y-mcp.md) y en [D3 de KAN-477](https://github.com/ezeellena2/ArquitecturaBaseMutitenant/blob/fc6931873e0c77485f9af5d395e322dd74c595df/docs/plans/integraciones/bases-externas-por-tunel/plan.md). Acá funciona porque la base es de un solo cliente y quien puede consultar alcanza todo lo que lee la cuenta SQL. Allá una base puede ser compartida entre empresas y un `SELECT` correcto puede leer la partición de otra. Validar la sentencia no alcanza para separarlas. P0 ya prevé comparar esta alternativa: nuestra experiencia entra como evidencia, no como decisión.
2. **No derivar.** El destino promete que nadie queda sin respuesta y por eso deriva, incluso si falla la IA. Acá se deriva mucho menos. Se puede tomar una parte, como contestar en qué puede ayudar, y conservar la derivación por falla.
3. **Un reporte por pantalla.** Allá el motor nació para el chat. Sumar el nuestro al lado duplicaría cálculos y permisos.
4. **Código de un cliente.** Con una sola aplicación para todas las organizaciones, encender código privado de una de ellas necesita otra decisión.

## 7. Diseño o trabajo en curso

Nada de esto está para traspasar todavía. Se anota para que no se diseñe dos veces.

| Tema | Estado |
| --- | --- |
| Límites entre canal, asistente y conocimiento | [ADR 0059](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0059-limites-entre-canal-asistente-y-conocimiento.md) aceptado. La reorganización del motor está en curso y es local. No cambia lo que ve la persona. |
| Conocimiento del negocio: diccionario, glosario y consultas verificadas | [Plan](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/plans/2026-12-17-ab-352-herramientas-del-asistente.md), sin programar. Espera a la reorganización. Comparar con «Proponer y aprobar definiciones» de P6. |
| Ordenar los casos con etiquetas (CO1-E) y Soporte como caso (CO2-C) | [Diseño elegido](https://github.com/ezeellena2/ArquitecturaBaseFront/blob/afc439c53824b8b1cfd22231e00bb618fae107e0/docs/design/asistente-casos.md), sin programar. |
| Circuitos: casos de varios pasos, en lista y diagrama | [ADR 0056](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0056-piezas-y-recorridos-en-un-diagrama.md) propuesto. En pausa. |
| Correo de cada empresa | [ADR 0054](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/decisions/0054-casilla-de-correo-de-cada-empresa.md) aceptado, sin programar. Allá N3 y la decisión 282 definen quién figura como remitente. |
| Mandar y repetir reportes, y consultarlos desde el asistente | [Etapas que siguen](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/specs/2026-12-22-filtrar-exportar-y-enviar-design.md), sin programar. |
| Límites de uso de la IA (LU1-A) | [Tablero elegido](https://github.com/ezeellena2/ArquitecturaBaseFront/blob/afc439c53824b8b1cfd22231e00bb618fae107e0/docs/design/limites-de-uso-ia.md), sin programar. |
| Notificaciones | [Diseño](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/specs/2026-12-15-notificaciones-design.md) y una [guía para evaluar un aviso](https://github.com/ezeellena2/ArquitecturaBase/blob/c3ca5d66c8ebcb8ed2b4b67b094326e0ece562ea/docs/guides/evaluar-un-aviso.md). El destino está más avanzado: sólo mirar la guía. |

## 8. Contratos y pruebas de referencia

Las clases se buscan por nombre en `tests/` y los archivos del front, en `src/`. Las expectativas del destino salen de sus propios DTO y OpenAPI.

| Flujo | Entrada y efecto en origen | Pruebas de referencia |
| --- | --- | --- |
| Ver y exportar un reporte | `GET /api/reports` y `GET …/{clave}`. `POST …/{clave}/search`, `record`, `preview` y `export`. Exportar sin ver no abre nada. | `ReportsEndpointsTests`, `ReportExportServiceTests`, `ReportPdfRendererTests`, `WorkbookWriterTests`, `TabbedReportSourceTests`, `ReportPage.test.tsx`, `ReportTabs.test.tsx`, `ReportExportDialog.test.tsx` |
| Reporte en el menú | La ficha dice el área. Sin reportes instalados, el front no pregunta. | `Sidebar.reports.test.tsx`, `reportMenuNavigation.test.ts` |
| Filtrar con varias opciones | `?state=A&state=B`, hasta 50 valores. | `FilterBar.test.tsx`, `ResponseFilterBar.test.tsx` |
| Consultar la base externa | Un `SELECT` validado, con la conexión fija durante el turno. | `ExternalSqlGuardTests`, `ExternalQueryHomeTests`, `ExternalDatabaseSqlServerTests` |
| Autorizar un cliente MCP | Permiso delegado por cuenta, alcance y recurso. | `McpAuthorizationTests`, `McpPublishedReadServiceTests` |
| Mostrar «Escribiendo…» | Se pide a Meta mientras corre el turno. | `WhatsAppTypingIndicatorTests`, `WhatsAppTypingClientTests` |
| Cambiar un emoji | Lleva el valor visto; si cambió, 409 `Forms.Icon.Changed`. | `FormItemIconHttpTests`, `FormIconTests`, `EmojiField.test.tsx` |
| Aprobar una respuesta corregida | Queda afuera quien fijó valores en cualquier versión. | `FormApprovalServiceTests`, `FormApprovalHttpTests`, `FormResponseApprovalHttpTests` |

## 9. Preguntas para el titular

Se contestan en el otro proyecto. La numeración sigue la de los traspasos anteriores.

- **100.** ¿Los filtros de los listados aceptan varias opciones? *Recomendación: sí, en una entrega propia y antes de sumar listados.*
- **101.** ¿Hay reportes en pantalla, además de por chat? *Recomendación: sí, sobre los conjuntos de datos que ya existen.*
- **102.** ¿Se mantiene la prohibición de que la IA escriba SQL? *Recomendación: sí, hasta que P0 y K0 comparen las alternativas con bases compartidas.*
- **103.** ¿Qué hace el asistente cuando no sabe? *Recomendación: decir en qué puede ayudar y ofrecer una persona. Conservar la derivación cuando falla la IA.*
- **104.** ¿Se suma el emoji a formularios y catálogos? *Recomendación: sí.*
- **105.** ¿Rige allá «nada se despierta solo»? *Recomendación: medir primero.*
- **106.** ¿Qué pasa con el código propio de un cliente cuando pasa al multitenant? *Recomendación: clasificarlo en KAN-808, pieza por pieza: función común, configuración o descarte.*
- **107.** ¿Se baja el límite de complejidad de 50 a 25? *Recomendación: por etapas.*

## 10. Prompt para el chat guía del multitenant

```text
Vamos a revisar el traspaso 23 de ArquitecturaBase. Está en
../ArquitecturaBase/docs/plans/2026-12-28-traspaso-multitenant.md. Leelo entero.

Es un insumo, no una orden: la columna «Sugerencia» es una opinión y qué entra lo decido yo.

1. Leé AGENTS.md, docs/guides/nuevo-desarrollo.md, docs/plans/plan-de-desarrollo.md y el
   traspaso 22 con sus decisiones 317 a 324. No reabras lo ya decidido.
2. Empezá por la sección 1. Comprobá cada falla en el main actual de los dos repos. Decime
   cuáles existen, con el archivo y la prueba que lo demuestra. Primero, quién puede aprobar
   una respuesta corregida dos veces. No arregles nada todavía.
3. Para el resto, armá una tabla con cada tema: ya está, conservar lo nuestro, adaptar,
   dejar para una etapa que ya existe o descartar. En cada uno, el motivo y qué cambia por
   organización, empresa, Plataforma, Personal y permisos. Donde el traspaso dice «no
   encontré» o «no lo revisé», revisalo vos.
4. Mostrame los choques de la sección 6 por separado, con las opciones y tu recomendación.
5. Haceme las preguntas 100 a 107 de a una. Mostrame un tablero si cambia una pantalla.
6. Con mis respuestas, registrá las decisiones con la numeración que siga y actualizá los
   planes que ya existen antes de crear otros. No programes ni crees tickets hasta que lo
   apruebe. No modifiques los repos de ArquitecturaBase.
```
