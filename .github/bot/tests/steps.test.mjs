import { test } from 'node:test';
import assert from 'node:assert/strict';
import { BOT_ACCOUNT } from '../config.mjs';
import { choose, close, finalReview, follow, keepActiveMoving, plan, releaseQueue, reportCrash, workSubtask } from '../lib/steps.mjs';
import { FakeGitHub, FakeJira, failed, fakeAgent, fakeGit, ok, publishedJob } from './fakes.mjs';

const bot = BOT_ACCOUNT.id;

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

// Un ticket aprobado y asignado al bot, con dos subtareas: la primera del front y la segunda del back.
function approved(jira, { labels = ['bot'], state = {} } = {}) {
  jira.add('AB-1', { status: 'En curso', assignee: bot, labels, subtasks: ['AB-2', 'AB-3'], state: { subtasks: ['AB-2', 'AB-3'], summary: 'Muestra la fecha.', title: 'Fecha al pie del visor', ...state } });
  jira.add('AB-2', { parent: 'AB-1', status: 'Tareas por hacer', labels: ['bot', 'front'], summary: 'Pasar la fecha al visor' });
  jira.add('AB-3', { parent: 'AB-1', status: 'Tareas por hacer', labels: ['bot', 'back', 'riesgo'], summary: 'Guardar la fecha' });
}

test('plan creates the subtasks in order, saves the state and waits for approval', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar', assignee: bot, summary: 'Fecha al pie', labels: ['bot-en-dev'] });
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
  // Un plan nuevo empieza sin revisión final.
  assert.equal(jira.issues['AB-1'].state.finalReview, null);
  assert.equal(deps.agent.calls[0].cwd, '/w/ArquitecturaBase');
  assert.equal(deps.agent.calls[0].extraDir, '/w/ArquitecturaBaseFront');
});

test('plan does nothing unless a main ticket of AB is waiting for the bot', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso', assignee: bot });
  jira.add('AB-2', { status: 'Para planificar', assignee: bot, parent: 'AB-1' });
  const deps = setup({ jira });

  assert.equal((await plan('AB-1', deps)).skipped, true);
  assert.equal((await plan('AB-2', deps)).skipped, true);
  await assert.rejects(plan('KAN-1', deps), /Invalid ticket key/);
  assert.equal(jira.comments.length, 0);
});

// BD13: las columnas son de todos; el bot trabaja sólo con los tickets que tienen su cuenta asignada.
test('plan does nothing with a ticket that is not assigned to the bot', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar' });
  jira.add('AB-2', { status: 'Para planificar', assignee: 'otra-persona' });
  const deps = setup({ jira });

  assert.match((await plan('AB-1', deps)).reason, /AB-1 no está asignado a «Bot de desarrollo»/);
  assert.equal((await plan('AB-2', deps)).skipped, true);
  assert.equal(deps.agent.calls.length, 0);
  assert.equal(jira.comments.length, 0);
  assert.equal(jira.issues['AB-1'].status, 'Para planificar');
});

test('plan sends the ticket back when it lacks information or a board', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar', assignee: bot });
  const deps = setup({ jira, agent: [{ role: 'planner', result: ok(planned({ estado: 'falta-tablero', explicacion: 'Cambia el visor y no hay tablero elegido.', subtareas: [] }), 0.25) }] });

  await plan('AB-1', deps);

  assert.equal(jira.issues['AB-1'].status, 'Tareas por hacer');
  assert.match(jira.commentsOn('AB-1')[0], /no hay tablero elegido[\s\S]*Para planificar/);
  assert.equal(jira.issues['AB-1'].state.costs.planner, 0.25);
  assert.equal(Object.keys(jira.issues).length, 1);
});

test('plan sends the ticket back when the planner does not finish', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar', assignee: bot });
  const deps = setup({ jira, agent: [{ role: 'planner', result: failed('Claude terminó con «error_max_turns».') }] });

  await plan('AB-1', deps);

  assert.equal(jira.issues['AB-1'].status, 'Tareas por hacer');
  assert.match(jira.commentsOn('AB-1')[0], /no terminó/);
});

test('a new plan discards the pending subtasks of the previous one and keeps the finished ones', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar', assignee: bot, subtasks: ['AB-2', 'AB-3'], state: { costs: { total: 4 }, halted: true } });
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

test('choose asks for the final review when the ticket had more than one subtask', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.issues['AB-2'].status = 'Finalizada';
  jira.issues['AB-3'].status = 'Finalizada';

  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'review' });
  assert.equal(jira.issues['AB-1'].state.programming, true);
});

test('choose counts the finished subtasks of an earlier plan, but not the ones a person added', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { subtasks: ['AB-3'], programming: true } });
  jira.issues['AB-2'].status = 'Finalizada';
  jira.issues['AB-3'].status = 'Finalizada';

  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'review' });

  jira.issues['AB-2'].labels = [];
  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'close' });
});

test('choose closes after a final review that passed, or that ran out of rounds or asked and a person resumed', async () => {
  for (const finalReview of [{ rounds: 1, ok: true }, { rounds: 2, ok: false, exhausted: true }, { rounds: 0, ok: false, question: true }]) {
    const jira = new FakeJira();
    approved(jira, { state: { programming: true, finalReview } });
    jira.issues['AB-2'].status = 'Finalizada';
    jira.issues['AB-3'].status = 'Finalizada';

    assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'close' }, JSON.stringify(finalReview));
  }
});

test('choose stops while the ticket itself is stuck or waiting for an answer', async () => {
  const jira = new FakeJira();
  approved(jira, { labels: ['bot', 'bot-pregunta'], state: { programming: true } });

  const choice = await choose('AB-1', setup({ jira }));

  assert.equal(choice.action, 'none');
  assert.match(choice.reason, /AB-1 está frenado \(bot-pregunta\)/);
  assert.equal(jira.issues['AB-1'].state.halted, true);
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
  jira.add('AB-1', { status: 'Plan por aprobar', assignee: bot });
  jira.add('AB-5', { status: 'En curso', assignee: bot });

  assert.equal((await choose('AB-1', setup({ jira }))).action, 'none');
  assert.match((await choose('AB-5', setup({ jira }))).reason, /no tiene un plan del bot/);
});

// Sacarle el ticket al bot lo frena al terminar el paso en curso, y su lugar en la cola queda libre para el siguiente.
test('choose stops a ticket that a person took back from the bot and lets the queue move on', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  jira.issues['AB-1'].assignee = 'otra-persona';
  jira.add('AB-7', { status: 'En curso', assignee: bot, labels: ['bot'], state: { subtasks: ['AB-70'], queued: true, programming: false } });
  jira.searchResults = [{ key: 'AB-7' }];
  const deps = setup({ jira });

  const choice = await choose('AB-1', deps);

  assert.equal(choice.action, 'none');
  assert.match(choice.reason, /AB-1 no está asignado a «Bot de desarrollo»/);
  assert.equal(jira.issues['AB-1'].state.programming, false);
  assert.deepEqual(deps.dispatcher.dispatches.map(({ inputs }) => inputs.ticket), ['AB-7']);
  assert.equal(jira.comments.length, 0);
});

test('choose leaves alone a ticket without the bot assigned that was not programming', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.issues['AB-1'].assignee = null;
  const deps = setup({ jira });

  assert.equal((await choose('AB-1', deps)).action, 'none');
  assert.equal(jira.issues['AB-1'].state.programming, undefined);
  assert.deepEqual([deps.dispatcher.dispatches.length, jira.searches.length, jira.comments.length], [0, 0, 0]);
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
  // Un ticket que una persona le sacó al bot no ocupa la cola.
  assert.ok(jira.searches[0].includes(`assignee = "${bot}"`), jira.searches[0]);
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

test('a resumed subtask gives the programmer and the reviewer its comments: the review that stopped it and the answer of a person', async () => {
  const jira = new FakeJira();
  approved(jira);
  jira.issues['AB-2'].comments = [
    { author: 'Equipo', body: '[Bot de desarrollo] Revisor (liviano): 1 error.\n\nErrores:\n- PhotoViewer.tsx:12: la fecha sale en UTC', created: '2026-12-01T10:00:00.000-0300' },
    { author: 'Equipo', body: 'Que la fecha se muestre en la hora local.', created: '2026-12-01T11:00:00.000-0300' },
  ];
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: clean }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-2', deps);

  for (const call of deps.agent.calls.slice(0, 2)) {
    assert.match(call.prompt, /PhotoViewer\.tsx:12: la fecha sale en UTC/);
    assert.match(call.prompt, /Que la fecha se muestre en la hora local\./);
  }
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
  const review = ok({ errores: [{ archivo: 'src/a.tsx:12', problema: 'no pasa la fecha', por_que: 'la subtarea lo pide', arreglo: 'pasarle la fecha al pie' }], sugerencias: ['renombrar'], choques: [] });
  const deps = setup({ jira, agent: [{ role: 'programmer', result: programmed }, { role: 'reviewer', result: review }, { role: 'fixer', result: fixedResult }, { role: 'verifier', result: green }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  // Cada error llega al arreglador con su línea y qué hacer (BD12).
  assert.match(deps.agent.calls[2].prompt, /src\/a\.tsx:12: no pasa la fecha \(la subtarea lo pide\)\. Arreglo: pasarle la fecha al pie/);
  assert.match(deps.agent.calls[2].prompt, /vuelta 1 de 2/);
  assert.match(jira.commentsOn('AB-2')[1], /1 error[\s\S]*Arreglo: pasarle la fecha al pie[\s\S]*renombrar/);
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
  const deps = setup({ jira, git: fakeGit({ protectedFiles: ['.github/workflows/deploy.yml', 'src/CLAUDE.md'] }), agent: [{ role: 'programmer', result: programmed }] });

  await workSubtask('AB-1', 'AB-2', deps);

  assert.equal(deps.agent.remaining(), 0);
  assert.ok(jira.issues['AB-2'].labels.includes('bot-pregunta'));
  assert.match(jira.commentsOn('AB-2').at(-1), /\.github\/workflows\/deploy\.yml, src\/CLAUDE\.md[\s\S]*lo decide una persona/);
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

// Las dos subtareas de approved(), terminadas: toca la revisión final del ticket entero.
function finished(jira, options) {
  approved(jira, options);
  jira.issues['AB-2'].status = 'Finalizada';
  jira.issues['AB-3'].status = 'Finalizada';
}
const verified = [
  { repo: 'front', criterio: 'Cuando abro una foto, entonces veo la fecha al pie', verificado: true, evidencia: 'PhotoViewer.tsx:40, PhotoViewer.test.tsx' },
  { repo: 'back', criterio: 'Cuando llega una foto, entonces se guarda su fecha', verificado: true, evidencia: 'RespuestaDto.cs:12, RespuestaTests' },
];
const finalClean = ok({ errores: [], sugerencias: ['Un solo nombre para la fecha'], choques: [], criterios: verified });
const finalErrors = ok({
  errores: [
    { repo: 'back', archivo: 'src/ArquitecturaBase.Api/Contracts/Respuestas/RespuestaDto.cs:12', problema: 'manda la fecha sin zona', por_que: 'el front la espera en UTC', arreglo: 'mandarla en UTC' },
    { repo: 'front', archivo: 'src/features/business-forms/api/schemas.ts:30', problema: 'el esquema no acepta null', por_que: 'la Api manda null sin foto', arreglo: 'aceptar null' },
  ],
  sugerencias: [],
  choques: [],
  criterios: verified,
});
// Un criterio del front sin código ni test que lo pruebe, y ningún error.
const finalUnverified = ok({
  errores: [],
  sugerencias: [],
  choques: [],
  criterios: [verified[1], { repo: 'front', criterio: 'Cuando abro una foto, entonces veo la fecha al pie', verificado: false, evidencia: 'no hay un test que lo pruebe' }],
});

test('a clean final review looks at both repos and asks for the next run, which opens the pull requests', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true, plan: 'Pasar la fecha al visor y guardarla.' } });
  jira.issues['AB-2'].description = 'Mostrar la fecha.\n\nCriterios:\n- Cuando abro una foto, entonces veo la fecha al pie';
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalClean }] });

  assert.deepEqual(await finalReview('AB-1', deps), { reviewed: 'AB-1' });

  const [call] = deps.agent.calls;
  assert.equal(call.cwd, '/w/ArquitecturaBase');
  assert.equal(call.extraDir, '/w/ArquitecturaBaseFront');
  assert.match(call.prompt, /Pasar la fecha al visor y guardarla\./);
  assert.match(call.prompt, /AB-2 \[front\] Pasar la fecha al visor/);
  assert.match(call.prompt, /AB-3 \[back\] Guardar la fecha/);
  // Lee los criterios de cada subtarea, que están en su descripción (BD12).
  assert.match(call.prompt, /AB-2 \[front\] Pasar la fecha al visor\n {2}Mostrar la fecha\.\n {2}\n {2}Criterios:\n {2}- Cuando abro una foto, entonces veo la fecha al pie/);
  assert.deepEqual(deps.git.calls.filter(([name]) => name === 'prepare').map(([, cwd, repo, branch]) => [cwd, repo, branch]), [
    ['/w/ArquitecturaBase', 'ArquitecturaBase', 'bot/AB-1'],
    ['/w/ArquitecturaBaseFront', 'ArquitecturaBaseFront', 'bot/AB-1'],
  ]);
  // El revisor final no escribe: lo que deje se descarta en los dos repos.
  assert.deepEqual(deps.git.calls.filter(([name]) => name === 'discard').map(([, cwd]) => cwd), ['/w/ArquitecturaBase', '/w/ArquitecturaBaseFront']);
  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 0, ok: true });
  const [comment] = jira.commentsOn('AB-1');
  assert.match(comment, /Revisor final \(a fondo, revisión 1\): sin errores y 1 sugerencia/);
  assert.match(comment, /Un solo nombre para la fecha/);
  assert.match(comment, /Criterios, 2 de 2 verificados:\n- \[front\] Cuando abro una foto, entonces veo la fecha al pie: verificado \(PhotoViewer\.tsx:40, PhotoViewer\.test\.tsx\)/);
  assert.doesNotMatch(comment, /US\$|[Cc]osto/);
  assert.deepEqual(deps.dispatcher.dispatches, [{ repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } }]);
});

test('the final review is light when no subtask has risk', async () => {
  const jira = new FakeJira();
  finished(jira);
  jira.issues['AB-3'].labels = ['bot', 'back'];
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalClean }] });

  await finalReview('AB-1', deps);

  assert.match(deps.agent.calls[0].prompt, /Revisión: \*\*liviano\*\*/);
  assert.match(jira.commentsOn('AB-1')[0], /Revisor final \(liviano, revisión 1\)/);
});

// BD12: un criterio sin verificar nunca cuenta como cumplido, aunque el revisor no haya anotado errores.
test('a criterion without evidence is not met: it becomes a fix subtask of its repo', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalUnverified }] });

  assert.deepEqual(await finalReview('AB-1', deps), { fixes: ['AB-900'] });

  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 1, ok: false });
  assert.deepEqual(jira.issues['AB-900'].labels, ['bot', 'front', 'riesgo']);
  assert.match(jira.issues['AB-900'].description, /Criterio sin verificar: Cuando abro una foto, entonces veo la fecha al pie \(no hay un test que lo pruebe\)/);
  assert.match(jira.issues['AB-900'].description, /Cada criterio sin verificar queda cumplido y con el test que lo prueba/);
  const [comment] = jira.commentsOn('AB-1');
  assert.match(comment, /Revisor final \(a fondo, revisión 1\): 1 criterio sin verificar\./);
  assert.match(comment, /Criterios, 1 de 2 verificados:[\s\S]*\[front\] Cuando abro una foto, entonces veo la fecha al pie: sin verificar \(no hay un test que lo pruebe\)/);
});

test('an error and an unverified criterion of the same repo go to one fix subtask', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true } });
  const both = ok({ ...finalUnverified.output, errores: [finalErrors.output.errores[1]] });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: both }] });

  assert.deepEqual(await finalReview('AB-1', deps), { fixes: ['AB-900'] });

  const { description } = jira.issues['AB-900'];
  assert.match(description, /schemas\.ts:30: el esquema no acepta null \(la Api manda null sin foto\)\. Arreglo: aceptar null/);
  assert.match(description, /Criterio sin verificar: Cuando abro una foto/);
  assert.match(jira.commentsOn('AB-1')[0], /1 error y 1 criterio sin verificar\./);
});

test('after two rounds, unverified criteria also stop the ticket', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true, finalReview: { rounds: 2, ok: false } } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalUnverified }] });

  assert.deepEqual(await finalReview('AB-1', deps), { halted: 'AB-1' });

  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 2, ok: false, exhausted: true });
  assert.match(jira.commentsOn('AB-1').at(-1), /Agoté las 2 vueltas[\s\S]*Criterio sin verificar: Cuando abro una foto/);
});

test('the errors of the final review become one fix subtask per repo, and the review runs again after them', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalErrors }] });

  assert.deepEqual(await finalReview('AB-1', deps), { fixes: ['AB-900', 'AB-901'] });

  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-2', 'AB-3', 'AB-900', 'AB-901']);
  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 1, ok: false });
  assert.equal(jira.issues['AB-900'].parent, 'AB-1');
  assert.deepEqual(jira.issues['AB-900'].labels, ['bot', 'back', 'riesgo']);
  assert.deepEqual(jira.issues['AB-901'].labels, ['bot', 'front', 'riesgo']);
  assert.match(jira.issues['AB-900'].description, /RespuestaDto\.cs:12: manda la fecha sin zona \(el front la espera en UTC\)\. Arreglo: mandarla en UTC/);
  assert.doesNotMatch(jira.issues['AB-900'].description, /schemas\.ts|criterio sin verificar/);
  assert.match(jira.issues['AB-901'].description, /schemas\.ts:30: el esquema no acepta null/);
  assert.match(jira.commentsOn('AB-1').at(-1), /AB-900 y AB-901/);
  assert.equal(deps.dispatcher.dispatches.length, 1);

  // La próxima corrida programa el arreglo del back, por el camino de siempre.
  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'subtask', subtask: 'AB-900', repo: 'back' });
});

test('after two rounds of fixes the final review stops the ticket, and a person resuming it gets the pull requests', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true, finalReview: { rounds: 2, ok: false } } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalErrors }] });

  assert.deepEqual(await finalReview('AB-1', deps), { halted: 'AB-1' });

  assert.ok(jira.issues['AB-1'].labels.includes('bot-trabado'));
  assert.equal(jira.issues['AB-1'].state.halted, true);
  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 2, ok: false, exhausted: true });
  assert.equal(jira.issues['AB-900'], undefined);
  assert.equal(deps.dispatcher.dispatches.length, 0);
  const comment = jira.commentsOn('AB-1').at(-1);
  assert.match(comment, /Agoté las 2 vueltas de la revisión final/);
  assert.match(comment, /el esquema no acepta null/);
  assert.match(comment, /abre los PR igual/);

  jira.issues['AB-1'].labels = ['bot'];
  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'close' });
});

test('a final finding that contradicts a decision stops the ticket, and a person resuming it gets the pull requests', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true } });
  const clash = ok({ errores: [finalErrors.output.errores[0]], sugerencias: [], choques: [{ decision: 'ADR 0002', explicacion: 'la entrada no es un HttpRequest' }], criterios: verified });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: clash }] });

  assert.deepEqual(await finalReview('AB-1', deps), { halted: 'AB-1' });

  assert.ok(jira.issues['AB-1'].labels.includes('bot-pregunta'));
  assert.equal(jira.issues['AB-1'].state.halted, true);
  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 0, ok: false, question: true });
  assert.equal(jira.issues['AB-900'], undefined);
  assert.equal(deps.dispatcher.dispatches.length, 0);
  const comment = jira.commentsOn('AB-1').at(-1);
  assert.match(comment, /ADR 0002: la entrada no es un HttpRequest/);
  assert.match(comment, /abre los PR igual/);

  // El revisor no lee los comentarios: volver a revisar daría el mismo choque.
  jira.issues['AB-1'].labels = ['bot'];
  assert.deepEqual(await choose('AB-1', setup({ jira })), { action: 'close' });
});

test('the final review looks at every bot subtask of the ticket, also those of an earlier plan', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { subtasks: ['AB-3'], programming: true } });
  jira.add('AB-4', { parent: 'AB-1', status: 'Finalizada', labels: [], summary: 'Una tarea a mano' });
  jira.issues['AB-1'].subtasks.push('AB-4');
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalErrors }] });

  await finalReview('AB-1', deps);

  assert.match(deps.agent.calls[0].prompt, /AB-2 \[front\] Pasar la fecha al visor/);
  assert.doesNotMatch(deps.agent.calls[0].prompt, /AB-4/);
  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-3', 'AB-900', 'AB-901']);
});

test('a final reviewer that does not finish stops the ticket as stuck', async () => {
  const jira = new FakeJira();
  finished(jira, { state: { programming: true } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: failed('Claude terminó con «error_max_turns».') }] });

  assert.deepEqual(await finalReview('AB-1', deps), { halted: 'AB-1' });

  assert.ok(jira.issues['AB-1'].labels.includes('bot-trabado'));
  assert.match(jira.commentsOn('AB-1').at(-1), /El revisor final no terminó/);
});

test('a pilot ticket pauses after the final review', async () => {
  const jira = new FakeJira();
  finished(jira, { labels: ['bot', 'bot-piloto'], state: { programming: true } });
  const deps = setup({ jira, agent: [{ role: 'finalReviewer', result: finalClean }] });

  await finalReview('AB-1', deps);

  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 0, ok: true });
  assert.equal(jira.issues['AB-1'].state.halted, true);
  assert.equal(deps.dispatcher.dispatches.length, 0);
  assert.match(jira.commentsOn('AB-1').at(-1), /Piloto: frené después de la revisión final/);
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

test('close merges main into each changed branch first, so the suite tests what will go in', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
  github.branches['ArquitecturaBaseFront:bot/AB-1'] = 'frontsha';
  github.ahead['ArquitecturaBase:bot/AB-1'] = 2;
  github.ahead['ArquitecturaBaseFront:bot/AB-1'] = 1;
  github.mergeResults['ArquitecturaBase:bot/AB-1'] = 'merged';
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.deepEqual(github.merges, ['ArquitecturaBase:bot/AB-1', 'ArquitecturaBaseFront:bot/AB-1']);
  assert.deepEqual(jira.issues['AB-1'].state.prs.map(({ repo, sha }) => [repo, sha]), [['back', 'backsha+main'], ['front', 'frontsha']]);
  assert.deepEqual(jira.issues['AB-1'].state.suite, { sha: 'backsha+main', front: 'frontsha' });
});

test('a branch that conflicts with main stops the ticket before any pull request, names the files changed on both sides and frees the queue', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  jira.add('AB-7', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-70'], queued: true } });
  jira.searchResults = [{ key: 'AB-7' }];
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
  github.branches['ArquitecturaBaseFront:bot/AB-1'] = 'frontsha';
  github.ahead['ArquitecturaBase:bot/AB-1'] = 2;
  github.ahead['ArquitecturaBaseFront:bot/AB-1'] = 1;
  github.mergeResults['ArquitecturaBase:bot/AB-1'] = 'conflict';
  github.changes['ArquitecturaBase:main...bot/AB-1'] = ['AGENTS.md', 'src/A.cs'];
  github.changes['ArquitecturaBase:bot/AB-1...main'] = ['AGENTS.md', 'docs/x.md'];
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.deepEqual(github.pulls, {});
  assert.equal(jira.issues['AB-1'].status, 'En curso');
  assert.ok(jira.issues['AB-1'].labels.includes('bot-trabado'));
  assert.equal(jira.issues['AB-1'].state.halted, true);
  const comment = jira.commentsOn('AB-1').at(-1);
  assert.match(comment, /ArquitecturaBase: AGENTS\.md/);
  assert.doesNotMatch(comment, /src\/A\.cs|docs\/x\.md|ArquitecturaBaseFront/);
  assert.deepEqual(deps.dispatcher.dispatches, [{ repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-7' } }]);
});

test('the bot does not merge a main that changed a workflow, which its App cannot push: the pull request opens and asks to update it', async () => {
  const jira = new FakeJira();
  approved(jira, { state: { programming: true } });
  const github = new FakeGitHub();
  github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
  github.ahead['ArquitecturaBase:bot/AB-1'] = 2;
  github.changes['ArquitecturaBase:bot/AB-1...main'] = ['.github/workflows/deploy.yml'];
  const deps = setup({ jira, github });

  await close('AB-1', deps);

  assert.deepEqual(github.merges, []);
  assert.deepEqual(jira.issues['AB-1'].state.prs.map(({ repo }) => repo), ['back']);
  assert.match(jira.commentsOn('AB-1').at(-1), /ArquitecturaBase[\s\S]*Update branch/);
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

test('the pull request says whether a final review looked at the whole change or left something open', async () => {
  const cases = [
    [{ rounds: 0, ok: true }, /una revisión final miró el cambio entero/],
    [{ rounds: 2, ok: false, exhausted: true }, /La revisión final dejó algo sin resolver/],
    [{ rounds: 0, ok: false, question: true }, /La revisión final dejó algo sin resolver/],
  ];
  for (const [finalReview, expected] of cases) {
    const jira = new FakeJira();
    approved(jira, { state: { programming: true, finalReview } });
    const github = new FakeGitHub();
    github.branches['ArquitecturaBase:bot/AB-1'] = 'backsha';
    github.ahead['ArquitecturaBase:bot/AB-1'] = 1;

    await close('AB-1', setup({ jira, github }));

    assert.match(github.pulls['ArquitecturaBase#10'].body, expected);
  }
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
