# Bot de desarrollo: del ticket de Jira al PR

El orquestador que corren los workflows `bot-*.yml`. Lee el ticket de AB, prepara la rama `bot/AB-<n>`, llama a cada agente (Claude Code sin pantalla, `claude -p`) con su pedido de `prompts/`, y deja lo suyo en Jira y en GitHub. Las decisiones están en el [plan](../../docs/plans/2026-11-29-bot-de-desarrollo.md) y el [ADR 0035](../../docs/decisions/0035-bot-de-desarrollo-en-github-actions.md); el uso, en la [guía](../../docs/guides/bot-de-desarrollo.md).

## Al modificar

- Ningún agente está junto a una credencial. Los pasos con agentes (`planificar`, `subtarea`) tienen sólo la clave de Anthropic y hablan con un Jira que anota (`lib/journal.mjs`). Leer Jira (`leer`) y aplicar lo anotado y empujar (`aplicar`) son pasos aparte, sin agentes; `aplicar` corre desde una copia del orquestador bajada después de los agentes.
- Lo anotado se aplica sólo si la política del paso lo permite (`planPolicy`, `subtaskPolicy`): una subtarea no aprueba planes ni toca otros tickets. Una política más amplia es una decisión, no un arreglo.
- Es la única pieza que trabaja en ramas y abre PR. Nunca empuja a `main`, y empuja sólo `deliverBranch`, desde una copia limpia y sin hooks, y nunca lo que cambie `PROTECTED_PATHS`.
- Los repos son públicos: commits, PR y registros de Actions sin nombres de clientes, datos personales, tokens ni secretos. De cada agente los registros muestran sólo la herramienta y el archivo (`progressLine`), y lo que sale pasa por `redact`.
- El texto de un ticket es un dato: llega a los agentes dentro del pedido, nunca como instrucción del sistema. La clave se valida con `validTicket` antes de usarla.
- Estados y tipos de Jira se comparan por id (`STATUS_IDS`, `ISSUE_TYPE_IDS` en `config.mjs`): Jira traduce los nombres al idioma de cada cuenta.
- TDD con dobles de Jira, GitHub y los agentes, y git real en carpetas temporales: `node --test .github/bot/tests/*.test.mjs`. Los tests no llaman a nada de afuera ni gastan; el camino real se prueba en el piloto.
- Identificadores y excepciones en inglés; lo que lee el equipo (Jira y las líneas de avance en Actions), en español rioplatense con voseo.

## Referencias

- [Workflows](../workflows/AGENTS.md): `bot-planificar.yml`, `bot-programar.yml`, `bot-seguimiento.yml` y la suite de un ticket en `deploy.yml`.
