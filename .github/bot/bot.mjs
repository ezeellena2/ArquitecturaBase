#!/usr/bin/env node
// Entrada de los workflows bot-*.yml: `node .github/bot/bot.mjs <paso>`. Todo llega por variables de entorno.
//
// Un agente con Bash nunca comparte trabajo de GitHub con una credencial: en una misma máquina podría leerla o cambiar lo
// que corre después. Una subtarea de «Bot · Programar» pasa por tres trabajos, cada uno en su máquina:
//   elegir    (Jira y la App)                  decide el paso y sella lo que la subtarea necesita del ticket;
//   trabajar  (sólo el token de Claude)        `subtarea` corre los agentes y `sellar` sella lo anotado y empaqueta la rama;
//   entregar  (Jira y la App, sin agentes)     abre el sobre, empuja el paquete y aplica lo anotado si su política lo permite.
// La revisión final del ticket entero (BD11) sigue el mismo corte: `revision` corre el agente sólo con el token de Claude
// y `aplicar-revision`, en otra máquina, aplica lo anotado con su política. No escribe: no hay rama que empaquetar.
// El planificador sólo lee y no tiene Bash: su trabajo lee Jira, corre el agente y aplica (`leer`, `planificar`, `aplicar`).
// cerrar y seguimiento no corren agentes.

import { appendFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { LABELS, OWNER, REPOS, STATUS, branchFor } from './config.mjs';
import { Jira } from './lib/jira.mjs';
import { GitHub } from './lib/github.mjs';
import { createBundle, createGit, deliverBundle } from './lib/git.mjs';
import { runAgent } from './lib/agent.mjs';
import { seal, unseal } from './lib/handoff.mjs';
import { JournalDispatcher, JournalJira, finalReviewPolicy, planPolicy, replay, reviewFingerprint, subtaskPolicy } from './lib/journal.mjs';
import { choose, close, finalReview, follow, keepActiveMoving, plan, releaseQueue, reportCrash, reviewableSubtasks, workSubtask } from './lib/steps.mjs';
import { redact, truncate, validTicket } from './lib/text.mjs';

const env = process.env;
const command = process.argv[2];
const log = (line) => console.log(line);
// Lo que pasa de un paso al siguiente del mismo trabajo queda en la carpeta temporal de la corrida.
const workDir = env.BOT_WORK ?? path.join(env.RUNNER_TEMP ?? os.tmpdir(), 'bot');
const work = (name) => path.join(workDir, name);
const bundlePath = work('rama.bundle');
const dirs = () => ({ back: path.resolve(env.BOT_BACK_DIR), front: path.resolve(env.BOT_FRONT_DIR) });
const jira = () => new Jira({ baseUrl: env.JIRA_BASE_URL, email: env.JIRA_EMAIL, token: env.JIRA_TOKEN });
const github = () => new GitHub({ token: env.BOT_APP_TOKEN });
const sealing = (purpose) => ({ secret: env.CLAUDE_CODE_OAUTH_TOKEN || env.ANTHROPIC_API_KEY, purpose: `${env.GITHUB_RUN_ID}:${purpose}` });
const writeJson = (name, value) => {
  mkdirSync(workDir, { recursive: true });
  writeFileSync(work(name), JSON.stringify(value));
};
const readJson = (name) => JSON.parse(readFileSync(work(name), 'utf8'));
const output = (values) => {
  if (env.GITHUB_OUTPUT) appendFileSync(env.GITHUB_OUTPUT, Object.entries(values).map(([name, value]) => `${name}=${value}\n`).join(''));
};

// Lo que una subtarea necesita del ticket, sin los comentarios del ticket principal: los lee el planificador, no ella.
async function subtaskSnapshot(client, ticket, subtask) {
  const parent = await client.issue(ticket);
  const child = await client.issue(subtask);
  const trim = (issue) => ({ ...issue, description: truncate(issue.description, 20000), comments: [] });
  return { issues: { [ticket]: trim(parent), [subtask]: trim(child) }, states: { [ticket]: await client.state(ticket) } };
}

// Lo que la revisión final necesita: el ticket y todas sus subtareas, sin comentarios. De las subtareas usa el título y
// las etiquetas: la descripción no viaja, porque el sobre va en registros públicos.
async function reviewSnapshot(client, ticket) {
  const parent = await client.issue(ticket);
  const issues = { [ticket]: { ...parent, description: truncate(parent.description, 20000), comments: [] } };
  for (const key of parent.subtasks) issues[key] = { ...(await client.issue(key)), description: '', comments: [] };
  return { issues, states: { [ticket]: await client.state(ticket) } };
}

const CHOSEN = {
  close: 'Todas las subtareas terminaron: toca abrir los PR.',
  review: 'Todas las subtareas terminaron: toca la revisión final del ticket entero.',
};

async function choosePlace() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const deps = { jira: client, dispatcher: github(), byBot: (env.TRIGGER_ACTOR ?? '').endsWith('[bot]') };
  try {
    const choice = await choose(ticket, deps);
    let envelope = '';
    let fingerprint = '';
    if (choice.action === 'subtask') {
      envelope = seal(await subtaskSnapshot(client, ticket, choice.subtask), sealing('sobre'));
      await client.moveTo(choice.subtask, STATUS.inProgress);
    } else if (choice.action === 'review') {
      const snapshot = await reviewSnapshot(client, ticket);
      envelope = seal(snapshot, sealing('sobre'));
      fingerprint = reviewFingerprint(snapshot.states[ticket]);
    } else if (choice.action === 'none' && !choice.waiting) {
      await keepActiveMoving(ticket, deps);
    }
    output({ action: choice.action, subtask: choice.subtask ?? '', repo: choice.repo ?? '', sobre: envelope, huella: fingerprint });
    log(choice.reason ?? CHOSEN[choice.action] ?? `Sigue ${choice.subtask} (${choice.repo}).`);
  } catch (error) {
    output({ action: 'none', subtask: '', repo: '', sobre: '', huella: '' });
    await reportCrash(ticket, 'elegir', redact(error.message), { jira: client }).catch(() => {});
    await releaseQueue(ticket, deps).catch(() => {});
    throw error;
  }
}

async function readForPlan() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const parent = await client.issue(ticket);
  const issues = { [ticket]: parent };
  for (const key of parent.subtasks) issues[key] = await client.issue(key);
  writeJson('snapshot.json', { issues, states: { [ticket]: await client.state(ticket) } });
  log(`Leí ${Object.keys(issues).length} tarjetas de Jira.`);
}

async function runWithAgents(snapshot) {
  const journal = new JournalJira(snapshot);
  const deps = { jira: journal, dispatcher: new JournalDispatcher(journal.ops), git: createGit(), agent: { run: runAgent }, dirs: dirs(), log };
  let failure = null;
  try {
    if (command === 'planificar') await plan(env.TICKET, deps);
    else if (command === 'revision') await finalReview(env.TICKET, deps);
    else await workSubtask(env.TICKET, env.SUBTAREA, deps);
  } catch (error) {
    failure = redact(error.message);
    throw error;
  } finally {
    writeJson('journal.json', { step: command, ticket: env.TICKET, subtask: env.SUBTAREA ?? null, ops: journal.ops, error: failure });
  }
}

// En el trabajo de los agentes, al final y aunque algo haya fallado: lo anotado, sellado, y la rama en un paquete. La
// revisión final no escribe, así que no empaqueta nada.
function sealWork() {
  const step = env.BOT_STEP === 'revision' ? 'revision' : 'subtarea';
  let journal;
  try {
    journal = readJson('journal.json');
  } catch {
    journal = { step, ticket: env.TICKET, subtask: env.SUBTAREA ?? null, ops: [], error: 'el paso de agentes no dejó lo que hizo' };
  }
  output({ anotado: seal(journal, sealing('anotado')) });
  if (step === 'revision') return;
  const repo = env.BOT_REPO === 'front' ? 'front' : 'back';
  try {
    const bundle = createBundle({ cwd: dirs()[repo], branch: branchFor(env.TICKET), out: bundlePath });
    output({ rama: bundle.bundled ? 'si' : 'no' });
    log(bundle.bundled ? 'Empaqueté la rama.' : `No empaqueté la rama: ${bundle.reason}.`);
  } catch (error) {
    output({ rama: 'no' });
    log(`No empaqueté la rama: ${redact(error.message)}`);
  }
}

async function applyPlan() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  let journal;
  try {
    journal = readJson('journal.json');
    if (journal.step !== 'planificar' || journal.ticket !== ticket) throw new Error('lo anotado es de otro paso');
  } catch (error) {
    await reportCrash(ticket, 'planificar', `no dejó lo que hizo (${error.message}).`, { jira: client });
    process.exitCode = 1;
    return;
  }
  const parent = await client.issue(ticket);
  let stop = journal.error ? `el planificador se cortó: ${journal.error}` : null;
  try {
    const result = await replay(journal.ops, { jira: client, dispatcher: null }, planPolicy({ ticket, subtasks: parent.subtasks }));
    log(`Apliqué en Jira ${result.applied} cambios.`);
  } catch (error) {
    stop = `Descarté lo que anotó el planificador: ${error.message}`;
  }
  if (stop) {
    await reportCrash(ticket, 'planificar', stop, { jira: client });
    process.exitCode = 1;
  }
}

async function deliver() {
  const ticket = validTicket(env.TICKET);
  const subtask = validTicket(env.SUBTAREA);
  const client = jira();
  const deps = { jira: client, dispatcher: github() };
  const issue = await client.issue(subtask);
  if (issue.parent !== ticket) throw new Error(`${subtask} is not a subtask of ${ticket}.`);

  let journal;
  try {
    journal = unseal(env.ANOTADO, sealing('anotado'));
    if (journal.step !== 'subtarea' || journal.ticket !== ticket || journal.subtask !== subtask) throw new Error('lo anotado es de otro paso');
  } catch (error) {
    await reportCrash(ticket, 'subtarea', `no dejó lo que hizo (${error.message}).`, { jira: client, subtask });
    await releaseQueue(ticket, deps);
    process.exitCode = 1;
    return;
  }

  let ops = journal.ops;
  let stop = journal.error ? `el paso de agentes se cortó: ${journal.error}` : null;
  const repo = issue.labels.includes(LABELS.front) ? 'front' : 'back';
  if (existsSync(bundlePath)) {
    try {
      const delivered = deliverBundle({ bundle: bundlePath, repo: REPOS[repo], branch: branchFor(ticket), token: env.BOT_APP_TOKEN, temp: workDir });
      if (delivered.protected) stop ??= `No empujé la rama: cambia archivos que gobiernan al bot o a los agentes (${delivered.protected.join(', ')}). Eso lo decide una persona.`;
      else log(delivered.pushed ? `Empujé ${branchFor(ticket)}.` : 'La rama no agrega nada a main.');
    } catch (error) {
      stop ??= `No pude empujar la rama ${branchFor(ticket)}: ${error.message}`;
    }
  } else if (ops.some((op) => op.op === 'move' && op.status === STATUS.done)) {
    stop ??= 'No llegó el paquete con la rama: la subtarea no se da por terminada.';
  }
  // Sin la rama arriba, la subtarea no se da por terminada ni sigue la próxima.
  if (stop) ops = ops.filter((op) => op.op !== 'dispatch' && !(op.op === 'move' && op.status === STATUS.done));

  try {
    const pilot = (await client.issue(ticket)).labels.includes(LABELS.pilot);
    const result = await replay(ops, deps, subtaskPolicy({ ticket, subtask, pilot }));
    log(`Apliqué en Jira ${result.applied} cambios.`);
    // Sin pedir la corrida siguiente ni frenar, el ticket quedaría trabado en silencio.
    if (!stop && !ops.some((op) => op.op === 'dispatch') && !(await client.state(ticket))?.halted) stop = 'la subtarea no dejó un resultado';
  } catch (error) {
    stop = `Descarté lo que anotó el paso de agentes: ${error.message}`;
  }
  if (stop) {
    await reportCrash(ticket, 'subtarea', stop, { jira: client, subtask });
    process.exitCode = 1;
  }
  if ((await client.state(ticket))?.halted) await releaseQueue(ticket, deps);
}

// La revisión final, en otra máquina y sin agentes: abre el sobre y aplica lo anotado que su política permite, con el
// nivel y el piloto del Jira real. Si el ticket cambió mientras corría (otro plan, otra vuelta, una persona lo frenó),
// lo anotado ya no corresponde. Si el paso de agentes se cortó, no pide la corrida siguiente, y si no dejó un resultado,
// el ticket lo dice en vez de quedar trabado en silencio.
async function applyReview() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const deps = { jira: client, dispatcher: github() };
  let journal;
  try {
    journal = unseal(env.ANOTADO, sealing('anotado'));
    if (journal.step !== 'revision' || journal.ticket !== ticket) throw new Error('lo anotado es de otro paso');
  } catch (error) {
    await reportCrash(ticket, 'revisión final', `no dejó lo que hizo (${error.message}).`, { jira: client });
    await releaseQueue(ticket, deps);
    process.exitCode = 1;
    return;
  }

  const parent = await client.issue(ticket);
  const state = (await client.state(ticket)) ?? {};
  if (parent.status !== STATUS.inProgress || !state.programming || state.halted || reviewFingerprint(state) !== env.HUELLA) {
    log('El ticket cambió mientras corría la revisión final: no apliqué lo que anotó.');
    return;
  }
  const subtasks = await reviewableSubtasks(parent, client);
  const policy = finalReviewPolicy({
    ticket,
    subtasks: state.subtasks ?? [],
    rounds: state.finalReview?.rounds ?? 0,
    deep: subtasks.some((subtask) => subtask.labels.includes(LABELS.risk)),
    pilot: parent.labels.includes(LABELS.pilot),
  });
  let stop = journal.error ? `el revisor final se cortó: ${journal.error}` : null;
  try {
    if (!Array.isArray(journal.ops) || !journal.ops.every((op) => op && typeof op === 'object')) throw new Error('lo anotado no es una lista de operaciones');
    const ops = stop ? journal.ops.filter((op) => op.op !== 'dispatch') : journal.ops;
    const result = await replay(ops, deps, policy);
    log(`Apliqué en Jira ${result.applied} cambios.`);
    if (!stop && !ops.some((op) => op.op === 'dispatch') && !(await client.state(ticket))?.halted) stop = 'la revisión final no dejó un resultado';
  } catch (error) {
    stop = `Descarté lo que anotó la revisión final: ${error.message}`;
  }
  if (stop) {
    await reportCrash(ticket, 'revisión final', stop, { jira: client });
    process.exitCode = 1;
  }
  if ((await client.state(ticket))?.halted) await releaseQueue(ticket, deps);
}

async function closeTicket() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const deps = { jira: client, github: github(), dispatcher: github(), log };
  try {
    await close(ticket, deps);
  } catch (error) {
    await reportCrash(ticket, 'cerrar', redact(error.message), { jira: client }).catch(() => {});
    await releaseQueue(ticket, deps).catch(() => {});
    throw error;
  }
}

function followRun() {
  // Sólo cuentan las corridas de deploy.yml de este repo: un fork puede tener un workflow con el mismo nombre.
  if (env.RUN_REPOSITORY !== `${OWNER}/${REPOS.back}` || env.RUN_PATH !== '.github/workflows/deploy.yml' || env.RUN_EVENT === 'pull_request') {
    log('La corrida no es de deploy.yml de este repo: no la sigo.');
    return null;
  }
  return follow(
    { id: env.RUN_ID, title: env.RUN_TITLE, branch: env.RUN_BRANCH, headSha: env.RUN_HEAD_SHA, conclusion: env.RUN_CONCLUSION, url: env.RUN_URL, createdAt: env.RUN_CREATED_AT },
    {
      jira: jira(),
      github: github(),
      log,
      devUrl: env.BOT_DEV_URL,
      health: async () => {
        if (!env.BOT_DEV_URL) return null;
        try {
          return (await fetch(`${env.BOT_DEV_URL.replace(/\/+$/, '')}/health`)).ok;
        } catch {
          return false;
        }
      },
    },
  );
}

async function main() {
  switch (command) {
    case 'elegir': return choosePlace();
    case 'leer': return readForPlan();
    case 'planificar': return runWithAgents(readJson('snapshot.json'));
    case 'aplicar': return applyPlan();
    case 'subtarea': return runWithAgents(unseal(env.SOBRE, sealing('sobre')));
    case 'revision': return runWithAgents(unseal(env.SOBRE, sealing('sobre')));
    case 'sellar': return sealWork();
    case 'entregar': return deliver();
    case 'aplicar-revision': return applyReview();
    case 'cerrar': return closeTicket();
    case 'seguimiento': return followRun();
    default: throw new Error(`Unknown step: ${command}`);
  }
}

try {
  await main();
} catch (error) {
  console.error(`::error::${redact(error.message)}`);
  process.exitCode = 1;
}
