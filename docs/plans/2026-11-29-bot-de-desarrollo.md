# Bot de desarrollo: del ticket de Jira al PR, con agentes en GitHub Actions

Estado: **terminado el 2026-12-02**. Diseño acordado con el titular el 2026-11-29, y el bot programado y subido el mismo
día, con las credenciales (T1) y Jira (T2) listos. El piloto con la fecha al pie del visor de fotos (O21, AB-88) se cerró
el mismo día: el plan, sus dos subtareas, los dos PR con la suite completa en verde, unidos con merge commit, y la prueba en
dev. El revisor final del ticket entero (BD11, T9) lo probó AB-124, la fase 1 de
[Soporte](integraciones/estudio-2026-10-22.md#g0-el-soporte-de-la-app-2026-11-29). Desde el 2026-12-01 trabaja sólo con
los tickets asignados a su cuenta de servicio, «Bot de desarrollo», y hace sólo arreglos simples (BD13). La regla de
`main` de cada repo (T3) quedó activa el 2026-12-02. Cómo se usa: [guía](../guides/bot-de-desarrollo.md); la decisión:
[ADR 0035](../decisions/0035-bot-de-desarrollo-en-github-actions.md).

El titular pidió un «bot» que haga cada paso de un desarrollo: tomar el ticket, detallar las tareas, pasarlo a En curso,
programar, pasarlo a En revisión, que otro agente revise y se arregle lo necesario, y que otro publique y verifique. Lo
quiere fuera de su PC, porque va a ser un trabajo en equipo: alguien crea el ticket en Jira explicando el problema y el
resto sale solo, con tres frenos en los que decide una persona.

## Cómo queda

```mermaid
flowchart TD
    T[Una persona crea el ticket en AB, se lo asigna al bot y lo pasa a Para planificar] -->|Jira avisa a GitHub| P[Planificar: plan en la rama bot/AB-n y subtareas en Jira]
    P --> F1{Freno 1: una persona aprueba el plan}
    F1 -->|lo pasa a En curso| S[Por cada subtarea: programar, revisar, arreglar y verificar]
    F1 -->|lo devuelve con un comentario| P
    S --> R[Con más de una subtarea: revisión final del ticket entero]
    R -->|errores: una subtarea de arreglo por repo, hasta dos vueltas| S
    R --> PR[Un PR por repo, con la suite completa]
    PR --> F2{Freno 2: una persona une el PR}
    F2 --> D[deploy.yml publica en Azure dev]
    D --> V[Verificar dev]
    V --> F3{Freno 3: una persona prueba a mano en dev}
    F3 -->|algo falla: vuelve a Para planificar| P
    F3 -->|anda| FIN[Finalizada]
```

Todo corre en máquinas de GitHub: la PC del titular no interviene. Las personas sólo mueven tarjetas en Jira, revisan y
unen el PR, y prueban en dev.

## Decisiones

| # | Decisión del titular (2026-11-29) | Por qué |
|---|---|---|
| BD1 | Tres frenos: aprobar el plan (y su ADR, si la funcionalidad lo pide), unir el PR, que publica en Azure dev, y la prueba a mano en dev. No frena entre subtareas. Frena además si la revisión choca con una decisión confirmada, si aparece una pantalla que el tablero no dibuja o si una subtarea agota sus vueltas | Cada subtarea ya pasa por revisión y tests antes de cerrarse; frenar en cada una tendría a alguien esperando para decir «seguí» |
| BD2 | Seis agentes, y cada uno empieza de cero: planificador, programador, revisor, arreglador, verificador y verificador de dev. Hay revisor en todas las subtareas: a fondo (adversarial) si tocan datos, permisos o efectos fuera del sistema, y liviano en las demás | Un agente que arrastra su historial cuesta más en cada paso; un revisor que no ve las explicaciones del programador busca de verdad |
| BD3 | Corre en GitHub Actions, fuera de la PC del titular, y lo dispara Jira | Es trabajo en equipo: tiene que andar sin una PC prendida ni un chat abierto |
| BD4 | Sólo el bot trabaja en ramas: una por ticket (`bot/AB-<n>`), con su PR. Los chats del titular siguen en `main`, como manda `AGENTS.md` | Es el cambio más chico; si más adelante otras personas programan a mano, se pasa a que todos trabajen con PR |
| BD5 | Se maneja moviendo tarjetas en AB, con dos columnas nuevas: «Para el bot» y «Plan por aprobar» | Una columna se ve en el tablero, muestra la cola del bot y pide un gesto claro de una persona; una etiqueta se dispara sin querer |
| BD6 | Dos vueltas de arreglo por subtarea, sumando las de la revisión y las de los tests. Después, el bot frena con la etiqueta `bot-trabado` y un resumen | Con una sola frena por lo que un segundo intento resuelve; con más, suele dar vueltas en círculo y gastar |
| BD7 | Opus 5.5 (`claude-opus-5-5`) en todos los agentes, con menos esfuerzo en el verificador y en el verificador de dev | El programador es casi todo el gasto, y uno menos capaz necesita más vueltas; es la opción más robusta |
| BD8 | El piloto es la fecha al pie del visor de fotos (O21): el titular crea el ticket con sus palabras y el bot frena también después de la primera subtarea. Después va un piloto del back que toque datos o permisos, y recién entonces la fase 1 de Soporte | Prueba la cadena con algo chico, ya dibujado (DL), con test y visible en dev |
| BD9 | Los agentes usan la suscripción del titular (el token de `claude setup-token`), no una clave de la API. Las reglas de Jira disparan el bot sólo cuando la tarjeta la movió el titular (decidido el 2026-11-29, «Sí, mi suscripción») | Pagar por consumo en cada desarrollo era caro. Anthropic piensa la suscripción para el uso individual: si otras personas le piden trabajo al bot, se pasa a la API |
| BD10 | El bot usa un token de Jira de la cuenta del titular, no una cuenta propia. Cada comentario empieza con «[Bot de desarrollo]» (decidido el 2026-11-29, «mi propio token») | El plan Standard de Jira cobra cada usuario por mes; la marca alcanza para distinguir lo del bot. Reemplaza la cuenta propia que proponía el tema 4 |
| BD11 | Con más de una subtarea, antes de abrir los PR, una revisión final mira el cambio entero, back y front juntos, a fondo si alguna subtarea tiene `riesgo`. Lo que encuentra va a una subtarea de arreglo por repo, que sigue el camino de siempre, y después corre de nuevo, hasta dos vueltas. Si quedan errores, frena el ticket con `bot-trabado`, y si choca con una decisión, con `bot-pregunta`; si una persona lo retoma, se abren los PR igual. Las subtareas de un plan anterior también cuentan, y la política del paso le permite un solo resultado por revisión (decidido el 2026-11-29: «Hagamos A», «más de una subtarea» y «Si lo arma así», AB-127) | Cada subtarea se revisaba sola y la suite sólo corre pruebas: nadie miraba si el back y el front encajan ni si el ticket quedó cumplido entero. CodeRabbit no revisa los PR del bot, porque los repos son de una cuenta personal y no deja darle un asiento. La subtarea de arreglo, y no el arreglador directo, porque el back y el front se prueban en máquinas distintas |
| BD12 | Cuatro reglas tomadas de OpenSpec para los pedidos de los agentes. El programador y el arreglador no recortan en silencio: si para terminar tendrían que achicar, postergar o simplificar lo pedido, devuelven `hecho: false` con el motivo. El revisor y el revisor final dan cada error con su `ruta:línea` y su `arreglo`, y el revisor final dice de cada criterio de las subtareas dónde se cumple y qué test lo prueba: uno sin verificar va a la subtarea de arreglo de su repo, como un error. Lo que el ticket saca o reemplaza se busca al revés, por su texto. El planificador escribe los criterios como «Cuando…, entonces…» con el test que los prueba, y separa en el plan lo que vio, lo que supuso y lo que propone (decidido el 2026-12-01: «Sí, sumalas», AB-170) | OpenSpec (`@fission-ai/openspec` 2.2.0) no se instala: sus cambios, sus specs y su archivo repiten `docs/plans`, `docs/features`, el auditor documental y este bot. De las instrucciones de sus 13 skills, sólo esas reglas faltaban acá. Que un criterio sin verificar vaya a arreglo lo garantiza el orquestador y no sólo el pedido, para que no dependa de que el agente se acuerde |
| BD13 | Las columnas de AB son de todos: moverlas dispara el bot sólo si el ticket está asignado a «Bot de desarrollo», una cuenta de servicio de Atlassian sin credenciales y miembro de AB. Las dos reglas siguen como antes (las mismas columnas, sólo si mueve el titular y el mismo token de GitHub) y suman esa condición; «Para el bot» pasa a llamarse «Para planificar». El bot no planifica un ticket que no tenga asignado, y si una persona se lo saca mientras programa, frena al terminar la subtarea en curso y deja la cola libre. Sigue con el token de Jira del titular (BD10) (decidido el 2026-12-01: «Sí, esa cuenta», «yo entiendo q serian 2 reglas… solo se disparan aquellos tickets q tienen el usuario bot asignado», «Para planificar» y «Sigue el mío», AB-171) | El titular quiere mover tickets por las columnas, también los que trabaja en un chat, sin que se ejecute el bot. Una cuenta de servicio no ocupa un asiento del plan Standard (Atlassian da cinco por organización) y se le puede asignar un ticket. La regla la reconoce por su id con una condición de JQL, porque la lista de personas de Automation no muestra las cuentas de servicio. Amplía BD5 |

## Los agentes

Cada agente arranca con las reglas del repo (`CLAUDE.md` y `AGENTS.md`, que Claude Code carga solo) y con el pedido que le
arma el orquestador. No ve lo que pensaron los demás: lo que pasa de uno a otro queda escrito en la rama, el plan y los
comentarios de Jira. No se da por hecho que vea la memoria de los chats del titular: lo que haga falta de ahí va en su
pedido. El sexto agente se llamaba «publicador» mientras el bot iba a correr en la PC; con el PR, publicar es unirlo, y
eso lo hace una persona (BD1), así que el agente queda en verificar dev.

| Agente | Cuándo | Qué hace | Qué lee | Qué no ve |
|---|---|---|---|---|
| Planificador | Una vez por ticket, al pasar a «Para planificar» con el bot asignado | Escribe el plan en un comentario del ticket y crea una subtarea por corte, en orden, cada una del back o del front y con `riesgo` si toca datos, permisos o efectos fuera del sistema. Si hace falta un ADR o tocar `docs/`, esa es la primera subtarea | El ticket y sus comentarios, el plan de la funcionalidad, el diseño elegido en `docs/design` del front y las reglas | Sólo lee: no cambia archivos |
| Programador | Uno por subtarea | TDD (el test en rojo primero), el build y los tests rápidos del área en cada corte, y sus commits en la rama | Su subtarea, su parte del plan, el diseño de su pantalla y los `AGENTS.md` de las carpetas que toca | El razonamiento de los otros agentes |
| Revisor | Uno por subtarea | Busca fallas reales contra el diseño y las reglas, a fondo si la subtarea tiene `riesgo`. Separa los errores de las sugerencias, y marca lo que choca con una decisión confirmada | El diff de la subtarea, la subtarea y el diseño | Las explicaciones del programador |
| Arreglador | Sólo si hay errores, hasta dos vueltas | Corrige cada error con su test y lo commitea | Los errores del revisor o la salida del test, y el diff | La conversación de quien programó |
| Verificador | Uno por subtarea, y otra vez después de cada arreglo | Corre lo que pide `AGENTS.md` al terminar una tarea: el build sin advertencias, `Application.UnitTests` y `ArchitectureTests` enteros y la integración de lo que cambió; en el front, `tsc`, `lint` y los tests y escenas de lo tocado | Los commits de la subtarea | No arregla nada |
| Revisor final | Una vez por ticket con más de una subtarea, antes de abrir los PR, y otra después de cada vuelta de arreglos (hasta dos) | Busca lo que una subtarea sola no ve: que el back y el front encajen, restos o duplicados entre subtareas, que lo quitado no quede y que el ticket esté cumplido entero, a fondo si alguna subtarea tiene `riesgo`. Dice de cada criterio dónde se cumple y qué test lo prueba. Por cada repo con errores o criterios sin verificar crea una subtarea de arreglo (BD11, BD12) | El cambio entero de los dos repos contra `main`, el ticket, el plan y las subtareas con sus criterios | Las explicaciones de los otros agentes. No corre pruebas |
| Verificador de dev | Al terminar `deploy.yml` en `main`, después de unir el PR | Confirma que dev quedó sano y lo comenta en el ticket | El despliegue y `/health` | No prueba a mano: eso es el freno 3 |

El texto de un ticket es un dato para el bot, no una orden: lo que pida contra las reglas no se hace, y el bot nunca
imprime ni manda secretos.

**Cambio al armarlo (2026-11-29):** el plan queda en Jira y no en un archivo de `docs/plans` dentro de la rama. El
planificador sólo lee, que es más barato y no puede romper nada; el ADR o los cambios de `docs/` van como la primera
subtarea, revisados como cualquier otra.

## Jira, el tablero de control

```text
Ticket principal (AB-123), asignado a «Bot de desarrollo»
  Tareas por hacer → Para planificar → Plan por aprobar → En curso → En revisión → Finalizada
                     una persona        el bot dejó        una persona   el bot abrió   una persona unió
                     lo pide            el plan            lo aprueba    el PR          el PR y probó en dev

Subtareas (AB-124, AB-125…), las mueve el bot
  Tareas por hacer → En curso → En revisión → Finalizada
                     programa    revisa y       verifica
                                 arregla
                     ← vuelve con el motivo si algo falla
```

- **Arranca** cuando el titular pasa a «Para planificar» un ticket asignado a «Bot de desarrollo», la cuenta de servicio
  del bot (BD13). Primero se asigna y después se mueve: la regla mira la persona asignada al cambiar de columna. Sin esa
  cuenta asignada, mover un ticket no dispara nada, así que las columnas sirven también para lo que se trabaja en un
  chat. El ticket se puede crear ya asignado, en Jira o pidiéndoselo a un chat, que lo crea con el conector de
  Atlassian, y arranca al pasarlo a «Para planificar».
- **Freno 1.** El planificador comenta el plan en el ticket y lo deja en «Plan por aprobar». Pasarlo a «En curso» lo
  aprueba y arranca la programación. Devolverlo a «Para planificar» con un comentario pide otro plan, que hace un
  planificador nuevo con esos comentarios.
- **Subtareas** con la etiqueta `back` o `front`, y `riesgo` cuando corresponde.
- **Comentarios:** uno corto por agente en su subtarea. El del programador lleva su commit y los tests que sumó; el del
  revisor, sus hallazgos o «sin hallazgos», con el nivel (a fondo o liviano); el del arreglador, lo que corrigió, y el
  del verificador, lo que corrió y cómo salió. En el ticket principal quedan el plan, el enlace al PR y el estado de dev.
  Nunca se comentan secretos, tokens ni datos personales.
- **El bot usa el token de Jira del titular** (BD10): una cuenta aparte sumaba una licencia del plan Standard. Lo que hace
  sale a su nombre, y cada comentario empieza con «[Bot de desarrollo]» para distinguirlo. Las movidas
  y los comentarios los hace el orquestador con esa cuenta, con el resumen que devuelve cada agente: no gastan tokens
  y no se olvidan.
- **Escucha sólo a AB**, donde está el equipo. Los pedidos de Soporte de los clientes van a otro proyecto y nunca lo
  disparan. Cualquiera mueve una tarjeta, pero las reglas disparan sólo si la movió el titular (BD9) y el ticket está
  asignado al bot (BD13).
- **Si una persona le saca el ticket al bot** mientras programa, el bot frena al terminar la subtarea en curso y deja su
  lugar en la cola al siguiente. Para seguir, se le vuelve a asignar y se corre «Bot · Programar» desde Actions.

## Cuando algo falla

El bot no adivina ni insiste sin fin: deja escrito por qué frenó, y a quien lo pidió le llega el aviso de Jira.

| Qué falla | Qué hace el bot |
|---|---|
| Al ticket le falta información, o pide una pantalla sin tablero | No adivina: comenta qué falta y lo devuelve a «Tareas por hacer» |
| Un test en rojo | Lo repite una vez, por si es intermitente. Si vuelve a fallar, pasa a un arreglador nuevo con la salida del test |
| Un test que también falla en `main` | No es del bot: abre un ticket de Error con la evidencia y frena esa subtarea |
| La revisión encuentra un error | Lo corrige un arreglador nuevo. Las sugerencias que no son errores quedan en el comentario, sin arreglo |
| Un hallazgo choca con algo ya decidido | No lo arregla: frena y pregunta |
| La revisión final encuentra un error | Crea una subtarea de arreglo por repo, que sigue el camino de siempre, y vuelve a revisar. Después de dos vueltas frena el ticket con `bot-trabado` |
| La rama choca con `main` al abrir los PR | Frena el ticket con `bot-trabado` y nombra los archivos que cambiaron de los dos lados; una persona resuelve el choque |
| Se corta (la API o el tiempo de GitHub) | Se vuelve a correr desde GitHub y sigue desde la subtarea donde quedó |
| El PR no pasa la suite completa | No se puede unir; vuelve al bot como un arreglo más |
| Falla el despliegue o dev queda mal | No revierte solo: comenta la evidencia y abre un PR de arreglo, y una persona decide |
| La prueba a mano encuentra algo | Se comenta en el ticket y se lo devuelve a «Para planificar» |

Si una subtarea agota sus dos vueltas, queda en «En curso» con `bot-trabado` y un resumen de lo que intentó. Las
siguientes esperan, porque comparten la rama. Una persona decide: arreglarlo en un chat, cambiar el plan o partir la
subtarea.

Antes de unirse, el PR corre en GitHub la suite completa del back y del front, la misma que hoy corre antes de publicar.
El trabajo del bot no espera la [corrida del día](../guides/validar-un-cambio.md#verificación-y-cierre) ni carga la PC.

## Costo y tiempo

Medido en el piloto O21 (AB-88, 2026-11-29): una tarea chica del front con un paso de documentación en el back.

- **Claude, con la suscripción del titular** (decidido el 2026-11-29: «no me puedo gastar 10 o 30 dólares para un
  desarrollo… ¿no se puede usar mi suscripción?»). La CLI usa el token de su plan Max (`claude setup-token`): no se paga
  aparte y gasta de las mismas ventanas de 5 horas y semanal que sus chats. El consumo se cuenta en porcentaje de ese
  cupo, nunca en dólares: los comentarios no muestran costos (lo pidió el titular el mismo día). El piloto entero usó unos
  3 puntos del cupo semanal (del 3 % al 6 %), contando los chats que corrían a la vez: el plan, cerca de 1; la subtarea del
  front, unos 2; la de documentación, menos de 1.
- **GitHub: nada.** Los dos repos son públicos, y en un repo público los minutos de Actions no se cobran. El piloto usó
  unos 60 minutos de Linux y 103 de Windows: 74 de la subtarea del front antes del arreglo y 29 de las capturas de la
  suite.
- **Tiempo:** el plan, 2 minutos. La subtarea del front tardó 74 minutos antes del arreglo de velocidad (5dea0c46):
  programar 21,5, revisar 12 y verificar 39, con pruebas repetidas, el build entero y esperas en segundo plano. Con el
  arreglo, la de documentación tardó 8 (programar 1,5, revisar 0,3 y verificar 4,5) y abrir los PR, medio minuto. Falta medir una
  subtarea del front con el arreglo; el diseño estimaba de 45 a 80 minutos por subtarea. La suite completa del piloto
  tardó 17 minutos (14 trabajos en paralelo) y el despliegue suma unos 8. Si hace falta ir más rápido, el back y el front
  pueden ir en paralelo cuando no dependen entre sí.

## Reglas para el bot

Además de las de `AGENTS.md`:

- **Ramas y PR.** El bot nunca empuja a `main`. `main` se protege: lo del bot entra por un PR con la suite en verde y la
  aprobación de una persona. El titular conserva el push directo.
- **Repos públicos.** El PR, los commits, los comentarios y los registros de Actions se ven desde afuera: no llevan
  nombres de clientes, datos personales ni el texto de un ticket que los tenga. Los secretos van en los secretos de
  GitHub, que los enmascara en los registros.
- **Un ticket programándose por vez.** Cada ticket tiene su rama, pero dos a la vez chocan en las migraciones y en los
  archivos compartidos. Mientras tanto, los demás se planifican y esperan su turno.
- **Topes:** dos vueltas por subtarea, hasta 8 subtareas por ticket (más es otro ticket) y una corrida de GitHub por
  subtarea, porque un trabajo de GitHub corta a las 6 horas.
- **Primero el tablero.** Un cambio de pantalla sin tablero elegido no se planifica: el bot pide el tablero.

## Cómo quedó armado (2026-11-29)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Orquestador | `.github/bot/` (`bot.mjs`, `config.mjs`, `lib/`) | Lee y mueve Jira por REST con el token del titular, prepara la rama, llama a cada agente y guarda su estado en la propiedad `ab-bot` del ticket. Tiene 126 tests: dobles de Jira, GitHub y los agentes, y git real en carpetas temporales (`node --test .github/bot/tests/*.test.mjs`) |
| Pedidos | `.github/bot/prompts/` | Uno por rol, con sus campos y la forma de su resumen (`lib/schemas.mjs`) |
| Planificar | `.github/workflows/bot-planificar.yml` | En Ubuntu, una hora como mucho |
| Programar | `.github/workflows/bot-programar.yml` | Un trabajo elige el paso. La subtarea corre en Windows si es del front, como las referencias de las capturas, y en Ubuntu si es del back, que tiene Docker para la integración. Cuando no quedan subtareas y hubo más de una, la revisión final corre en `revisar` (sólo con el token de Claude) y `aplicar-revision` aplica en Jira lo que anotó; después otro trabajo abre los PR. Una corrida por subtarea, encadenadas |
| Seguimiento | `.github/workflows/bot-seguimiento.yml` | Cuando termina `deploy.yml`, marca los PR con el resultado de la suite o avisa que dev ya tiene lo unido. No llama a agentes |
| Suite completa | `deploy.yml` con `ticket` y `frontend_ref` | Corre desde la rama `bot/AB-<n>` del back (si sólo cambió el front, una igual a main de ese momento), en el grupo `suite-<ticket>`, sin guardar el paquete ni publicar. Sin `ticket` prueba siempre el front de main |

- **Cada agente** es la CLI de Claude Code (`claude -p`, con versión fija en los workflows), no `claude-code-action`: así
  los pasos de un ticket comparten la rama y el orquestador decide qué se imprime. Corre con `--model claude-opus-5-5`,
  `--effort` (alto, y bajo en el verificador), `--max-turns` (de 40 a 150), `--permission-mode dontAsk` con las
  herramientas de su rol y `--json-schema` para el resumen. El pedido entra por la entrada estándar, y su entorno no lleva
  nada que parezca una credencial salvo el token de Claude.
- **Ningún agente junto a una credencial** (lo pidieron las dos revisiones adversariales del armado). En una misma máquina
  un agente con Bash puede leer las credenciales de los otros pasos o cambiar lo que corre después (`$GITHUB_ENV`,
  `$GITHUB_PATH`, un proceso que queda vivo). Por eso «Bot · Programar» tiene tres trabajos en máquinas distintas: `elegir`
  (Jira y la App, sella lo que la subtarea necesita), `trabajar` (sólo el token de Claude: los agentes anotan lo que
  harían en Jira y la rama sale como paquete de git) y `entregar` (sin agentes: abre el sobre, empuja el paquete desde una
  copia limpia y aplica lo anotado si la política lo permite). Los sobres van sellados con AES-GCM porque GitHub imprime el
  entorno de cada paso en registros públicos. El planificador sólo lee y queda en un solo trabajo. Jira se entera de cada
  subtarea al terminarla.
- **Una sola identidad para escribir en GitHub:** la App del bot, pedida justo antes de cada uso porque su token vence a la
  hora. Los `bot-*.yml` no usan el `GITHUB_TOKEN` de la corrida para escribir.
- **Jira dispara con `workflow_dispatch`**, que pide un token con Actions en escritura y nada más. Con `repository_dispatch`
  haría falta uno que además puede empujar código.
- **Un ticket por vez:** el grupo `bot-programar` de GitHub y la marca `programming` del estado del bot en Jira. Una corrida
  de otro ticket encuentra al activo, lo vuelve a disparar y espera. Al cerrar, el bot dispara el próximo aprobado que no
  esté frenado, y un ticket frenado lo retoma una persona, nunca una corrida que disparó el bot. La cola cuenta sólo los
  tickets en curso que siguen asignados al bot: uno que una persona le sacó no la traba.
- **Estados y tipos por id**, porque Jira traduce los nombres al idioma de cada cuenta: `STATUS_IDS` y `ISSUE_TYPE_IDS` en
  `config.mjs`. «Para planificar» (antes «Para el bot», BD13) es 10006 y «Plan por aprobar», 10007 (T2), en todos los
  tipos de ticket.
- **La cuenta del bot**, por id: `BOT_ACCOUNT` en `config.mjs`. Las dos reglas la piden con una «Condición de JQL»
  (`assignee = "<id>"`), después de la del iniciador (BD13).

Queda para después del piloto: que una suite roja vuelva sola al arreglador (hoy la devuelve una persona a «Para planificar»),
volver a revisar lo que cambió el arreglador en las subtareas con riesgo, y programar el back y el front en paralelo cuando
no dependen entre sí. El revisor final del ticket entero que pidió el titular después del piloto ya está en BD11. Los
ajustes chicos que dejaron el piloto y los primeros tickets quedaron hechos el 2026-12-02 (AB-126):

- El auditor documental corre también en la rama de un ticket del bot: antes exigía `main`, y en AB-123 el programador
  revisó los enlaces a mano.
- Cada agente ve sólo las herramientas de su rol (`--tools`): con `--allowedTools` solo, el planificador veía Bash y lo
  intentaba.
- Los trabajos de «Bot · Programar» que se pueden saltear llevan un nombre fijo: de uno salteado, GitHub mostraba la
  expresión `${{ … }}`.
- `actions/create-github-app-token` pasó a la v3, que corre con Node 24.
- Una subtarea tiene 240 minutos y cada comando, 30: con 90 y 10, las pruebas del front en Windows se cortaban (AB-125).
- El paquete de la rama crea su carpeta: si el paso de los agentes se cortaba, `git bundle` fallaba y se perdía lo hecho.
- Al retomar una subtarea frenada, el programador y el revisor leen sus comentarios: ahí están los errores de la revisión
  que la frenó y lo que contestó una persona.
- Antes de abrir los PR, el bot le une `main` a su rama y frena con `bot-trabado` si choca, nombrando los archivos que
  cambiaron de los dos lados. Si `main` cambió un workflow, que la App no puede empujar, abre el PR como antes y pide
  «Update branch».
- El paquete sigue llevando el repo entero (153 MB en el front): en el piloto, empaquetarlo, subirlo y bajarlo llevó unos
  10 segundos, y llevar sólo lo nuevo agregaba una forma de perder lo hecho, porque la entrega tendría que tener antes
  todo lo anterior.

Las dos revisiones adversariales de BD11 cerraron, además, tres huecos que venían de antes. Una subtarea podía pedir la
corrida siguiente sin terminarse, o volviendo atrás, y repetirse sin fin; también podía saltearse la pausa del piloto.
Ahora su política lo impide, y la entrega avisa si no deja resultado. Los agentes ahora corren sin servidores MCP
(`--strict-mcp-config`), así que no pueden usar los conectores de la cuenta. Encontraron también algo que venía de antes
(AB-128). En los runners el usuario tiene `sudo`, así que un agente con Bash puede sacar de la memoria del runner el token
de la corrida y escribir en el caché de Actions de `main`, que `deploy.yml` restauraba al armar lo que se publica. El
titular eligió el 2026-11-30 la primera de tres salidas (las otras eran el agente en un usuario sin `sudo` o el bot sobre
otra rama): `build` ya no restaura caché, y los trabajos con credenciales nunca lo hicieron. Las pruebas lo conservan
porque no publican.

## Lo confirmado y lo que confirma el piloto

Confirmado en la documentación oficial el 2026-11-29:

- `claude-code-action` en modo automatización corre con cualquier evento de GitHub. Commitea en una rama nueva o en la
  del PR, y no abre el PR solo. Rechaza a un actor bot que no figure en `allowed_bots`.
  ([GitHub Actions](https://code.claude.com/docs/en/github-actions.md),
  [uso](https://github.com/anthropics/claude-code-action/blob/main/docs/usage.md),
  [seguridad](https://github.com/anthropics/claude-code-action/blob/main/docs/security.md))
- La credencial puede ser una clave de la API (`ANTHROPIC_API_KEY`, por consumo) o el token de una suscripción
  (`CLAUDE_CODE_OAUTH_TOKEN`, de `claude setup-token`, que dura un año): «runs use your Claude subscription instead of API
  billing». Anthropic piensa la suscripción para el uso individual: el bot usa la del titular y lo disparan sólo sus
  movimientos en Jira; si se suman personas, va la clave de la API
  ([autenticación](https://code.claude.com/docs/en/authentication.md),
  [condiciones](https://code.claude.com/docs/en/legal-and-compliance.md)).
- La CLI sin pantalla carga el `CLAUDE.md` del repo y acepta el pedido por la entrada estándar. Con
  `--output-format stream-json --verbose --json-schema`, el evento final trae `structured_output`, `total_cost_usd`,
  `num_turns` y `subtype`: se probó el 2026-11-29 con un modelo barato. En Windows, el paquete de npm trae `claude.exe`
  ([sin pantalla](https://code.claude.com/docs/en/headless.md), [CLI](https://code.claude.com/docs/en/cli-reference.md)).
- GitHub recibe el aviso con `POST /repos/{owner}/{repo}/dispatches`: `event_type` obligatorio y `client_payload` de
  hasta 10 propiedades ([repository dispatch](https://docs.github.com/en/rest/repos/repos#create-a-repository-dispatch-event)).

Lo que confirmó el piloto (2026-11-29):

- La acción «Enviar una solicitud web» de Jira Automation llama a GitHub con el token oculto. Mover AB-88 a «Para el
  bot» disparó el plan, y aprobarlo, la programación.
- Quién mueve una tarjeta no se limitó: las reglas disparan sólo si la movió el titular.
- Los registros de Actions, públicos, muestran de cada agente sólo la herramienta y el archivo. En los del plan, las dos
  subtareas y el cierre no hay tokens, claves, correos ni teléfonos; figura la dirección del sitio de Jira, que ya está en
  `CLAUDE.md`.
- Una corrida de `main` sigue llamándose por su commit, y la de un ticket, «Suite completa AB-88».
- El costo y el tiempo, en [Costo y tiempo](#costo-y-tiempo).

Lo que arregló, todo con su test: la épica llega a Jira como `parent` y el planificador salteaba el ticket (125c1ef7); un
error de la API llega con `subtype: success` (ae58c26d); un token partido por un espacio da «Not logged in» (95250d2f y
8b2971f1); una subtarea del front tardaba 74 minutos (5dea0c46), y los comentarios mostraban costos en dólares
(549f5e24).

## Alternativas descartadas

- **Un workflow de Claude Code en la PC del titular** (`.claude/workflows/`). Cumplía las reglas sin cambiarlas, pero corre
  en su PC y desde un chat. El titular eligió GitHub para trabajar en equipo.
- **`claude-code-action` como agente.** Crea su propia rama en modo automatización y no deja decidir qué se imprime en
  los registros. La CLI deja todos los pasos en la rama del ticket y bajo control del orquestador.
- **Tareas programadas en la nube de Claude** ([routines](https://code.claude.com/docs/en/routines.md)). Usan la
  suscripción y se disparan con un pedido web, pero dejan el código en una rama `claude/…`, actúan con la identidad de
  quien las creó y están en prueba.
- **[Claude Agent for Jira](https://www.atlassian.com/blog/company-news/claude-agent-for-jira)**, de Atlassian. Se le
  asigna un ticket a Claude y abre un PR en borrador; pide Jira Standard o superior con Rovo y una clave de la API. Hace
  la parte del programador, pero no planifica con subtareas ni revisa ni verifica como este diseño. Se puede volver a
  evaluar como pieza del programador.

## Tareas

Lo que se commitea en T3 a T5 se activa recién con un push a `main`, y un push publica en Azure dev: cada push, sólo con
el sí del titular.

| # | Qué | Quién | Estado |
|---|---|---|---|
| T1 | Las credenciales: la App de GitHub del bot en los dos repos (hecha el 2026-11-29), el token de la suscripción del titular (`claude setup-token`), un token de Jira de su cuenta (no una cuenta aparte, que suma una licencia) y el token fino con el que Jira avisa | El titular, guiado paso a paso: Claude no escribe claves ni tokens | Hecha el 2026-11-29: la App, `BOT_CLAUDE_TOKEN`, `BOT_JIRA_EMAIL`, `BOT_JIRA_TOKEN` y el token fino de las reglas |
| T2 | Jira: las columnas «Para el bot» y «Plan por aprobar» en AB, las dos reglas que avisan a GitHub y, si se puede, quién mueve a «Para el bot» | Claude en el Chrome del titular y con su permiso; el token lo pega él | Hecha el 2026-11-29: las columnas, entre «To Do» y «In Progress», y las reglas «Bot · Planificar» y «Bot · Programar», activas con el token oculto. Validadas desde Jira antes del push (GitHub respondía 404: el token autentica) y probadas en el piloto. Cualquiera mueve la tarjeta, pero las reglas sólo disparan si la movió el titular |
| T3 | GitHub: la regla de `main` de cada repo (PR con la aprobación de una persona y `bot/suite-completa` en verde; el titular conserva el push directo) y la suite completa de un ticket en `deploy.yml` | Claude, con el permiso del titular para la regla | La suite, en el repo el 2026-11-29. La regla, el 2026-12-02 con el sí del titular («Sí, activala», AB-119): el ruleset «main protegida» en los dos repos (28575581 en el back y 28575585 en el front) pide un PR con una aprobación y `bot/suite-completa` en verde, y no deja borrar `main` ni hacerle force push. El rol de administrador queda en la excepción, así que el titular sigue empujando directo (GitHub informa `current_user_can_bypass: always`); la App del bot no |
| T4 | El bot: los workflows `bot-*.yml`, los pedidos de cada agente, el orquestador y los topes | Claude, con TDD en el orquestador | Hecha y subida el 2026-11-29, con los cinco arreglos del piloto |
| T5 | Las reglas: la del bot en su carpeta (`.github/bot/AGENTS.md`; la raíz no se agrandó porque su cadena más larga ya está al borde de los 30 KB y `AGENTS.md` admite la rama como «pedido explícito»), su carpeta en el mapa, la [guía](../guides/bot-de-desarrollo.md) y el [ADR 0035](../decisions/0035-bot-de-desarrollo-en-github-actions.md) | Claude | Hecha el 2026-11-29 |
| T6 | Piloto 1, O21. El titular crea el ticket y lo pasa a «Para el bot». Tiene que salir bien: el disparo solo; el plan y las subtareas en AB; un comentario por agente; el PR con la suite en verde; dev sano al unirlo; nada sensible en GitHub; el costo y el tiempo, contra lo estimado | El titular y Claude | Hecha el 2026-11-29: el disparo solo, el plan con AB-122 (front) y AB-123 (docs del back), un comentario por agente, [ArquitecturaBase#1](https://github.com/ezeellena2/ArquitecturaBase/pull/1) y [ArquitecturaBaseFront#1](https://github.com/ezeellena2/ArquitecturaBaseFront/pull/1) con la suite en verde y unidos con merge commit (front a182077f, back 218a0e97), dev sano, y nada sensible en GitHub; el cupo y el tiempo, en [Costo y tiempo](#costo-y-tiempo). La prueba en dev la hizo Claude en el Chrome del titular: con un formulario de prueba, el visor muestra la fecha en el detalle, la pestaña Fotos y la planilla |
| T7 | Piloto 2: una tarea del back que toque datos o permisos, para la revisión a fondo | A elegir | Cubierta por AB-124, el back de la fase 1 de Soporte, que pasó por el bot entre el 2026-11-30 y el 2026-12-01: nueve subtareas con `riesgo` (permisos, la migración y los efectos en Jira), todas con la revisión a fondo, y dos vueltas de la revisión final. Desde el 2026-12-01 lo que toca datos o permisos va a un chat, no al bot |
| T8 | Soporte, fase 1: registrar su diseño (SO1 a SO3 y SO5) en `docs/design` del front y pasar el ticket a «Para planificar», asignado al bot. SO4 espera la primera etapa del motor de acciones del [ADR 0034](../decisions/0034-acciones-del-asistente.md) | Cuándo, lo decide el titular | Hecha: AB-124 (back) se cerró el 2026-12-01 y AB-125 (front) el 2026-12-02; AB-125 se cortó en su primera subtarea y siguió en un chat. SO4 sigue en el [ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md) y en [Soporte](../features/soporte.md) |
| T9 | El revisor final del ticket entero (BD11, AB-127): el paso `review` de `choose`, `finalReview`, su pedido, su política (`finalReviewPolicy`) y los trabajos `revisar` y `aplicar-revision` | Claude, con TDD en el orquestador | Hecha el 2026-11-29 y subida el 2026-11-30. La probó AB-124 el 2026-12-01 |
| T10 | Las reglas de BD12 (AB-170): los pedidos del planificador, el programador, el revisor, el arreglador y el revisor final; el `arreglo` de cada error y los `criterios` del revisor final en `lib/schemas.mjs`; y en `finalReview`, que un criterio sin verificar vaya a la subtarea de arreglo de su repo. Además, la pregunta 13 de [validar un cambio](../guides/validar-un-cambio.md#antes-de-cerrar-lo-que-más-se-repite-en-las-revisiones) | Claude, con TDD en el orquestador | Hecha y subida el 2026-12-01 (122 tests del bot en verde). AB-99 probó las del planificador el 2026-12-02: el plan separó lo que vio, lo que supuso y lo que propone, pero sus títulos `###` salían en Jira como una lista numerada («1. 1. Lo que vi»), porque la API 2 lee wiki. Desde AB-170, el cliente de Jira pasa los títulos de Markdown a los de la wiki (`h3.`) en los comentarios y las descripciones. Las del revisor final esperan un ticket con más de una subtarea |
| T11 | El bot sólo con su cuenta asignada (BD13, AB-171): la cuenta de servicio «Bot de desarrollo» con el rol «Usuario» de Jira y miembro de AB; «Para el bot» renombrada «Para planificar», el estado y la columna; la «Condición de JQL» en las dos reglas; y en el orquestador, `BOT_ACCOUNT`, el chequeo de `plan` y `choose` y la cola sólo con tickets asignados al bot | Claude, con el sí del titular; TDD en el orquestador | Jira, hecho el 2026-12-01 en el Chrome del titular: la cuenta, que aparece en «Persona asignada», la columna y las reglas, sin «Validar». Probado ese día: AB-171, sin asignar, pasó a «Para planificar» y «Bot · Planificar» terminó en «Ninguna acción llevada a cabo», sin corrida en GitHub. El 2026-12-02, AB-99, asignado al bot, disparó el planificador a los 4 segundos (corrida 46867190541, 2 minutos): plan, la subtarea AB-172 y el ticket en «Plan por aprobar». Aprobado con `main` en verde, «Bot · Programar» arrancó a los 3 segundos, programó AB-172 en 8 minutos y abrió [ArquitecturaBase#3](https://github.com/ezeellena2/ArquitecturaBase/pull/3), con la suite completa en verde; el titular lo unió el mismo día (c59f4236). El código (d708cca8, 126 tests del bot en verde) y estos documentos, subidos el 2026-12-02 con el sí del titular |
