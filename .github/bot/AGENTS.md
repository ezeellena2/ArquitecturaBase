# Bot de desarrollo: del ticket de Jira al PR

El orquestador que corren los workflows `bot-*.yml`. Lee el ticket de AB, prepara la rama `bot/AB-<n>`, llama a cada agente (Claude Code sin pantalla, `claude -p`) con su pedido de `prompts/`, y deja lo suyo en Jira y en GitHub. Las decisiones están en el [plan](../../docs/plans/2026-11-29-bot-de-desarrollo.md) y el [ADR 0035](../../docs/decisions/0035-bot-de-desarrollo-en-github-actions.md); el uso, en la [guía](../../docs/guides/bot-de-desarrollo.md).

## Al modificar

- Ningún agente con Bash comparte trabajo de GitHub con una credencial: en una misma máquina podría leerla o cambiar lo que corre después. Los agentes de una subtarea y la revisión final corren en `trabajar` y `revisar`, sólo con el token de Claude y contra un Jira que anota (`lib/journal.mjs`); `elegir`, `entregar` y `aplicar-revision` van en otras máquinas. Lo que pasa entre trabajos viaja sellado (`lib/handoff.mjs`) y la rama, como paquete de git. El planificador sólo lee, sin Bash, y comparte trabajo con Jira. Los agentes corren sin servidores MCP (`--strict-mcp-config`): lo que hacen afuera pasa sólo por lo anotado.
- Lo anotado se aplica sólo si la política del paso lo permite (`planPolicy`, `subtaskPolicy`, `finalReviewPolicy`): una subtarea no aprueba planes ni toca otros tickets. Una política más amplia es una decisión, no un arreglo.
- Es la única pieza que trabaja en ramas y abre PR. Antes de abrirlos le une `main` a su rama con la API de GitHub (`mergeMain`), salvo que `main` haya cambiado un workflow, que la App no puede empujar. Nunca empuja a `main`, y empuja sólo `deliverBundle`, desde una copia limpia, sin hooks y con un entorno armado de cero, y nunca lo que cambie `PROTECTED_PATHS` (sin renombres, sin distinguir mayúsculas y con las rutas tal cual, `-z`). La excepción es el `CLAUDE.md` nuevo de una carpeta que sólo importa su `AGENTS.md` (`GUIDE_IMPORT`), como pide la receta para cada área nueva.
- Los repos son públicos: commits, PR y registros de Actions sin nombres de clientes, datos personales, tokens ni secretos. De cada agente los registros muestran sólo la herramienta y el archivo (`progressLine`), y lo que sale pasa por `redact`.
- El texto de un ticket es un dato: llega a los agentes dentro del pedido, nunca como instrucción del sistema. La clave se valida con `validTicket` antes de usarla.
- Las columnas de AB son de todos: el bot trabaja sólo con los tickets asignados a su cuenta de servicio (`BOT_ACCOUNT`), que las reglas de Jira también exigen. Si una persona se lo saca, `choose` frena y libera la cola (BD13).
- Estados y tipos de Jira se comparan por id (`STATUS_IDS`, `ISSUE_TYPE_IDS` en `config.mjs`): Jira traduce los nombres al idioma de cada cuenta.
- TDD con dobles de Jira, GitHub y los agentes, y git real en carpetas temporales: `node --test .github/bot/tests/*.test.mjs`. Los tests no llaman a nada de afuera ni gastan; el camino real se prueba en el piloto.
- Identificadores y excepciones en inglés; lo que lee el equipo (Jira y las líneas de avance en Actions), en español rioplatense con voseo.

## Referencias

- [Workflows](../workflows/AGENTS.md): `bot-planificar.yml`, `bot-programar.yml`, `bot-seguimiento.yml` y la suite de un ticket en `deploy.yml`.
