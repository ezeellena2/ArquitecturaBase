// Lo fijo del bot de desarrollo: el proyecto de Jira, los repos, los estados, las etiquetas y los topes.
// Las decisiones (BD1 a BD13) están en el ADR 0035: docs/decisions/0035-bot-de-desarrollo-en-github-actions.md.

export const PROJECT = 'AB';
export const OWNER = 'ezeellena2';
export const REPOS = { back: 'ArquitecturaBase', front: 'ArquitecturaBaseFront' };
export const WORKFLOWS = { program: 'bot-programar.yml', suite: 'deploy.yml' };

// La cuenta de servicio de Atlassian a la que se asignan los tickets del bot (BD13). Las columnas son de todos: las
// reglas de Jira disparan el bot sólo con los tickets asignados a esta cuenta, y el bot no trabaja con uno que no lo
// esté. No tiene credenciales: el bot sigue con el token de Jira del titular (BD10).
export const BOT_ACCOUNT = { id: '712020:ecff8e71-d692-4358-ab09-f954fda3d5b8', name: 'Bot de desarrollo' };

// Los nombres de las columnas del tablero AB. El bot habla con nombres; el cliente de Jira los cambia por ids, que no
// dependen del idioma de la cuenta.
export const STATUS = {
  todo: 'Tareas por hacer',
  toPlan: 'Para planificar',
  planReview: 'Plan por aprobar',
  inProgress: 'En curso',
  inReview: 'En revisión',
  done: 'Finalizada',
};

// Los ids de los estados de AB, los mismos para todos los tipos de ticket. Una columna nueva suma acá su id.
export const STATUS_IDS = {
  [STATUS.todo]: '10003',
  [STATUS.toPlan]: '10006',
  [STATUS.planReview]: '10007',
  [STATUS.inProgress]: '3',
  [STATUS.inReview]: '10005',
  [STATUS.done]: '10004',
};

export const ISSUE_TYPES = { subtask: 'Subtask', bug: 'Error' };
export const ISSUE_TYPE_IDS = { [ISSUE_TYPES.subtask]: '10009', [ISSUE_TYPES.bug]: '10013' };

export const LABELS = {
  bot: 'bot',
  back: 'back',
  front: 'front',
  risk: 'riesgo',
  stuck: 'bot-trabado',
  question: 'bot-pregunta',
  pilot: 'bot-piloto',
  discarded: 'bot-descartada',
  inDev: 'bot-en-dev',
};

export const LIMITS = { fixRounds: 2, subtasks: 8 };
export const MODEL = 'claude-opus-5-5';
export const STATE_PROPERTY = 'ab-bot';
export const SUITE_CONTEXT = 'bot/suite-completa';
export const SUITE_TITLE = /^Suite completa (AB-[1-9]\d{0,5})$/;

// Lo que gobierna al bot y a los agentes: una subtarea que lo cambia frena y lo decide una persona. Sin distinguir
// mayúsculas, porque en Windows `.Claude` y `.claude` son la misma carpeta. Los `AGENTS.md` no entran: las reglas piden
// editarlos con cada área nueva, y su cambio lo ven el revisor y la persona del freno 2 (ADR 0035).
export const PROTECTED_PATHS = /^(\.github\/|\.claude\/)|(^|\/)claude\.md$/i;

// La excepción: una carpeta nueva lleva su guía, el `AGENTS.md` y un `CLAUDE.md` que sólo lo importa (receta de
// instrucciones por carpeta). Ese `CLAUDE.md` nuevo, archivo común con su `AGENTS.md` al lado y fuera de `.github/` y
// `.claude/`, no frena: no le da al agente nada que no pueda escribir en el `AGENTS.md`. Cambiar, borrar o mover uno
// que existe sigue frenando.
export const GUIDE_IMPORT = '@AGENTS.md';

const READ = ['Read', 'Grep', 'Glob'];
const WRITE = [...READ, 'Edit', 'Write', 'Bash'];

// El tope de turnos acota cada agente (unos 150 pasos para programar); el verificador sólo corre comandos (BD7). El
// revisor final mira el cambio entero del ticket, back y front juntos, antes de abrir los PR (BD11).
export const ROLES = {
  planner: { maxTurns: 60, effort: 'high', tools: READ },
  programmer: { maxTurns: 150, effort: 'high', tools: WRITE },
  reviewer: { maxTurns: 60, effort: 'high', tools: [...READ, 'Bash'] },
  fixer: { maxTurns: 80, effort: 'high', tools: WRITE },
  verifier: { maxTurns: 40, effort: 'low', tools: [...READ, 'Bash'] },
  finalReviewer: { maxTurns: 80, effort: 'high', tools: [...READ, 'Bash'] },
};

export const branchFor = (ticket) => `bot/${ticket}`;
export const statusClause = (name) => `status = ${STATUS_IDS[name]}`;
