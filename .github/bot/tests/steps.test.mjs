import { test } from 'node:test';
import assert from 'node:assert/strict';
import { choose, close, follow, keepActiveMoving, plan, releaseQueue, reportCrash, workSubtask } from '../lib/steps.mjs';
import { FakeGitHub, FakeJira, failed, fakeAgent, fakeGit, ok, publishedJob } from './fakes.mjs';

function setup({ jira = new FakeJira(), agent = [], github = new FakeGitHub(), git = fakeGit(), healthy = true, byBot = false } = {}) {
  const logs = [];
  return {
    jira,
    github,
    dispatcher: new FakeGitHub(),
    git,
    agent: fakeAgent(agent),
    dirs: { back: '/w/ArquitecturaBase', front: '/w/ArquitecturaBaseFront' },
    log: (line) => logs.push(line),
    logs,
    health: async () => healthy,
    devUrl: 'https://dev.example',
    byBot,
  };
}

const front = { titulo: 'Pasar la fecha al visor', repo: 'front', riesgo: false, descripcion: 'd', criterios: ['muestra la fecha'] };
const back = { titulo: 'Guardar la fecha', repo: 'back', riesgo: true, descripcion: 'd', criterios: ['la guarda'] };
const planned = (overrides = {}) => ({ estado: 'plan', explicacion: '', plan: 'Pasar la fecha al visor.', titulo_publico: 'Fecha al pie del visor', resumen_publico: 'Muestra la fecha.', subtareas: [front, back], ...overrides });
const programmed = ok({ hecho: true, resumen: 'Listo.', tests: ['muestra la fecha'], motivo: '' });
const clean = ok({ errores: [], sugerencias: [], choques: [] });
const green = ok({ ok: true, corrido: ['npm run lint'], fallas: [], ajenas: [] });
const red = ok({ ok: false, corrido: ['npx vitest related'], fallas: [{ prueba: 'PhotoViewer muestra la fecha', salida: 'expected 09/11/2026' }], ajenas: [] });
const fixedResult = ok({ hecho: true, resumen: 'Corregido.', corregidos: ['la fecha'], motivo: '' });

// Un ticket aprobado con dos subtareas: la primera del front y la segunda del back.
function approved(jira, { labels = ['bot'], state = {} } = {}) {
  jira.add('AB-1', { status: 'En curso', labels, subtasks: ['AB-2', 'AB-3'], state: { subtasks: ['AB-2', 'AB-3'], summary: 'Muestra la fecha.', title: 'Fecha al pie del visor', ...state } });
  jira.add('AB-2', { parent: 'AB-1', status: 'Tareas por hacer', labels: ['bot', 'front'], summary: 'Pasar la fecha al visor' });
  jira.add('AB-3', { parent: 'AB-1', status: 'Tareas por hacer', labels: ['bot', 'back', 'riesgo'], summary: 'Guardar la fecha' });
}

test('plan creates the subtasks in order, saves the state and waits for approval', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para el bot', summary: 'Fecha al pie', labels: ['bot-en-dev'] });
  const deps = setup({ jira, agent: [{ role: 'planner', result: ok(planned(), 0.75) }] });

  const result = await plan('AB-1', deps);

  assert.deepEqual(result.planned, ['AB-900', 'AB-901']);
  assert.equal(jira.issues['AB-1'].status, 'Plan por aprobar');
  assert.deepEqual(jira.issues['AB-1'].labels, ['bot']);
  assert.deepEqual(jira.issues['AB-900'].labels, ['bot', 'front']);
  assert.deepEqual(jira.issues['AB-901'].labels, ['bot', 'back', 'riesgo']);
  assert.match(jira.issues['AB-900'].description, /muestra la fecha/);
  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-900', 'AB-901']);
  assert.equal(jira.issues['AB-1'].state.title, 'Fecha al pie del visor');
  assert.equal(jira.issues['AB-1'].state.costs.planner, 0.75);
  const [comment] = jira.commentsOn('AB-1');
  assert.match(comment, /freno 1/);
  assert.match(comment, /AB-900 \[front\] Pasar la fecha al visor/);
  // Con la suscripción no hay un costo por ticket: el equivalente en dólares de la API sólo confunde.
  assert.doesNotMatch(comment, /US\$|[Cc]osto/);
  assert.match(comment, /AB-901 \[back\] Guardar la fecha \(con riesgo\)/);
  assert.equal(deps.agent.calls[0].cwd, '/w/ArquitecturaBase');
  assert.equal(deps.agent.calls[0].extraDir, '/w/ArquitecturaBaseFront');
});

test('plan does nothing unless a main ticket of AB is waiting for the bot', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso' });
  jira.add('AB-2', { status: 'Para el bot', parent: 'AB-1' });
  const deps = setup({ jira });

  assert.equal((await plan('AB-1', deps)).skipped, true);
  assert.equal((await plan('AB-2', deps)).skipped, true);
  await assert.rejects(plan('KAN-1', deps), /Invalid ticket key/);
  assert.equal(jira.comments.length, 0);
});

test('plan sends the ticket back when it lacks information or a board', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para el bot' });
  const deps = setup({ jira, agent: [{ role: 'planner', result: ok(planned({ estado: 'falta-tablero', explicacion: 'Cambia el visor y no hay tablero elegido.', subtareas: [] }), 0.25) }] });

  await plan('AB-1', deps);

  assert.equal(jira.issues['AB-1'].status, 'Tareas por hacer');
  assert.match(jira.commentsOn('AB-1')[0], /no hay tablero elegido[\s\S]*Para el bot/);
  assert.equal(jira.issues['AB-1'].state.costs.planner, 0.25);
  assert.equal(Object.keys(jira.issues).length, 1);
});

test('plan sends the ticket back when the planner does not finish', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para el bot' });
  const deps = setup({ jira, agent: [{ role: 'planner', result: failed('Claude terminó con «error_max_turns».') }] });

  await plan('AB-1', deps);

  assert.equal(jira.issues['AB-1'].status, 'Tareas por hacer');
  assert.match(jira.commentsOn('AB-1')[0], /no terminó/);
});

test('a new plan discards the pending subtasks of the previous one and keeps the finished ones', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para el bot', subtasks: ['AB-2', 'AB-3'], state: { costs: { total: 4 }, halted: true } });
  jira.add('AB-2', { parent: 'AB-1', status: 'Finalizada', labels: ['bot', 'front'] });
  jira.add('AB-3', { parent: 'AB-1', status: 'Tareas por hacer', labels: ['bot', 'back'] });
  const deps = setup({ jira, agent: [{ role: 'planner', result: ok(planned({ subtareas: [front] })) }] });

  await plan('AB-1', deps);

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  assert.ok(!jira.issues['AB-2'].labels.includes('bot-descartada'));
  assert.equal(jira.issues['AB-3'].status, 'Finalizada');
  assert.ok(jira.issues['AB-3'].labels.includes('bot-descartada'));
  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-900']);
  assert.equal(jira.issues['AB-1'].state.costs.total, 5);
  assert.equal(jira.issues['AB-1'].state.halted, false);
});

test('choose takes the first unfinished subtask and its repo', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.issues['AB-2'].status = 'Finalizada';

  const choice = await choose('AB-1', setup({ jira }));

  assert.deepEqual(choice, { action: 'subtask', subtask: 'AB-3', repo: 'back' });
  assert.equal(jira.issues['AB-1'].state.programming, true);
});

test('choose closes the ticket when every subtask is finished or discarded', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.issues['AB-2'].status = 'Finalizada';
  jira.issues['AB-3'].labels.push('bot-descartada');

  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'close' });
});

test('choose stops while a subtask is stuck or waiting for an answer', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  jira.issues['AB-2'].labels.push('bot-trabado');

  const choice = await choose('AB-1', setup({ jira }));

  assert.equal(choice.action, 'none');
  assert.match(choice.reason, /AB-2 está frenada/);
  assert.equal(jira.issues['AB-1'].state.halted, true);
});

test('a halted ticket is resumed by a person, never by a run the bot dispatched', async () => {
  const jira = new FakeJira();
  approved(jira, { labels: ['bot', 'bot-piloto'], state: { programming: true, halted: true } });

  const byBot = await choose('AB-1', setup({ jira, byBot: true }));
  const byPerson = await choose('AB-1', setup({ jira, byBot: false }));

  assert.equal(byBot.action, 'none');
  assert.match(byBot.reason, /frenado: lo retoma una persona/);
  assert.equal(byPerson.action, 'subtask');
  assert.equal(jira.issues['AB-1'].state.halted, false);
});

test('a halted ticket that a person resumes waits for the active one and lets go of the lock', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true, halted: true } });
  jira.add('AB-8', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-80'], programming: true, halted: false } });
  jira.searchResults = [{ key: 'AB-8', status: 'En curso', labels: ['bot'] }];
  const deps = setup({ jira, byBot: false });

  const choice = await choose('AB-1', deps);

  assert.equal(choice.action, 'none');
  assert.deepEqual(deps.dispatcher.dispatches.map(({ inputs }) => inputs.ticket), ['AB-8']);
  assert.deepEqual([jira.issues['AB-1'].state.queued, jira.issues['AB-1'].state.programming, jira.issues['AB-1'].state.halted], [true, false, false]);
});

test('a halt lets the next approved ticket run, and an idle run keeps the active one moving', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true, halted: true } });
  jira.add('AB-6', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-60'], halted: true } });
  jira.add('AB-7', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-70'], queued: true, programming: false } });
  jira.add('AB-8', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-80'], programming: true, halted: false } });
  jira.searchResults = [{ key: 'AB-6' }, { key: 'AB-7' }, { key: 'AB-8' }];
  const deps = setup({ jira });

  assert.equal(await releaseQueue('AB-1', deps), 'AB-7');
  assert.equal(await keepActiveMoving('AB-1', deps), 'AB-8');
  assert.deepEqual(deps.dispatcher.dispatches.map(({ inputs }) => inputs.ticket), ['AB-7', 'AB-8']);
});

test('choose does nothing for a ticket that is not in progress or has no plan', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Plan por aprobar' });
  jira.add('AB-5', { status: 'En curso' });

  assert.equal((await choose('AB-1', setup({ jira }))).action, 'none');
  assert.match((await choose('AB-5', setup({ jira }))).reason, /no tiene un plan del bot/);
});

test('one ticket is programmed at a time: the next waits and keeps the active one moving', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.add('AB-8', { status: 'En curso', labels: ['bot'], state: { programming: true, halted: false } });
  jira.searchResults = [{ key: 'AB-8', status: 'En curso', labels: ['bot'] }];
  const deps = setup({ jira });

  const choice = await choose('AB-1', deps);

  assert.equal(choice.action, 'none');
  assert.deepEqual(deps.dispatcher.dispatches, [{ repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-8' } }]);
  assert.match(jira.commentsOn('AB-1')[0], /En cola: el bot termina primero AB-8/);
  assert.match(jira.searches[0], /issuetype not in subTaskIssueTypes\(\)/);
  assert.match(jira.searches[0], /status = 3/);
});

test('a halted ticket does not hold the queue', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.add('AB-8', { status: 'En curso', labels: ['bot'], state: { programming: true, halted: true } });
  jira.searchResults = [{ key: 'AB-8', status: 'En curso', labels: ['bot'] }];

  assert.equal((await choose('AB-1', setup({ jira }))).action, 'subtask');
});

test('a clean subtask is programmed, reviewed, verified, finished and the next run is requested', async () => {
  const jira = new FakeJira();
  approved(jira);
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: clean }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  assert.deepEqual(deps.git.calls.find(([name]) => name === 'prepare'), ['prepare', '/w/ArquitecturaBaseFront', 'ArquitecturaBaseFront', 'bot/AB-1']);
  assert.deepEqual(deps.git.calls.filter(([name]) => name === 'discard'), [['discard', '/w/ArquitecturaBaseFront', 'base123'], ['discard', '/w/ArquitecturaBaseFront', 'base123']]);
  assert.ok(!deps.git.calls.some(([name]) => name === 'push'));
  assert.equal(deps.agent.calls[0].extraDir, '/w/ArquitecturaBase');
  assert.match(deps.agent.calls[1].prompt, /Revisión: \*\*liviano\*\*/);
  assert.deepEqual(deps.dispatcher.dispatches, [{ repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } }]);
  const comments = jira.commentsOn('AB-2');
  assert.match(comments[0], /Programador[\s\S]*abc1234/);
  assert.match(comments[1], /Revisor \(liviano\): sin errores/);
  assert.match(comments[2], /Verificador: todo en verde/);
  for (const text of comments) assert.doesNotMatch(text, /US\$|[Cc]osto/);
  assert.equal(jira.issues['AB-1'].state.costs.total, 3);
});

test('a subtask with risk gets the deep review', async () => {
  const jira = new FakeJira();
  approved(jira);
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: clean }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-3', deps);

  assert.match(deps.agent.calls[1].prompt, /Revisión: \*\*a fondo\*\*/);
  assert.equal(deps.agent.calls[0].cwd, '/w/ArquitecturaBase');
});

test('the errors of the review go to a new fixer before verifying', async () => {
  const jira = new FakeJira();
  approved(jira);
  const review = ok({ errores: [{ archivo: 'src/a.tsx', problema: 'no pasa la fecha', por_que: 'la subtarea lo pide' }], sugerencias: ['renombrar'], choques: [] });
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: review }, { role: 'fixer', result: fixedResult }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  assert.match(deps.agent.calls[2].prompt, /src\/a\.tsx: no pasa la fecha/);
  assert.match(deps.agent.calls[2].prompt, /vuelta 1 de 2/);
  assert.match(jira.commentsOn('AB-2')[1], /1 error[\s\S]*renombrar/);
});

test('after two fixing rounds that still fail, the subtask stops as stuck', async () => {
  const jira = new FakeJira();
  approved(jira);
  const deps = setup({
    jira,
    agent: [
      { role: 'programmer', result: programmed },
      { role: 'reviewer', result: clean },
      { role: 'verifier', result: red },
      { role: 'fixer', result: fixedResult },
      { role: 'verifier', result: red },
      { role: 'fixer', result: fixedResult },
      { role: 'verifier', result: red },
    ],
  });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(deps.agent.remaining(), 0);
  assert.ok(jira.issues['AB-2'].labels.includes('bot-trabado'));
  assert.notEqual(jira.issues['AB-2'].status, 'Finalizada');
  assert.match(jira.commentsOn('AB-2').at(-1), /Agoté las 2 vueltas[\s\S]*PhotoViewer muestra la fecha/);
  assert.match(jira.commentsOn('AB-1').at(-1), /Frené en AB-2/);
  assert.equal(jira.issues['AB-1'].state.halted, true);
  assert.equal(jira.issues['AB-1'].state.costs.total, 7);
  assert.equal(deps.dispatcher.dispatches.length, 0);
});

test('a finding that contradicts a decision stops for a person, without fixing', async () => {
  const jira = new FakeJira();
  approved(jira);
  const review = ok({ errores: [], sugerencias: [], choques: [{ decision: 'BD4: el bot trabaja en su rama', explicacion: 'el cambio empuja a main' }] });
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: review }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.ok(jira.issues['AB-2'].labels.includes('bot-pregunta'));
  assert.match(jira.commentsOn('AB-2').at(-1), /BD4[\s\S]*lo decide una persona/);
  assert.equal(deps.dispatcher.dispatches.length, 0);
});

test('a subtask that changes what governs the bot stops before the review', async () => {
  const jira = new FakeJira();
  approved(jira);
  const deps = setup({ jira, git: fakeGit({ changed: ['src/a.tsx', '.github/workflows/deploy.yml', 'src/CLAUDE.md'] }), agent: [{ role: 'programmer', result: programmed }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(deps.agent.remaining(), 0);
  assert.ok(jira.issues['AB-2'].labels.includes('bot-pregunta'));
  assert.match(jira.commentsOn('AB-2').at(-1), /\.github\/workflows\/deploy\.yml, src\/CLAUDE\.md[\s\S]*lo decide una persona/);
  assert.doesNotMatch(jira.commentsOn('AB-2').at(-1), /src\/a\.tsx/);
});

test('a test that also fails on main becomes an Error ticket and stops the subtask', async () => {
  const jira = new FakeJira();
  approved(jira);
  const foreign = ok({ ok: false, corrido: ['dotnet test'], fallas: [], ajenas: [{ prueba: 'FormsTests.Algo', evidencia: 'falla igual en main' }] });
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: clean }, { role: 'verifier', result: foreign }] });

  await workSubtask('AB-1', 'AB-2', deps);

  const bug = Object.values(jira.issues).find((issue) => issue.type === 'Error');
  assert.match(bug.summary, /Falla también en main: FormsTests\.Algo/);
  assert.deepEqual(bug.labels, ['bot']);
  assert.ok(jira.issues['AB-2'].labels.includes('bot-trabado'));
  assert.match(jira.commentsOn('AB-2').at(-1), new RegExp(bug.key));
});

test('the programmer that cannot finish leaves its work committed for the delivery and stops', async () => {
  const jira = new FakeJira();
  approved(jira);
  const deps = setup({ jira, agent: [{ role: 'programmer', result: ok({ hecho: false, resumen: '', tests: [], motivo: 'Falta el diseño del visor.' }) }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.ok(deps.git.calls.some(([name, , message]) => name === 'commit' && /wip/.test(message)));
  assert.ok(jira.issues['AB-2'].labels.includes('bot-trabado'));
  assert.match(jira.commentsOn('AB-2').at(-1), /Falta el diseño del visor/);
});

test('a pilot ticket pauses after each subtask', async () => {
  const jira = new FakeJira();
  approved(jira, { labels: ['bot', 'bot-piloto'] });
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: clean }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  assert.equal(deps.dispatcher.dispatches.length, 0);
  assert.equal(jira.issues['AB-1'].state.halted, true);
  assert.match(jira.commentsOn('AB-1').at(-1), /Piloto: frené después de AB-2/);
});

test('a subtask of another ticket is refused', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.add('AB-9', { parent: 'AB-4', labels: ['bot', 'back'] });

  await assert.rejects(workSubtask('AB-1', 'AB-9', setup({ jira })), /not a subtask of AB-1/);
});

test('close opens a pull request per changed repo, starts the full suite and frees the queue', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true, costs: { total: 12.5 } } });
  jira.add('AB-6', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-60'], halted: true } });
  jira.add('AB-7', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-70'], queued: true } });
  jira.searchResults = [{ key: 'AB-6' }, { key: 'AB-7' }];
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
  github.branches['ArquitecturaBaseFront:bot/AB-1'] = 'frontsha';
  github.ahead['ArquitecturaBase:bot/AB-1'] = 2;
  github.ahead['ArquitecturaBaseFront:bot/AB-1'] = 1;
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  const state = jira.issues['AB-1'].state;
  assert.deepEqual(state.prs.map(({ repo, sha }) => [repo, sha]), [['back', 'backsha'], ['front', 'frontsha']]);
  assert.deepEqual(state.suite, { sha: 'backsha', front: 'frontsha' });
  assert.equal(state.programming, false);
  assert.equal(jira.issues['AB-1'].status, 'En revisión');
  assert.deepEqual(github.statuses.map(({ repo, sha, state: value }) => [repo, sha, value]), [['ArquitecturaBase', 'backsha', 'pending'], ['ArquitecturaBaseFront', 'frontsha', 'pending']]);
  assert.match(github.pulls['ArquitecturaBase#10'].title, /^AB-1 · Fecha al pie del visor$/);
  assert.deepEqual(deps.dispatcher.dispatches, [
    { repo: 'ArquitecturaBase', workflow: 'deploy.yml', ref: 'bot/AB-1', inputs: { ticket: 'AB-1', frontend_ref: 'frontsha' } },
    { repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-7' } },
  ]);
  assert.match(jira.commentsOn('AB-1').at(-1), /suite completa[\s\S]*freno 2/);
  assert.doesNotMatch(jira.commentsOn('AB-1').at(-1), /US\$|[Cc]osto/);
});

test('a front-only ticket runs the suite from a back branch equal to main now', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:main'] = 'mainsha';
  github.branches['ArquitecturaBaseFront:bot/AB-1'] = 'frontsha';
  github.ahead['ArquitecturaBaseFront:bot/AB-1'] = 1;
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.equal(github.branches['ArquitecturaBase:bot/AB-1'], 'mainsha');
  assert.deepEqual(jira.issues['AB-1'].state.prs.map(({ repo }) => repo), ['front']);
  assert.deepEqual(jira.issues['AB-1'].state.suite, { sha: 'mainsha', front: 'frontsha' });
  assert.deepEqual(deps.dispatcher.dispatches[0].inputs, { ticket: 'AB-1', frontend_ref: 'frontsha' });
});

test('an old back branch without commits is moved to main before the suite', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:main'] = 'mainsha';
  github.branches['ArquitecturaBase:bot/AB-1'] = 'oldsha';
  github.branches['ArquitecturaBaseFront:bot/AB-1'] = 'frontsha';
  github.ahead['ArquitecturaBaseFront:bot/AB-1'] = 1;
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.deepEqual(github.updated, ['ArquitecturaBase:bot/AB-1']);
  assert.equal(github.branches['ArquitecturaBase:bot/AB-1'], 'mainsha');
});

test('pull request texts never carry a secret', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true, title: 'Fecha sk-ant-api03-abcdefghijkl', summary: 'usa ghs_abcdefghijklmnopqrstuvwxyz0123' } });
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
  github.ahead['ArquitecturaBase:bot/AB-1'] = 1;
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.doesNotMatch(`${github.pulls['ArquitecturaBase#10'].title} ${github.pulls['ArquitecturaBase#10'].body}`, /sk-ant|ghs_/);
});

const suiteState = (prs) => ({ prs, suite: { sha: 'backsha', front: 'bot/AB-1' } });
const suiteRun = (overrides = {}) => ({ title: 'Suite completa AB-1', branch: 'bot/AB-1', headSha: 'backsha', conclusion: 'success', url: 'https://run/1', createdAt: '2026-11-29T10:00:00Z', ...overrides });

test('a green suite marks the pull requests and tells Jira they are ready', async () => {
  const jira = new FakeJira();
  approved(jira, { state: suiteState([{ repo: 'front', number: 10, url: 'u', sha: 'frontsha' }]) });
  const github = new FakeGitHub();
  github.pulls['ArquitecturaBaseFront#10'] = { state: 'open', head: { sha: 'frontsha' } };
  const deps = setup({ jira, github });

  await follow(suiteRun(), deps);

  assert.deepEqual(github.statuses, [{ repo: 'ArquitecturaBaseFront', sha: 'frontsha', state: 'success', description: 'La suite completa dio verde', targetUrl: 'https://run/1' }]);
  assert.match(jira.commentsOn('AB-1').at(-1), /dio verde[\s\S]*freno 2/);
});

test('a red suite blocks the merge and marks the ticket as stuck', async () => {
  const jira = new FakeJira();
  approved(jira, { state: suiteState([{ repo: 'back', number: 11, url: 'u', sha: 'backsha' }]) });
  const github = new FakeGitHub();
  github.pulls['ArquitecturaBase#11'] = { state: 'open', head: { sha: 'backsha' } };
  const deps = setup({ jira, github });

  await follow(suiteRun({ conclusion: 'failure', url: 'https://run/2' }), deps);

  assert.equal(github.statuses[0].state, 'failure');
  assert.ok(jira.issues['AB-1'].labels.includes('bot-trabado'));
  assert.match(jira.commentsOn('AB-1').at(-1), /falló[\s\S]*no se puede unir/);
});

test('a suite that did not test what the bot asked for does not count, and a cancelled one only warns', async () => {
  const jira = new FakeJira();
  approved(jira, { state: suiteState([{ repo: 'back', number: 11, url: 'u', sha: 'backsha' }]) });
  const github = new FakeGitHub();
  github.pulls['ArquitecturaBase#11'] = { state: 'open', head: { sha: 'backsha' } };
  const deps = setup({ jira, github });

  await follow(suiteRun({ branch: 'main' }), deps);
  await follow(suiteRun({ headSha: 'othersha' }), deps);
  assert.equal(jira.comments.length, 0);
  await follow(suiteRun({ conclusion: 'cancelled' }), deps);

  assert.equal(github.statuses.length, 0);
  assert.equal(jira.comments.length, 1);
  assert.match(jira.commentsOn('AB-1')[0], /no terminó[\s\S]*Re-run/);
  assert.ok(!jira.issues['AB-1'].labels.includes('bot-trabado'));
});

test('a dev deploy that published the merged pull requests asks for the manual test', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En revisión', labels: ['bot'], state: { prs: [{ repo: 'front', number: 10, url: 'u', sha: 's' }] } });
  jira.searchResults = [{ key: 'AB-1', status: 'En revisión', labels: ['bot'] }];
  const github = new FakeGitHub();
  github.pulls['ArquitecturaBaseFront#10'] = { state: 'closed', merged_at: '2026-11-29T09:00:00Z', head: { sha: 's' } };
  github.runJobs = [publishedJob()];
  github.branches['ArquitecturaBase:bot/AB-1'] = 'mainsha';
  const deps = setup({ jira, github });

  await follow({ id: '5', title: 'Merge pull request', branch: 'main', conclusion: 'success', url: 'https://run/5', createdAt: '2026-11-29T09:05:00Z' }, deps);

  assert.ok(jira.issues['AB-1'].labels.includes('bot-en-dev'));
  assert.match(jira.commentsOn('AB-1').at(-1), /Se publicó en dev[\s\S]*freno 3/);
  assert.deepEqual(github.deleted, ['ArquitecturaBase:bot/AB-1']);
  assert.match(jira.searches[0], /status = 10005/);
});

test('a dev deploy that started before the merge, skipped the package or was cancelled changes nothing', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En revisión', labels: ['bot'], state: { prs: [{ repo: 'back', number: 11, url: 'u', sha: 's' }] } });
  jira.searchResults = [{ key: 'AB-1', status: 'En revisión', labels: ['bot'] }];
  const github = new FakeGitHub();
  github.pulls['ArquitecturaBase#11'] = { state: 'closed', merged_at: '2026-11-29T09:10:00Z', head: { sha: 's' } };
  github.runJobs = [publishedJob()];
  const deps = setup({ jira, github });
  const run = { id: '5', title: 'otro', branch: 'main', conclusion: 'success', url: 'https://run/5', createdAt: '2026-11-29T09:05:00Z' };

  await follow(run, deps);
  github.pulls['ArquitecturaBase#11'].merged_at = '2026-11-29T09:00:00Z';
  github.runJobs = [publishedJob('skipped')];
  await follow(run, deps);
  github.runJobs = [];
  await follow({ ...run, conclusion: 'cancelled' }, deps);

  assert.equal(jira.comments.length, 0);
  assert.ok(!jira.issues['AB-1'].labels.includes('bot-en-dev'));
});

test('a crash marks the subtask and the ticket so the queue moves on', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });

  await reportCrash('AB-1', 'subtarea', 'se acabó el tiempo', { jira, subtask: 'AB-2' });

  assert.ok(jira.issues['AB-2'].labels.includes('bot-trabado'));
  assert.match(jira.commentsOn('AB-1').at(-1), /se cortó en «subtarea»: se acabó el tiempo/);
  assert.equal(jira.issues['AB-1'].state.halted, true);
});
