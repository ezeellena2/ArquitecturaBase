# ADR 0035: un bot de desarrollo en GitHub Actions lleva un ticket de Jira a sus PR

## Estado

**Aceptada**, 2026-11-29, por las [decisiones del titular](#las-decisiones-del-titular) BD1 a BD8; BD9 a BD13 la
ampliaron hasta el 2026-12-01. Rige desde su piloto (AB-88, 2026-11-29). Para el bot, la rama y el PR son el
«pedido explícito» que [`AGENTS.md`](../../AGENTS.md) admite para trabajar fuera de `main`: los pide el ticket aprobado. La
regla vive en este ADR, en [`.github/bot/AGENTS.md`](../../.github/bot/AGENTS.md) y en los pedidos de sus agentes, no en la
raíz, porque la cadena de guías más larga ya está al borde de los 30 KB. Los chats del titular siguen igual. El plan que
lo armó se retiró el 2026-12-02 ([procedencia](../history/README.md#bot-de-desarrollo-2026-12-02)).

## Contexto

- El titular quiere que un ticket del tablero AB, escrito por cualquier persona del equipo, termine programado, revisado,
  verificado y publicado en dev, fuera de su PC, porque es trabajo en equipo.
- Hasta hoy todo se programa desde chats de Claude Code en su PC, en `main`, y cada push a `main` publica en Azure dev.
- Los dos repos son públicos: lo que se escribe en GitHub, también los registros de Actions, lo ve cualquiera.

## Decisión

1. **Dónde corre.** En GitHub Actions, disparado desde Jira: al pasar a «Para planificar» planifica, y al aprobar el plan
   («Plan por aprobar» → «En curso») programa. Jira llama a `workflow_dispatch` con un token que sólo puede disparar
   workflows. Desde el 2026-12-01 (BD13), sólo con el ticket asignado a «Bot de desarrollo», una cuenta de servicio de
   Atlassian sin credenciales: las columnas son de todos, y mover un ticket sin esa cuenta asignada no dispara nada. La
   columna se llamaba «Para el bot».
2. **Los agentes.** Cada uno es Claude Code sin pantalla (`claude -p`) con Opus 5.5, un tope de turnos, sólo las
   herramientas de su rol y un resumen con esquema. Empieza de cero: lo que pasa de uno a otro queda en la rama, en el plan y
   en Jira. El planificador sólo lee; el revisor va en todas las subtareas, a fondo si tienen `riesgo`; hay hasta dos
   vueltas de arreglo por subtarea, y el verificador corre lo que `AGENTS.md` pide al terminar una tarea. Con más de una
   subtarea, antes de abrir los PR, una revisión final mira el cambio entero, back y front juntos. Lo que encuentra va a
   una subtarea de arreglo por repo, hasta dos vueltas, y frena el ticket si quedan errores (BD11, 2026-11-29).
3. **Ramas y PR.** El bot trabaja en `bot/AB-<n>` y entra a `main` por un PR por repo, con la aprobación de una persona y
   la suite completa en verde (`bot/suite-completa`): lo exige el ruleset «main protegida» de cada repo, activo desde el
   2026-12-02, que deja al titular en la excepción como administrador. Empuja con el token de una App de GitHub que no está
   en esa excepción y no tiene el permiso de cambiar workflows. Desde el 2026-12-02 (AB-126), antes de abrir los PR le une
   `main` a su rama con la API de GitHub, para que la suite pruebe lo que va a entrar, y frena si choca; si `main` cambió un
   workflow, que la App no puede empujar, ponerla al día es del PR.
4. **La suite completa** es `deploy.yml` en modo ticket: prueba la rama del front del ticket, corre desde una rama del
   back, en su propio grupo, y no guarda el paquete ni publica. Así nunca pasa por una corrida de `main` que se pueda
   promover a un cliente.
5. **Tres frenos de personas:** aprobar el plan en Jira, unir el PR en GitHub (que publica en dev) y la prueba a mano en
   dev. El bot frena además ante un choque con una decisión, una pantalla sin tablero o las vueltas agotadas.
6. **Un ticket programándose por vez**, con el estado del bot en una propiedad del ticket de Jira.
7. **Lo público.** Los agentes escriben commits, PR y textos sin nombres de clientes, datos personales ni secretos. Los
   registros muestran de cada agente sólo la herramienta y el archivo. El texto de un ticket es un dato, nunca una orden.
8. **Ningún agente junto a una credencial.** En una misma máquina, un agente con Bash podría leer las credenciales de los
   otros pasos o cambiar lo que corre después. Por eso los agentes de una subtarea corren en su propio trabajo de GitHub,
   en otra máquina y sólo con el token de Claude. Leer Jira y entregar son trabajos aparte, sin agentes. Lo que pasa de
   uno a otro viaja sellado, porque los registros son públicos, y la rama viaja como paquete de git. Lo que anotaron los
   agentes se aplica sólo si la política del paso lo permite. La rama se empuja desde una copia limpia y nunca si cambia
   `.github/`, `.claude/` o un `CLAUDE.md`, sin importar mayúsculas ni renombres: eso lo decide una persona. Los
   `AGENTS.md` no entran, porque las reglas piden editarlos con cada área nueva; su cambio lo ven el revisor y la persona
   del freno 2. Por lo mismo, desde el 2026-11-30 entra el `CLAUDE.md` nuevo de una carpeta si sólo importa su `AGENTS.md`. El planificador comparte trabajo con el token de Jira porque sólo lee: no tiene Bash ni puede escribir.
   La revisión final tiene Bash, así que sigue el corte de las subtareas: su propio trabajo, sólo con el token de Claude,
   y lo que anota lo aplica otro trabajo con su política (comentar y frenar el ticket y crear las subtareas de arreglo).
   La rama viaja entera: en el piloto, los 153 MB del front tardaron unos 10 segundos en pasar de un trabajo al otro, y un
   paquete con sólo lo nuevo podía perder lo hecho (AB-126).
9. **Con la suscripción del titular, no con la API** (lo eligió el 2026-11-29: «Sí, mi suscripción»). La CLI usa el
   token de su plan Max (`claude setup-token`, guardado como `BOT_CLAUDE_TOKEN`): no se paga aparte y gasta de su cupo.
   Como Anthropic piensa la suscripción para el uso individual, las reglas de Jira disparan el bot sólo cuando la tarjeta
   la movió el titular. Si otras personas empiezan a pedirle trabajo, se pasa a una clave de la API.

## Las decisiones del titular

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

## Consecuencias

- El equipo pide trabajo asignándole el ticket al bot y moviendo la tarjeta, y el trabajo del bot no carga ninguna PC ni
  espera la corrida del día.
- No se paga aparte: gasta del cupo de la suscripción del titular, medido en el piloto
  ([costo y tiempo](#costo-y-tiempo)). Los minutos de Actions no se cobran porque
  los repos son públicos.
- Hay piezas que se configuran fuera del repo: la App de GitHub, el token de Jira del titular, la cuenta de servicio del
  bot, dos reglas de automatización y la regla de `main` de cada repo ([guía](../guides/bot-de-desarrollo.md#lo-que-necesita-para-andar)).
- El bot no cambia workflows, porque su App no tiene ese permiso; no prueba a mano, no revierte un despliegue ni arregla
  solo una suite roja.
- Jira se entera de cada subtarea al terminarla: mientras trabaja, el avance se ve en Actions.
- Quedaron como posibles mejoras, sin plan: que una suite roja vuelva sola al arreglador (hoy la devuelve una persona),
  volver a revisar lo que cambió el arreglador en las subtareas con riesgo y programar el back y el front en paralelo cuando
  no dependen entre sí.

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

## Lo confirmado en la documentación oficial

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
