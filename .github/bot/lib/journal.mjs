// En los pasos con agentes no hay credenciales: el orquestador habla con un Jira de mentira que anota lo que haría
// (`JournalJira`) y un paso posterior, sin agentes, lo aplica (`replay`). Lo anotado llega desde una máquina donde
// corrió un agente, así que se aplica sólo lo que la política de ese paso permite.

import { ISSUE_TYPES, LABELS, LIMITS, REPOS, STATUS, WORKFLOWS } from '../config.mjs';
import { truncate } from './text.mjs';

const PLACEHOLDER = /AB-NUEVA-\d+/g;

// Lo que una subtarea necesita del ticket. De ella viajan sus últimos comentarios, recortados para que el sobre no crezca:
// al retomarla, ahí están la revisión que la frenó y lo que contestó una persona. Los del ticket principal los lee el
// planificador, no ella.
export async function subtaskSnapshot(client, ticket, subtask) {
  const parent = await client.issue(ticket);
  const child = await client.issue(subtask);
  const trim = (issue, comments) => ({ ...issue, description: truncate(issue.description, 20000), comments });
  const recent = child.comments.slice(-20).map((comment) => ({ ...comment, body: truncate(comment.body, 3000) }));
  return { issues: { [ticket]: trim(parent, []), [subtask]: trim(child, recent) }, states: { [ticket]: await client.state(ticket) } };
}

export class JournalJira {
  constructor(snapshot) {
    this.snapshot = snapshot;
    this.ops = [];
    this.created = 0;
  }

  async issue(key) {
    const issue = this.snapshot.issues?.[key];
    if (!issue) throw new Error(`${key} is not in the snapshot.`);
    return structuredClone(issue);
  }

  async state(key) {
    return structuredClone(this.snapshot.states?.[key] ?? null);
  }

  async comment(key, text) {
    this.ops.push({ op: 'comment', key, text });
  }

  async moveTo(key, status) {
    this.ops.push({ op: 'move', key, status });
  }

  async labels(key, { add = [], remove = [] }) {
    this.ops.push({ op: 'labels', key, add, remove });
  }

  async create({ parent = null, type, summary, description, labels }) {
    const placeholder = `AB-NUEVA-${++this.created}`;
    this.ops.push({ op: 'create', placeholder, parent, type, summary, description, labels });
    return placeholder;
  }

  async updateState(key, { set = {}, addCosts = {} }) {
    this.ops.push({ op: 'state', key, set, addCosts });
  }

  async search() {
    throw new Error('A step with agents cannot search Jira.');
  }
}

export class JournalDispatcher {
  constructor(ops) {
    this.ops = ops;
  }

  async dispatch(repo, workflow, ref, inputs) {
    this.ops.push({ op: 'dispatch', repo, workflow, ref, inputs });
  }
}

const subsetOf = (values, allowed) => Array.isArray(values) && values.every((value) => allowed.includes(value));
const isText = (value) => typeof value === 'string';

// Lo que puede anotar el planificador: sus subtareas y su comentario, y mover el ticket a «Plan por aprobar» o de vuelta.
// El estado que guarda es el de un plan nuevo: sus subtareas recién creadas, sin PR, sin suite y con la cola libre.
export function planPolicy({ ticket, subtasks }) {
  const created = [];
  const own = (key) => key === ticket || subtasks.includes(key);
  const freshPlan = (set) => Object.entries(set).every(([field, value]) => {
    switch (field) {
      case 'title': case 'summary': case 'plan': return isText(value);
      case 'subtasks': return Array.isArray(value) && value.length === created.length && value.every((key, index) => key === created[index]);
      case 'prs': return Array.isArray(value) && value.length === 0;
      case 'suite': case 'finalReview': return value === null;
      case 'programming': case 'halted': case 'queued': return value === false;
      default: return false;
    }
  });
  return (op) => {
    switch (op.op) {
      case 'comment': return own(op.key) && isText(op.text);
      case 'move': return (op.key === ticket && [STATUS.todo, STATUS.planReview].includes(op.status)) || (subtasks.includes(op.key) && op.status === STATUS.done);
      case 'labels': return op.key === ticket
        ? subsetOf(op.add, [LABELS.bot]) && subsetOf(op.remove, [LABELS.stuck, LABELS.question, LABELS.inDev])
        : subtasks.includes(op.key) && subsetOf(op.add, [LABELS.discarded]) && subsetOf(op.remove, []);
      case 'create': {
        const fits = op.parent === ticket && op.type === ISSUE_TYPES.subtask && created.length < LIMITS.subtasks && /^AB-NUEVA-\d+$/.test(op.placeholder ?? '')
          && subsetOf(op.labels, [LABELS.bot, LABELS.back, LABELS.front, LABELS.risk]) && isText(op.summary) && isText(op.description);
        if (fits) created.push(op.placeholder);
        return fits;
      }
      case 'state': return op.key === ticket && op.set && typeof op.set === 'object' && freshPlan(op.set) && numbers(op.addCosts);
      default: return false;
    }
  };
}

const isNextRun = (op, ticket) => op.repo === REPOS.back && op.workflow === WORKFLOWS.program && op.ref === 'main' && op.inputs?.ticket === ticket && Object.keys(op.inputs).length === 1;

// Lo que puede anotar una subtarea: moverse a sí misma, frenarse, comentar, cargar un Error y pedir una vez la corrida
// siguiente del mismo ticket. Esa corrida, sólo con la subtarea terminada, que ya no vuelve atrás, y nunca en un piloto:
// si no, un agente engañado la repetiría sin fin o se saltearía la pausa. Nunca mover el ticket principal ni
// destrabarlo: aprobar un plan y retomar son de una persona. `pilot` sale del Jira real.
export function subtaskPolicy({ ticket, subtask, pilot = false }) {
  let creations = 0;
  let dispatches = 0;
  let finished = false;
  return (op) => {
    switch (op.op) {
      case 'comment': return [ticket, subtask].includes(op.key) && isText(op.text);
      case 'move': {
        const fits = !finished && op.key === subtask && [STATUS.inProgress, STATUS.inReview, STATUS.done].includes(op.status);
        if (fits && op.status === STATUS.done) finished = true;
        return fits;
      }
      case 'labels': return op.key === subtask && subsetOf(op.add, [LABELS.stuck, LABELS.question]) && subsetOf(op.remove, []);
      case 'create': return !op.parent && op.type === ISSUE_TYPES.bug && ++creations <= 1 && subsetOf(op.labels, [LABELS.bot]) && isText(op.summary) && isText(op.description);
      case 'state': return op.key === ticket && op.set && typeof op.set === 'object' && subsetOf(Object.keys(op.set), ['halted']) && Object.values(op.set).every((value) => value === true) && numbers(op.addCosts);
      case 'dispatch': return finished && !pilot && isNextRun(op, ticket) && ++dispatches <= 1;
      default: return false;
    }
  };
}

// Lo que identifica la revisión final que eligió `elegir`: si cambia mientras corre (otro plan, otra vuelta, otro
// resultado), lo que anotó ya no corresponde, y una revisión aplicada no se vuelve a aplicar.
export function reviewFingerprint(state) {
  return canonical({ subtasks: state?.subtasks ?? [], finalReview: state?.finalReview ?? null });
}

// Lo que puede anotar la revisión final (BD11). Comentar y frenar su ticket, y un solo resultado: sin errores (la misma
// vuelta), arreglos (una subtarea por repo con errores, con `riesgo` si el ticket lo tiene, y la vuelta siguiente, sólo
// antes del tope), agotada (sólo en el tope) o una consulta. La corrida siguiente, sólo después de un resultado que
// sigue y nunca en un piloto ni con el ticket frenado. Así un agente engañado no la repite sin fin, no saca subtareas ni
// les baja el nivel de revisión. `deep` y `pilot` salen del Jira real, no de lo anotado.
export function finalReviewPolicy({ ticket, subtasks, rounds = 0, deep = false, pilot = false }) {
  const created = [];
  const repos = [];
  let outcome = null;
  let halted = false;
  let dispatches = 0;
  const outcomes = () => [
    { halted: true },
    ...(created.length ? [] : [{ finalReview: { rounds, ok: true } }, { halted: true, finalReview: { rounds, ok: false, question: true } }]),
    ...(!created.length && rounds >= LIMITS.fixRounds ? [{ halted: true, finalReview: { rounds, ok: false, exhausted: true } }] : []),
    ...(created.length && rounds < LIMITS.fixRounds ? [{ subtasks: [...subtasks, ...created], finalReview: { rounds: rounds + 1, ok: false } }] : []),
  ];
  const allowed = (op) => {
    switch (op.op) {
      case 'comment': return op.key === ticket && isText(op.text);
      case 'labels': return op.key === ticket && subsetOf(op.add, [LABELS.stuck, LABELS.question]) && subsetOf(op.remove, []);
      case 'create': {
        const labels = Array.isArray(op.labels) ? op.labels : [];
        const repo = labels.filter((label) => [LABELS.back, LABELS.front].includes(label));
        const fits = outcome === null && rounds < LIMITS.fixRounds && op.parent === ticket && op.type === ISSUE_TYPES.subtask
          && /^AB-NUEVA-\d+$/.test(op.placeholder ?? '') && !created.includes(op.placeholder)
          && subsetOf(labels, [LABELS.bot, LABELS.back, LABELS.front, LABELS.risk]) && new Set(labels).size === labels.length
          && labels.includes(LABELS.bot) && labels.includes(LABELS.risk) === deep && repo.length === 1 && !repos.includes(repo[0])
          && isText(op.summary) && isText(op.description);
        if (fits) {
          created.push(op.placeholder);
          repos.push(repo[0]);
        }
        return fits;
      }
      case 'state': {
        if (op.key !== ticket || !numbers(op.addCosts)) return false;
        const match = outcomes().find((candidate) => canonical(op.set) === canonical(candidate));
        if (!match || (match.finalReview && outcome)) return false;
        if (match.finalReview) outcome = match.finalReview.ok ? 'ok' : match.subtasks ? 'fixes' : 'stopped';
        if (match.halted) halted = true;
        return true;
      }
      case 'dispatch': return ['ok', 'fixes'].includes(outcome) && !halted && !pilot && isNextRun(op, ticket) && ++dispatches <= 1;
      default: return false;
    }
  };
  // Al final: una subtarea de arreglo sólo con la vuelta que la guarda, y nada de frenar después de pedir la corrida.
  allowed.complete = () => (!created.length || outcome === 'fixes') && !(dispatches && halted);
  return allowed;
}

// Para comparar lo anotado con lo esperado sin depender del orden de las claves.
function canonical(value) {
  return JSON.stringify(value ?? null, (_, inner) => (inner && typeof inner === 'object' && !Array.isArray(inner)
    ? Object.fromEntries(Object.entries(inner).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0)))
    : inner));
}

function numbers(costs) {
  return costs && typeof costs === 'object' && Object.values(costs).every((value) => typeof value === 'number' && Number.isFinite(value) && value >= 0);
}

// Aplica lo anotado en orden. Las claves AB-NUEVA-n se cambian por las que dio Jira al crear. Si algo no lo permite la
// política, no se aplica nada.
export async function replay(ops, { jira, dispatcher }, allowed) {
  if (!Array.isArray(ops)) throw new Error('The journal is not a list.');
  const refused = ops.filter((op) => !allowed(op));
  if (refused.length) throw new Error(`The journal has ${refused.length} operation(s) this step may not do: ${refused.map((op) => op.op).join(', ')}.`);
  if (allowed.complete && !allowed.complete()) throw new Error('The journal does not end in an outcome this step may leave.');

  const created = new Map();
  const resolve = (value) => {
    if (typeof value === 'string') return value.replace(PLACEHOLDER, (placeholder) => created.get(placeholder) ?? placeholder);
    if (Array.isArray(value)) return value.map(resolve);
    if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([key, inner]) => [key, resolve(inner)]));
    return value;
  };

  for (const raw of ops) {
    const op = resolve(raw);
    switch (op.op) {
      case 'comment': await jira.comment(op.key, op.text); break;
      case 'move': await jira.moveTo(op.key, op.status); break;
      case 'labels': await jira.labels(op.key, { add: op.add, remove: op.remove }); break;
      case 'create': created.set(raw.placeholder, await jira.create({ parent: op.parent, type: op.type, summary: op.summary, description: op.description, labels: op.labels })); break;
      case 'state': await jira.updateState(op.key, { set: op.set, addCosts: op.addCosts }); break;
      case 'dispatch': await dispatcher.dispatch(op.repo, op.workflow, op.ref, op.inputs); break;
      default: throw new Error(`Unknown journal operation: ${op.op}`);
    }
  }
  return { applied: ops.length, created: Object.fromEntries(created) };
}
