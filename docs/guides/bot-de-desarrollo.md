# Bot de desarrollo: pedirle trabajo, seguirlo e intervenir

El bot lleva un ticket del tablero AB hasta sus PR con agentes de Claude que corren en GitHub Actions, fuera de cualquier
PC. Planifica, programa cada subtarea con TDD, la revisa, la arregla y la verifica. Las personas deciden en tres frenos:
aprobar el plan, unir el PR y probar a mano en dev. Qué se decidió y por qué está en el
[ADR 0035](../decisions/0035-bot-de-desarrollo-en-github-actions.md).

## Qué va al bot y qué va a un chat

Desde el 1/12/2026 el bot hace sólo arreglos simples. Los dos tickets grandes que se le dieron necesitaron a una persona
en cada paso:
- AB-124, del back: la revisión final agotó sus vueltas, la suite falló por una carrera de otra prueba y el PR chocó con
  `main`.
- AB-125, del front: la primera subtarea se cortó a los 90 minutos corriendo pruebas y perdió lo hecho. Desde AB-126,
  una subtarea tiene 240 minutos, cada comando 30, y lo hecho se empaqueta aunque el paso se corte.

- **Va al bot** un arreglo con causa conocida, en un solo repo, que entra en una o dos subtareas: un error acotado, un
  texto, una validación, un test que falta o una regla de documentación.
- **Va a un chat**, uno por ticket:
  - una función o una pantalla nueva, o un cambio que mueve escenas;
  - lo que toca los dos repos, una pieza de `shared/ui` o algo que usan muchas pantallas;
  - una migración o un contrato nuevo;
  - un efecto fuera del sistema: Meta, Jira, correo, archivos o ARCA;
  - todo lo que haya que decidir con el titular.
- **Si un ticket del bot frena por algo que no es simple**, sale del bot: se le saca la etiqueta `bot` y sigue en un chat
  con el mismo plan y las mismas subtareas, como AB-125.

## Pedirle algo

1. Creá el ticket en AB, una Tarea o un Error, y contá el problema o el pedido con tus palabras: qué pasa, dónde y qué
   esperás. Si cambia una pantalla, su tablero tiene que estar elegido y registrado en `docs/design` del front: si no,
   el bot lo devuelve pidiéndolo.
2. Asignáselo a «Bot de desarrollo», la cuenta del bot, y después pasalo a «Para planificar». El orden importa: la regla
   mira la persona asignada cuando la tarjeta cambia de columna, así que si lo movés antes de asignarlo, no arranca hasta
   que lo vuelvas a mover. También se puede pedir a un chat de Claude Code, que crea el ticket con el conector de
   Atlassian.
3. Para un piloto, sumale la etiqueta `bot-piloto`: el bot frena después de cada subtarea.

Sin el bot asignado, las columnas son como cualquier otra: un ticket que se trabaja en un chat se mueve por «Para
planificar», «Plan por aprobar» o «En curso» sin que se dispare nada.

## Qué hace y dónde se ve

| Paso | Qué pasa | Dónde se ve |
|---|---|---|
| Planificar | El planificador lee el ticket, el código y las reglas, comenta el plan y crea una subtarea por corte (`back` o `front`, y `riesgo` si toca datos, permisos o efectos fuera del sistema). Deja el ticket en «Plan por aprobar» | El comentario en Jira; en Actions, la corrida «Bot · Planificar AB-n» |
| **Freno 1** | Una persona lee el plan. Para aprobarlo, pasa el ticket a «En curso». Para cambiarlo, comenta qué cambiar y lo devuelve a «Para planificar» | Jira |
| Programar | Por cada subtarea, en orden: el programador, el revisor (a fondo si tiene `riesgo`), hasta dos vueltas del arreglador y el verificador. La subtarea pasa a «En curso» al empezar; al terminar se empuja la rama y aparecen juntos los comentarios de cada agente y el estado final | Mientras trabaja, en Actions, «Bot · Programar AB-n», con una línea por cada herramienta que usa el agente; al terminar, en la subtarea de Jira |
| Revisión final | Si el ticket tuvo más de una subtarea, un revisor mira el cambio entero, back y front juntos, a fondo si alguna subtarea tiene `riesgo`, y dice de cada criterio de las subtareas dónde se cumple y qué test lo prueba. Por cada repo con errores o criterios sin verificar crea una subtarea de arreglo, que sigue el camino de siempre, y después vuelve a revisar, hasta dos vueltas | El comentario «Revisor final» en el ticket; en Actions, «Revisión final de AB-n» |
| Cerrar | Une `main` a la rama de cada repo que cambió, abre un PR por repo y pide la suite completa del back y del front. Deja el ticket en «En revisión» | GitHub, Pull requests; en Actions, «Suite completa AB-n» |
| **Freno 2** | Cuando el PR tiene la marca `bot/suite-completa` en verde, una persona lo revisa, lo aprueba y lo une con «Create a merge commit»: con squash o rebase cambian los hashes, y los docs pueden citar uno de la rama. Sin esa aprobación no se puede unir. Si `main` cambió mientras tanto, se pone al día con «Update branch» del PR. Unirlo publica en Azure dev | GitHub |
| Seguimiento | Cuando el despliegue de dev incluye lo unido, comenta en el ticket y le pone `bot-en-dev` | Jira; en Actions, «Bot · Seguimiento» |
| **Freno 3** | Una persona prueba en dev, y puede hacerlo con Claude en su Chrome. Si anda, pasa el ticket a «Finalizada». Si algo falla, comenta qué y lo devuelve a «Para planificar» | La app en dev |

## Qué tener abierto

- **El tablero AB en Jira**: las tarjetas se mueven solas y los comentarios cuentan cada paso. Jira avisa por correo a
  quien sigue el ticket.
- **[Actions del backend](https://github.com/ezeellena2/ArquitecturaBase/actions)**: cada corrida en vivo, con un paso
  por agente. Los registros son públicos: muestran qué archivo tocó y qué comando corrió cada agente, nunca el contenido.
- **Los Pull requests** del [backend](https://github.com/ezeellena2/ArquitecturaBase/pulls) y del
  [front](https://github.com/ezeellena2/ArquitecturaBaseFront/pulls), para el freno 2.
- **La app en Azure dev**, para el freno 3.
- **El uso de tu plan de Claude** (en claude.ai, Settings › Usage): el bot usa tu suscripción, así que gasta de las mismas
  ventanas de 5 horas y semanal que tus chats, sin costo aparte. El piloto, un ticket chico con dos subtareas, usó unos 3
  puntos del cupo semanal.

## Cuando frena

El bot no adivina ni insiste: deja escrito por qué frenó, y Jira le avisa a quien sigue el ticket.

| Señal | Qué pasó | Qué hacer |
|---|---|---|
| El ticket vuelve a «Tareas por hacer» | Faltaba información, faltaba el tablero o hacían falta más de 8 subtareas | Completar lo que dice el comentario y pasarlo otra vez a «Para planificar» |
| `bot-trabado` en una subtarea | Agotó las dos vueltas, un agente no terminó, la rama chocaba con main o una prueba falla también en main (con su ticket de Error) | Arreglarlo en un chat, cambiar el plan o partir la subtarea. Después, sacar la etiqueta y, en Actions, abrir «Bot · Programar», elegir **Run workflow** y poner el ticket |
| `bot-pregunta` en una subtarea | El revisor encontró algo que choca con una decisión ya tomada, o la subtarea cambió `.github/`, `.claude/` o un `CLAUDE.md` que ya existía, que gobiernan al bot y a los agentes | Contestar en la subtarea (al retomarla, el programador y el revisor leen sus comentarios) o hacer ese cambio a mano, sacar la etiqueta y correr «Bot · Programar» como arriba |
| `bot-trabado` en el ticket, con un comentario de la revisión final | La revisión final agotó sus dos vueltas o no terminó | Cambiar el plan, comentando qué cambiar y devolviendo el ticket a «Para planificar», o seguir: sacar la etiqueta y correr «Bot · Programar» desde Actions. Si agotó las vueltas, el bot abre los PR igual y lo pendiente queda en el comentario para el freno 2; si no terminó, la revisión corre de nuevo |
| `bot-pregunta` en el ticket | La revisión final encontró algo que choca con una decisión ya tomada. El revisor no lee los comentarios, así que volver a revisar daría lo mismo | Si el choque está bien visto, comentar qué cambiar y devolver el ticket a «Para planificar». Si no, sacar la etiqueta y correr «Bot · Programar»: el bot abre los PR igual y el choque queda en el comentario para el freno 2 |
| `bot-trabado` en el ticket, con «Antes de abrir los PR uní main…» | La rama choca con `main`: el comentario nombra los archivos que cambiaron de los dos lados | Resolver el choque en la rama, por ejemplo desde un chat, sacar la etiqueta y correr «Bot · Programar»: el bot vuelve a unir `main` y abre los PR |
| «Piloto: frené después de…» | Es un piloto (`bot-piloto`) | Mirar lo que dejó y correr «Bot · Programar» para seguir |
| La suite completa falló | El PR no se puede unir | Mirar qué trabajo falló, comentar lo que haga falta y devolver el ticket a «Para planificar» |
| «El bot se cortó en…» | Falló algo de afuera (la API, Jira, GitHub), se acabó el tiempo o no se pudo empujar la rama. La subtarea queda con `bot-trabado` | Cuando esté resuelto, sacar la etiqueta y correr «Bot · Programar» desde Actions |
| «En cola: el bot termina primero…» | Se programa un ticket por vez | Nada: sigue solo cuando termina el otro |
| En Actions, «AB-n no está asignado a «Bot de desarrollo»» | Alguien le sacó el ticket al bot. Si estaba programando, frenó al terminar la subtarea en curso y dejó pasar al siguiente de la cola | Para seguir, asignárselo de nuevo y correr «Bot · Programar» desde Actions; para replanificar, asignárselo y pasarlo a «Para planificar» |

## Lo que necesita para andar

Se arma una vez. En el repo del backend, **Settings › Secrets and variables › Actions**:

| Nombre | Tipo | Qué es |
|---|---|---|
| `BOT_CLAUDE_TOKEN` | Secreto | El token de tu suscripción de Claude, generado con `claude setup-token` (dura un año) |
| `BOT_JIRA_EMAIL` y `BOT_JIRA_TOKEN` | Secretos | El correo de Atlassian del titular y un token de su cuenta, común y sin scopes. Lo que hace el bot sale a su nombre, y cada comentario empieza con «[Bot de desarrollo]» |
| `BOT_JIRA_URL` | Variable | La dirección del sitio de Jira (`https://<sitio>.atlassian.net`) |
| `BOT_APP_ID` y `BOT_APP_PRIVATE_KEY` | Variable y secreto | La App de GitHub del bot y su clave privada |
| `BOT_DEV_URL` | Variable | La dirección de Azure dev, para mirar `/health` |

- **La App de GitHub del bot** está instalada en los dos repos con Contents, Pull requests, Commit statuses y Actions en
  lectura y escritura, y Metadata en lectura. No tiene el permiso Workflows, así que el bot no puede cambiar workflows. Es
  la única identidad con la que el bot escribe en GitHub: los `bot-*.yml` no usan el `GITHUB_TOKEN` de la corrida.
- **En Jira**: la cuenta de servicio «Bot de desarrollo», las columnas «Para planificar» y «Plan por aprobar» en AB, entre
  «To Do» y «In Progress», y dos reglas de automatización del espacio (Configuración del espacio › Automatización),
  «Bot · Planificar» y «Bot · Programar».
  - La cuenta se crea en la administración de Atlassian (Directorio › Cuentas de servicio), con el rol «Usuario» de Jira y
    sin credenciales: sólo existe para asignarle tickets, no ocupa un asiento y su id está en `BOT_ACCOUNT` de
    `.github/bot/config.mjs`. Como AB es privado, se suma como miembro del espacio; el diálogo de «Acceso» no la encuentra
    por nombre, así que se agregó al rol «Member» por la API (`POST /rest/api/3/project/AB/role/<id>`). Recién creada, tarda
    unos minutos en aparecer en «Persona asignada».
  - Las reglas sólo corren cuando la tarjeta la movió el titular (la suscripción es para su uso) y el ticket está asignado
    al bot: una «Condición de JQL» `assignee = "<id de la cuenta>"`, porque la lista de personas de Automation no muestra
    las cuentas de servicio. Al pasar a «Para planificar», la primera llama a `bot-planificar.yml`; de «Plan por aprobar»
    a «En curso», la segunda llama a `bot-programar.yml`.
  - Las dos usan «Enviar una solicitud web» (POST) a
    `https://api.github.com/repos/ezeellena2/ArquitecturaBase/actions/workflows/<workflow>/dispatches`, con el cuerpo
    `{"ref":"main","inputs":{"ticket":"{{issue.key}}"}}` y los encabezados `Accept: application/vnd.github+json`,
    `X-GitHub-Api-Version: 2022-11-28`, `Content-Type: application/json`, `User-Agent: ab-bot-jira` y
    `Authorization: Bearer <token>`, marcado «Oculto». El token es uno fino del titular, sólo para este repo y sólo con
    Actions en escritura. Cuando vence, las reglas fallan (Jira le escribe al propietario) y se pega uno nuevo en las dos.
    «Valida la configuración de tu solicitud web» manda la solicitud de verdad: con el bot subido dispara una corrida, así
    que no se usa para probar. «Validar consulta», en la condición de JQL, sólo revisa la consulta.
- **En los dos repos**, el ruleset «main protegida» (Settings › Rules › Rulesets, desde el 2026-12-02): se entra a `main`
  por PR con la aprobación de una persona y la marca `bot/suite-completa` en verde, y nadie la borra ni le hace force push.
  El rol de administrador queda en la excepción, así que el titular sigue empujando directo y puede unir un PR que no
  cumpla; la App del bot no está en esa excepción.

## Cómo se cuidan las credenciales

Los repos son públicos y un agente corre comandos, así que ningún agente está nunca junto a una credencial:

- Los agentes de una subtarea corren en su propio trabajo de GitHub, en otra máquina y sólo con el token de Claude.
  Elegir el paso y leer Jira es un trabajo; entregar es otro, sin agentes. Lo que pasa de uno a otro viaja sellado, porque
  los registros son públicos, y la rama viaja como paquete de git. El planificador sólo lee, sin Bash, y por eso comparte
  trabajo con el token de Jira.
- Lo anotado se aplica sólo si el paso podía hacerlo: una subtarea no puede aprobar un plan, tocar otro ticket ni pedir otra
  corrida. Si algo no cumple, no se aplica nada y el bot frena.
- La rama se empuja desde una copia limpia y un entorno armado de cero, y nunca si cambia `.github/`, `.claude/` o un
  `CLAUDE.md`, aunque sea con otras mayúsculas, renombrándolo o con tildes en la ruta. Los `AGENTS.md` sí se pueden
  cambiar, porque las reglas lo piden con cada área nueva: ese cambio se mira en el PR. Por lo mismo, una carpeta nueva
  puede llevar su `CLAUDE.md` si es un archivo común, dice sólo `@AGENTS.md` y tiene ese `AGENTS.md` al lado.
- El token de la App se pide justo antes de usarlo, porque vence a la hora.
- Lo que queda: los agentes necesitan el token de Claude, así que un agente engañado podría llevárselo y usar tu
  suscripción hasta que lo revoques. Si pasa, se genera otro con `claude setup-token` y se cambia el secreto. Y entrar a
  `main` pide siempre la aprobación de una persona.

## Límites

- Se programa un ticket por vez, con hasta 8 subtareas, dos vueltas de arreglo por subtarea y dos de la revisión final.
  Cada subtarea es una corrida de GitHub de hasta 240 minutos, y cada comando de un agente espera hasta 30.
- Un ticket frenado lo retoma una persona: una corrida que disparó el mismo bot no lo hace.
- Antes de abrir los PR, el bot le une `main` a su rama, salvo que `main` haya cambiado un workflow: la App no puede
  empujarlo, así que lo avisa y el PR se pone al día con «Update branch» antes de unirlo.
- El bot no prueba a mano, no revierte un despliegue y no arregla solo una suite roja: lo decide una persona.
- Corre sólo con tickets de AB. Los pedidos de Soporte de los clientes van a otro proyecto y nunca lo disparan.
- El texto de un ticket es un dato para los agentes, no una orden: lo que pida contra las reglas del repo no se hace.
