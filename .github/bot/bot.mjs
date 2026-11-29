#!/usr/bin/env node
// Entrada de los workflows bot-*.yml: `node .github/bot/bot.mjs <paso>`. Todo llega por variables de entorno.
//
// Los trabajos con agentes se parten en tres pasos para que los agentes nunca estén junto a una credencial:
//   leer       (Jira)                    deja en BOT_WORK lo que el paso de agentes necesita del ticket;
//   planificar o subtarea (sólo la clave de Anthropic)  corre los agentes y anota lo que haría en Jira;
//   aplicar    (Jira y la App, sin agentes)            empuja la rama desde una copia limpia y aplica lo anotado.
// elegir, cerrar y seguimiento no corren agentes: hablan con Jira y GitHub directo.

import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { LABELS, REPOS, STATUS, branchFor } from './config.mjs';
import { Jira } from './lib/jira.mjs';
import { GitHub } from './lib/github.mjs';
import { createGit, deliverBranch } from './lib/git.mjs';
import { runAgent } from './lib/agent.mjs';
import { JournalDispatcher, JournalJira, planPolicy, replay, subtaskPolicy } from './lib/journal.mjs';
import { choose, close, follow, plan, reportCrash, workSubtask } from './lib/steps.mjs';
import { redact, validTicket } from './lib/text.mjs';

const env = process.env;
const command = process.argv[2];
const log = (line) => console.log(line);
// Lo que pasa de un paso al siguiente del mismo trabajo queda en la carpeta temporal de la corrida.
const workDir = env.BOT_WORK ?? path.join(env.RUNNER_TEMP ?? os.tmpdir(), 'bot');
const work = (name) => path.join(workDir, name);
const dirs = () => ({ back: path.resolve(env.BOT_BACK_DIR), front: path.resolve(env.BOT_FRONT_DIR) });
const jira = () => new Jira({ baseUrl: env.JIRA_BASE_URL, email: env.JIRA_EMAIL, token: env.JIRA_TOKEN });
const github = () => new GitHub({ token: env.BOT_APP_TOKEN });
const writeJson = (name, value) => {
  mkdirSync(workDir, { recursive: true });
  writeFileSync(work(name), JSON.stringify(value));
};
const readJson = (name) => JSON.parse(readFileSync(work(name), 'utf8'));
const output = (values) => {
  if (env.GITHUB_OUTPUT) appendFileSync(env.GITHUB_OUTPUT, Object.entries(values).map(([name, value]) => `${name}=${value}\n`).join(''));
};

async function read() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const parent = await client.issue(ticket);
  const issues = { [ticket]: parent };
  if (env.PASO === 'subtarea') {
    const subtask = validTicket(env.SUBTAREA);
    issues[subtask] = await client.issue(subtask);
    if (issues[subtask].parent === ticket) await client.moveTo(subtask, STATUS.inProgress);
  } else {
    for (const key of parent.subtasks) issues[key] = await client.issue(key);
  }
  writeJson('snapshot.json', { issues, states: { [ticket]: await client.state(ticket) } });
  log(`Leí ${Object.keys(issues).length} tarjetas de Jira.`);
}

async function runWithAgents() {
  const journal = new JournalJira(readJson('snapshot.json'));
  const deps = { jira: journal, dispatcher: new JournalDispatcher(journal.ops), git: createGit(), agent: { run: runAgent }, dirs: dirs(), log };
  let failure = null;
  try {
    if (command === 'planificar') await plan(env.TICKET, deps);
    else await workSubtask(env.TICKET, env.SUBTAREA, deps);
  } catch (error) {
    failure = redact(error.message);
    throw error;
  } finally {
    writeJson('journal.json', { step: command, ticket: env.TICKET, subtask: env.SUBTAREA ?? null, ops: journal.ops, error: failure });
  }
}

async function apply() {
  const ticket = validTicket(env.TICKET);
  const client = jira();
  const step = env.PASO;
  const subtask = step === 'subtarea' ? validTicket(env.SUBTAREA) : null;
  let journal;
  try {
    journal = readJson('journal.json');
    if (journal.step !== step || journal.ticket !== ticket || (subtask && journal.subtask !== subtask)) throw new Error('el anotador es de otro paso');
  } catch (error) {
    await reportCrash(ticket, step, `no dejó lo que hizo (${error.message}).`, { jira: client, subtask });
    process.exitCode = 1;
    return;
  }

  let ops = journal.ops;
  let stop = null;
  if (subtask) {
    const issue = await client.issue(subtask);
    const repo = issue.labels.includes(LABELS.front) ? 'front' : 'back';
    try {
      const delivered = deliverBranch({ cwd: dirs()[repo], repo: REPOS[repo], branch: branchFor(ticket), token: env.BOT_APP_TOKEN, temp: workDir });
      if (delivered.protected) stop = `No empujé la rama: cambia archivos que gobiernan al bot o a los agentes (${delivered.protected.join(', ')}). Eso lo decide una persona.`;
      else log(delivered.pushed ? `Empujé ${branchFor(ticket)}.` : `Nada que empujar: ${delivered.reason}.`);
    } catch (error) {
      stop = `No pude empujar la rama ${branchFor(ticket)}: ${error.message}`;
    }
    // Sin la rama arriba, la subtarea no se da por terminada ni sigue la próxima.
    if (stop) ops = ops.filter((op) => op.op !== 'dispatch' && !(op.op === 'move' && op.status === STATUS.done));
  }

  const parent = await client.issue(ticket);
  const allowed = subtask ? subtaskPolicy({ ticket, subtask }) : planPolicy({ ticket, subtasks: parent.subtasks });
  try {
    const result = await replay(ops, { jira: client, dispatcher: github() }, allowed);
    log(`Apliqué en Jira ${result.applied} cambios.`);
  } catch (error) {
    stop = `Descarté lo que anotó el paso de agentes: ${error.message}`;
  }
  if (!stop && journal.error) stop = `el paso de agentes se cortó: ${journal.error}`;
  if (stop) {
    await reportCrash(ticket, step, stop, { jira: client, subtask });
    process.exitCode = 1;
  }
}

async function main() {
  switch (command) {
    case 'leer':
      return read();
    case 'planificar':
    case 'subtarea':
      return runWithAgents();
    case 'aplicar':
      return apply();
    case 'elegir': {
      const choice = await choose(env.TICKET, { jira: jira(), dispatcher: github(), byBot: (env.TRIGGER_ACTOR ?? '').endsWith('[bot]') });
      output({ action: choice.action, subtask: choice.subtask ?? '', repo: choice.repo ?? '' });
      log(choice.reason ?? (choice.action === 'close' ? 'Todas las subtareas terminaron: toca abrir los PR.' : `Sigue ${choice.subtask} (${choice.repo}).`));
      return choice;
    }
    case 'cerrar':
      return close(env.TICKET, { jira: jira(), github: github(), dispatcher: github(), log });
    case 'seguimiento':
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
    default:
      throw new Error(`Unknown step: ${command}`);
  }
}

try {
  await main();
} catch (error) {
  console.error(`::error::${redact(error.message)}`);
  process.exitCode = 1;
}
