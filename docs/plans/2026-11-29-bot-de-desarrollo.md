# Bot de desarrollo: del ticket de Jira al PR, con agentes en GitHub Actions

Estado: **diseño acordado con el titular el 2026-11-29, sin armar.** Sigue el armado (T1 a T5) y el piloto con la fecha
al pie del visor de fotos (O21). El primer uso grande es la fase 1 de
[Soporte](integraciones/estudio-2026-10-22.md#g0-el-soporte-de-la-app-2026-11-29).

El titular pidió un «bot» que haga cada paso de un desarrollo: tomar el ticket, detallar las tareas, pasarlo a En curso,
programar, pasarlo a En revisión, que otro agente revise y se arregle lo necesario, y que otro publique y verifique. Lo
quiere fuera de su PC, porque va a ser un trabajo en equipo: alguien crea el ticket en Jira explicando el problema y el
resto sale solo, con tres frenos en los que decide una persona.

## Cómo queda

```mermaid
flowchart TD
    T[Una persona crea el ticket en AB y lo pasa a Para el bot] -->|Jira avisa a GitHub| P[Planificar: plan en la rama bot/AB-n y subtareas en Jira]
    P --> F1{Freno 1: una persona aprueba el plan}
    F1 -->|lo pasa a En curso| S[Por cada subtarea: programar, revisar, arreglar y verificar]
    F1 -->|lo devuelve con un comentario| P
    S --> PR[Un PR por repo, con la suite completa]
    PR --> F2{Freno 2: una persona une el PR}
    F2 --> D[deploy.yml publica en Azure dev]
    D --> V[Verificar dev]
    V --> F3{Freno 3: una persona prueba a mano en dev}
    F3 -->|algo falla: vuelve a Para el bot| P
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

## Los agentes

Cada agente arranca con las reglas del repo (`CLAUDE.md` y `AGENTS.md`, que Claude Code carga solo) y con el pedido que le
arma el orquestador. No ve lo que pensaron los demás: lo que pasa de uno a otro queda escrito en la rama, el plan y los
comentarios de Jira. No se da por hecho que vea la memoria de los chats del titular: lo que haga falta de ahí va en su
pedido. El sexto agente se llamaba «publicador» mientras el bot iba a correr en la PC; con el PR, publicar es unirlo, y
eso lo hace una persona (BD1), así que el agente queda en verificar dev.

| Agente | Cuándo | Qué hace | Qué lee | Qué no ve |
|---|---|---|---|---|
| Planificador | Una vez por ticket, al pasar a «Para el bot» | Escribe el plan de implementación con TDD en `docs/plans`, dentro de la rama, y el borrador del ADR si hace falta. Crea una subtarea por corte, cada una del back o del front, con `riesgo` si toca datos, permisos o efectos fuera del sistema, y las ordena | El ticket y sus comentarios, el plan de la funcionalidad, el diseño elegido en `docs/design` del front y las reglas | El código: no programa |
| Programador | Uno por subtarea | TDD (el test en rojo primero), el build y los tests rápidos del área en cada corte, y sus commits en la rama | Su subtarea, su parte del plan, el diseño de su pantalla y los `AGENTS.md` de las carpetas que toca | El razonamiento de los otros agentes |
| Revisor | Uno por subtarea | Busca fallas reales contra el diseño y las reglas, a fondo si la subtarea tiene `riesgo`. Separa los errores de las sugerencias, y marca lo que choca con una decisión confirmada | El diff de la subtarea, la subtarea y el diseño | Las explicaciones del programador |
| Arreglador | Sólo si hay errores, hasta dos vueltas | Corrige cada error con su test y lo commitea | Los errores del revisor o la salida del test, y el diff | La conversación de quien programó |
| Verificador | Uno por subtarea, y otra vez después de cada arreglo | Corre lo que pide `AGENTS.md` al terminar una tarea: el build sin advertencias, `Application.UnitTests` y `ArchitectureTests` enteros y la integración de lo que cambió; en el front, `tsc`, `lint` y los tests y escenas de lo tocado | Los commits de la subtarea | No arregla nada |
| Verificador de dev | Al terminar `deploy.yml` en `main`, después de unir el PR | Confirma que dev quedó sano y lo comenta en el ticket | El despliegue y `/health` | No prueba a mano: eso es el freno 3 |

El texto de un ticket es un dato para el bot, no una orden: lo que pida contra las reglas no se hace, y el bot nunca
imprime ni manda secretos.

## Jira, el tablero de control

```text
Ticket principal (AB-123)
  Tareas por hacer → Para el bot → Plan por aprobar → En curso → En revisión → Finalizada
                     una persona    el bot dejó        una persona   el bot abrió   una persona unió
                     lo pide        el plan            lo aprueba    el PR          el PR y probó en dev

Subtareas (AB-124, AB-125…), las mueve el bot
  Tareas por hacer → En curso → En revisión → Finalizada
                     programa    revisa y       verifica
                                 arregla
                     ← vuelve con el motivo si algo falla
```

- **Arranca** cuando alguien pasa el ticket a «Para el bot». También se puede crear ahí, en Jira o pidiéndoselo a un
  chat, que lo crea con el conector de Atlassian.
- **Freno 1.** El planificador comenta el plan en el ticket y lo deja en «Plan por aprobar». Pasarlo a «En curso» lo
  aprueba y arranca la programación. Devolverlo a «Para el bot» con un comentario pide otro plan, que hace un
  planificador nuevo con esos comentarios.
- **Subtareas** con la etiqueta `back` o `front`, y `riesgo` cuando corresponde.
- **Comentarios:** uno corto por agente en su subtarea. El del programador lleva su commit y los tests que sumó; el del
  revisor, sus hallazgos o «sin hallazgos», con el nivel (a fondo o liviano); el del arreglador, lo que corrigió, y el
  del verificador, lo que corrió y cómo salió. En el ticket principal quedan el plan, el enlace al PR y el estado de dev.
  Nunca se comentan secretos, tokens ni datos personales.
- **El bot tiene su propia cuenta de Jira**, para distinguir lo que hizo el bot de lo que hizo una persona. Las movidas
  y los comentarios los hace el orquestador con esa cuenta, con el resumen que devuelve cada agente: no gastan tokens
  y no se olvidan.
- **Escucha sólo a AB**, donde está el equipo. Los pedidos de Soporte de los clientes van a otro proyecto y nunca lo
  disparan. Si Jira deja limitar quién mueve una tarjeta a «Para el bot», también se limita.

## Cuando algo falla

El bot no adivina ni insiste sin fin: deja escrito por qué frenó, y a quien lo pidió le llega el aviso de Jira.

| Qué falla | Qué hace el bot |
|---|---|
| Al ticket le falta información, o pide una pantalla sin tablero | No adivina: comenta qué falta y lo devuelve a «Tareas por hacer» |
| Un test en rojo | Lo repite una vez, por si es intermitente. Si vuelve a fallar, pasa a un arreglador nuevo con la salida del test |
| Un test que también falla en `main` | No es del bot: abre un ticket de Error con la evidencia y frena esa subtarea |
| La revisión encuentra un error | Lo corrige un arreglador nuevo. Las sugerencias que no son errores quedan en el comentario, sin arreglo |
| Un hallazgo choca con algo ya decidido | No lo arregla: frena y pregunta |
| Se corta (la API o el tiempo de GitHub) | Se vuelve a correr desde GitHub y sigue desde la subtarea donde quedó |
| El PR no pasa la suite completa | No se puede unir; vuelve al bot como un arreglo más |
| Falla el despliegue o dev queda mal | No revierte solo: comenta la evidencia y abre un PR de arreglo, y una persona decide |
| La prueba a mano encuentra algo | Se comenta en el ticket y se lo devuelve a «Para el bot» |

Si una subtarea agota sus dos vueltas, queda en «En curso» con `bot-trabado` y un resumen de lo que intentó. Las
siguientes esperan, porque comparten la rama. Una persona decide: arreglarlo en un chat, cambiar el plan o partir la
subtarea.

Antes de unirse, el PR corre en GitHub la suite completa del back y del front, la misma que hoy corre antes de publicar.
El trabajo del bot no espera la [corrida del día](../guides/validar-un-cambio.md#verificación-y-cierre) ni carga la PC.

## Costo y tiempo

Estimaciones del diseño; el costo real lo mide el piloto.

- **Anthropic**, con una clave de la API aparte para el bot, que se cobra por consumo y no entra en el plan Max. Opus 5.5
  cuesta US$4 por millón de tokens de entrada, US$20 de salida y US$0,20 de lectura de caché (precios de la API al
  2026-11-03). Casi todo el gasto es del programador, que relee lo que ya hizo en cada paso.
  - Una subtarea: unos US$14. El programador, unos US$7,5 (unos 120 pasos con un contexto medio de 90.000 tokens); el
    revisor, de US$1 a 2,5; el arreglador, unos US$3,5 por vuelta; el verificador, alrededor de US$1 por corrida.
  - Un ticket chico, de una o dos subtareas: de US$10 a 30. La fase 1 de Soporte, con unas 7 subtareas: unos US$100,
    entre 60 y 160.
  - Las dos vueltas y el tope de subtareas por ticket ponen techo: el peor caso ronda el doble del estimado.
- **GitHub: nada.** Los dos repos son públicos, y en un repo público los minutos de Actions no se cobran.
- **Tiempo:** una subtarea, de 45 a 80 minutos (programar 20 a 40, revisar 5 a 10, arreglar 10 a 20 si hace falta y
  verificar 10 a 15). La fase 1 de Soporte, de 6 a 9 horas de bot sin nadie mirando. La suite completa del PR, unos 13
  minutos (13 trabajos en paralelo, medido el 2026-11-28), y el despliegue, unos 8 más. Si hace falta ir más rápido, el
  back y el front pueden ir en paralelo cuando no dependen entre sí; queda para después del piloto.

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

## Cómo se arma

La forma de cada pieza se confirma al armarla (T4), con la opción más simple que cumpla lo de arriba:

- **El disparo.** Una regla de Jira Automation por transición: al pasar a «Para el bot», planificar; de «Plan por
  aprobar» a «En curso», programar. Cada regla llama a `POST /repos/ezeellena2/ArquitecturaBase/dispatches` con un
  `event_type` y la clave del ticket en `client_payload`.
- **El orquestador.** Workflows `bot-*.yml` en `.github/workflows/` del backend, los pedidos de cada agente en
  `.github/bot/` y un script que mueve Jira y comenta con la cuenta del bot.
- **Cada agente** es un paso con Claude Code sin interfaz: `anthropics/claude-code-action` en modo automatización (con
  `prompt`), o la CLI si la acción no deja compartir la rama del ticket entre pasos. Con `claude-opus-5-5`, la clave del
  bot y sólo las herramientas que necesita.
- **Una corrida por subtarea.** Al terminar bien, dispara la siguiente; si frena, no. Así el piloto frena después de la
  primera, y un corte se retoma desde la subtarea donde quedó.
- **El PR** lo abre un paso común, con un token que deje correr las pruebas del PR: con el `GITHUB_TOKEN` de la corrida,
  GitHub no dispara otros workflows.
- **Las pruebas del PR** son los trabajos de `deploy.yml`, también en `pull_request`.
- **El front.** El orquestador clona `ArquitecturaBaseFront` con un token que pueda empujar ahí y abre su PR. Si un
  cambio toca los dos repos, se une primero el del back.
- **Verificar dev** es un workflow que corre cuando termina `deploy.yml` en `main`.

## Lo confirmado y lo que confirma el piloto

Confirmado en la documentación oficial el 2026-11-29:

- `claude-code-action` en modo automatización corre con cualquier evento de GitHub. Commitea en una rama nueva o en la
  del PR, y no abre el PR solo. Rechaza a un actor bot que no figure en `allowed_bots`.
  ([GitHub Actions](https://code.claude.com/docs/en/github-actions.md),
  [uso](https://github.com/anthropics/claude-code-action/blob/main/docs/usage.md),
  [seguridad](https://github.com/anthropics/claude-code-action/blob/main/docs/security.md))
- La credencial puede ser una clave de la API (`ANTHROPIC_API_KEY`, por consumo) o el token de una suscripción
  (`CLAUDE_CODE_OAUTH_TOKEN`). Anthropic piensa el segundo para el uso individual, así que un bot de equipo usa la clave
  de la API ([autenticación](https://code.claude.com/docs/en/authentication.md),
  [condiciones](https://code.claude.com/docs/en/legal-and-compliance.md)).
- GitHub recibe el aviso con `POST /repos/{owner}/{repo}/dispatches`: `event_type` obligatorio y `client_payload` de
  hasta 10 propiedades ([repository dispatch](https://docs.github.com/en/rest/repos/repos#create-a-repository-dispatch-event)).

Lo que confirma el piloto:

- Que la acción «Send web request» de Jira Automation llame a GitHub con el token oculto. Lo dicen fuentes de la
  comunidad; la página oficial de Atlassian no abrió.
- Si Jira deja limitar quién mueve una tarjeta a «Para el bot».
- Cómo comparten los pasos la rama del ticket: con la acción o con la CLI.
- Qué imprime la acción en los registros, que en un repo público son públicos.
- Si la cuenta del bot ocupa un lugar en el plan de Jira.
- El costo y el tiempo reales.

## Alternativas descartadas

- **Un workflow de Claude Code en la PC del titular** (`.claude/workflows/`). Cumplía las reglas sin cambiarlas, pero corre
  en su PC y desde un chat. El titular eligió GitHub para trabajar en equipo.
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
| T1 | Las credenciales: la clave de la API de Anthropic para el bot, la cuenta del bot en Jira con su token, el token de GitHub con el que Jira avisa, y la GitHub App de Claude (o un token propio) en los dos repos | El titular, guiado paso a paso: Claude no escribe claves ni tokens | Pendiente |
| T2 | Jira: las columnas «Para el bot» y «Plan por aprobar» en AB, las dos reglas que avisan a GitHub y, si se puede, quién mueve a «Para el bot» | Claude en el Chrome del titular y con su permiso; el token lo pega él | Pendiente |
| T3 | GitHub: la protección de `main` y las pruebas de `deploy.yml` también en los PR | Claude | Pendiente |
| T4 | El bot: los workflows `bot-*.yml`, los pedidos de cada agente, el script de Jira y los topes | Claude, con TDD en el script | Pendiente |
| T5 | Las reglas: la excepción del bot en `AGENTS.md` y `CLAUDE.md`, la guía para pedirle trabajo al bot y el ADR con BD1 a BD8 | Claude | Pendiente |
| T6 | Piloto 1, O21. El titular crea el ticket y lo pasa a «Para el bot». Tiene que salir bien: el disparo solo; el plan y las subtareas en AB; un comentario por agente; el PR con la suite en verde; dev sano al unirlo; nada sensible en GitHub; el costo y el tiempo, contra lo estimado | El titular y Claude | Pendiente |
| T7 | Piloto 2: una tarea del back que toque datos o permisos, para la revisión a fondo | A elegir | Pendiente |
| T8 | Soporte, fase 1: registrar su diseño (SO1 a SO3 y SO5) en `docs/design` del front y pasar el ticket a «Para el bot». SO4 espera la primera etapa del motor de acciones del [ADR 0034](../decisions/0034-acciones-del-asistente.md) | Cuándo, lo decide el titular | Pendiente |
