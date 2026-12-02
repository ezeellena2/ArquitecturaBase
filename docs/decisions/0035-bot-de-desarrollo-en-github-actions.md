# ADR 0035: un bot de desarrollo en GitHub Actions lleva un ticket de Jira a sus PR

## Estado

**Aceptada**, 2026-11-29, por las decisiones del titular BD1 a BD8 del
[plan del bot](../plans/2026-11-29-bot-de-desarrollo.md). Rige desde su piloto (T6). Para el bot, la rama y el PR son el
«pedido explícito» que [`AGENTS.md`](../../AGENTS.md) admite para trabajar fuera de `main`: los pide el ticket aprobado. La
regla vive en este ADR, en [`.github/bot/AGENTS.md`](../../.github/bot/AGENTS.md) y en los pedidos de sus agentes, no en la
raíz, porque la cadena de guías más larga ya está al borde de los 30 KB. Los chats del titular siguen igual.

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
   la suite completa en verde (`bot/suite-completa`). Empuja con el token de una App de GitHub que no está en la excepción
   de la regla de `main` y no tiene el permiso de cambiar workflows. No le une `main` a su rama: ponerla al día es del PR.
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
9. **Con la suscripción del titular, no con la API** (lo eligió el 2026-11-29: «Sí, mi suscripción»). La CLI usa el
   token de su plan Max (`claude setup-token`, guardado como `BOT_CLAUDE_TOKEN`): no se paga aparte y gasta de su cupo.
   Como Anthropic piensa la suscripción para el uso individual, las reglas de Jira disparan el bot sólo cuando la tarjeta
   la movió el titular. Si otras personas empiezan a pedirle trabajo, se pasa a una clave de la API.

## Consecuencias

- El equipo pide trabajo asignándole el ticket al bot y moviendo la tarjeta, y el trabajo del bot no carga ninguna PC ni
  espera la corrida del día.
- No se paga aparte: gasta del cupo de la suscripción del titular, medido en el piloto
  ([costo y tiempo](../plans/2026-11-29-bot-de-desarrollo.md#costo-y-tiempo)). Los minutos de Actions no se cobran porque
  los repos son públicos.
- Hay piezas que se configuran fuera del repo: la App de GitHub, el token de Jira del titular, la cuenta de servicio del
  bot, dos reglas de automatización y la regla de `main` de cada repo ([guía](../guides/bot-de-desarrollo.md#lo-que-necesita-para-andar)).
- El bot no cambia workflows, porque su App no tiene ese permiso; no prueba a mano, no revierte un despliegue ni arregla
  solo una suite roja.
- Jira se entera de cada subtarea al terminarla: mientras trabaja, el avance se ve en Actions.
