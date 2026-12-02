import { test } from 'node:test';
import assert from 'node:assert/strict';
import { BOT_ACCOUNT } from '../config.mjs';
import { JournalDispatcher, JournalJira, finalReviewPolicy, planPolicy, replay, reviewFingerprint, subtaskPolicy, subtaskSnapshot } from '../lib/journal.mjs';
import { finalReview, plan, workSubtask } from '../lib/steps.mjs';
import { FakeGitHub, FakeJira, fakeAgent, fakeGit, ok } from './fakes.mjs';

const front = { titulo: 'Pasar la fecha al visor', repo: 'front', riesgo: false, descripcion: 'd', criterios: ['muestra la fecha'] };
const planned = { estado: 'plan', explicacion: '', plan: 'Pasar la fecha.', titulo_publico: 'Fecha al pie', resumen_publico: 'Muestra la fecha.', subtareas: [front, { ...front, titulo: 'Escena del visor' }] };

function snapshotOf(jira, keys) {
  return {
    issues: Object.fromEntries(keys.map((key) => {
      const { state, type, ...issue } = jira.issues[key];
      return [key, structuredClone(issue)];
    })),
    states: { [keys[0]]: structuredClone(jira.issues[keys[0]].state) },
  };
}

test('a plan run with agents is noted and then applied with the real keys', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'Para planificar', assignee: BOT_ACCOUNT.id });
  const journal = new JournalJira(snapshotOf(jira, ['AB-1']));

  await plan('AB-1', { jira: journal, agent: fakeAgent([{ role: 'planner', result: ok(planned) }]), dirs: { back: '/b', front: '/f' }, log: () => {} });
  assert.equal(jira.comments.length, 0);
  assert.equal(jira.issues['AB-1'].status, 'Para planificar');

  const result = await replay(JSON.parse(JSON.stringify(journal.ops)), { jira, dispatcher: new FakeGitHub() }, planPolicy({ ticket: 'AB-1', subtasks: [] }));

  assert.deepEqual(result.created, { 'AB-NUEVA-1': 'AB-900', 'AB-NUEVA-2': 'AB-901' });
  assert.equal(jira.issues['AB-1'].status, 'Plan por aprobar');
  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-900', 'AB-901']);
  assert.match(jira.commentsOn('AB-1')[0], /AB-900 \[front\] Pasar la fecha al visor[\s\S]*AB-901 \[front\] Escena del visor/);
  assert.doesNotMatch(jira.commentsOn('AB-1')[0], /AB-NUEVA/);
});

test('a subtask run with agents asks for the next run only through the journal', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso', labels: ['bot'], subtasks: ['AB-2'], state: { subtasks: ['AB-2'] } });
  jira.add('AB-2', { parent: 'AB-1', labels: ['bot', 'front'] });
  const journal = new JournalJira(snapshotOf(jira, ['AB-1', 'AB-2']));
  const agent = fakeAgent([
    { role: 'programmer', result: ok({ hecho: true, resumen: 'Listo.', tests: [], motivo: '' }) },
    { role: 'reviewer', result: ok({ errores: [], sugerencias: [], choques: [] }) },
    { role: 'verifier', result: ok({ ok: true, corrido: ['npm run lint'], fallas: [], ajenas: [] }) },
  ]);

  await workSubtask('AB-1', 'AB-2', { jira: journal, dispatcher: new JournalDispatcher(journal.ops), git: fakeGit(), agent, dirs: { back: '/b', front: '/f' }, log: () => {} });
  const dispatcher = new FakeGitHub();
  await replay(journal.ops, { jira, dispatcher }, subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' }));

  assert.equal(jira.issues['AB-2'].status, 'Finalizada');
  assert.equal(jira.issues['AB-1'].state.costs.total, 3);
  assert.deepEqual(dispatcher.dispatches, [{ repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } }]);
});

test('the step with agents cannot search Jira', async () => {
  await assert.rejects(new JournalJira({ issues: {} }).search('project = AB'), /cannot search Jira/);
});

test('a subtask journal may not approve a plan, touch another ticket or ask for other runs', () => {
  const allowed = subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' });

  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Finalizada' }), true);
  assert.equal(allowed({ op: 'move', key: 'AB-1', status: 'En curso' }), false);
  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Plan por aprobar' }), false);
  assert.equal(allowed({ op: 'comment', key: 'AB-7', text: 'x' }), false);
  assert.equal(allowed({ op: 'labels', key: 'AB-2', add: ['bot-trabado'], remove: [] }), true);
  assert.equal(allowed({ op: 'labels', key: 'AB-2', add: ['bot-piloto'], remove: [] }), false);
  assert.equal(allowed({ op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } }), true);
  assert.equal(allowed({ op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-9' } }), false);
  assert.equal(allowed({ op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'deploy.yml', ref: 'main', inputs: { ticket: 'AB-1' } }), false);
  assert.equal(allowed({ op: 'state', key: 'AB-1', set: { programming: false }, addCosts: {} }), false);
  assert.equal(allowed({ op: 'state', key: 'AB-1', set: { halted: true }, addCosts: { total: -5 } }), false);
  assert.equal(allowed({ op: 'create', parent: null, type: 'Error', summary: 's', description: 'd', labels: ['bot'] }), true);
  assert.equal(allowed({ op: 'create', parent: null, type: 'Error', summary: 's', description: 'd', labels: ['bot'] }), false);
});

test('a plan journal may not dispatch, start the work or create more than eight subtasks', () => {
  const allowed = planPolicy({ ticket: 'AB-1', subtasks: ['AB-2'] });
  const subtask = (n) => ({ op: 'create', placeholder: `AB-NUEVA-${n}`, parent: 'AB-1', type: 'Subtask', summary: 's', description: 'd', labels: ['bot', 'front'] });

  assert.equal(allowed({ op: 'move', key: 'AB-1', status: 'Plan por aprobar' }), true);
  assert.equal(allowed({ op: 'move', key: 'AB-1', status: 'En curso' }), false);
  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Finalizada' }), true);
  assert.equal(allowed({ op: 'labels', key: 'AB-1', add: ['bot'], remove: ['bot-en-dev'] }), true);
  assert.equal(allowed({ op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } }), false);
  assert.equal(allowed({ ...subtask(1), parent: 'AB-5' }), false);
  for (let n = 1; n <= 8; n += 1) assert.equal(allowed(subtask(n)), true);
  assert.equal(allowed(subtask(9)), false);
});

test('a plan journal saves only a fresh plan with the subtasks it created', () => {
  const allowed = planPolicy({ ticket: 'AB-1', subtasks: [] });
  allowed({ op: 'create', placeholder: 'AB-NUEVA-1', parent: 'AB-1', type: 'Subtask', summary: 's', description: 'd', labels: ['bot', 'back'] });
  const fresh = { title: 't', summary: 's', plan: 'p', subtasks: ['AB-NUEVA-1'], programming: false, halted: false, queued: false, prs: [], suite: null };
  const state = (set) => ({ op: 'state', key: 'AB-1', set, addCosts: { planner: 1, total: 1 } });

  assert.equal(allowed(state(fresh)), true);
  assert.equal(allowed(state({})), true);
  assert.equal(allowed(state({ ...fresh, subtasks: ['AB-77'] })), false);
  assert.equal(allowed(state({ ...fresh, programming: true })), false);
  assert.equal(allowed(state({ ...fresh, prs: [{ repo: 'back', number: 1 }] })), false);
  assert.equal(allowed(state({ ...fresh, suite: { sha: 'x' } })), false);
  assert.equal(allowed(state({ ...fresh, extra: 1 })), false);
  // Un plan nuevo empieza sin revisión final; no puede darla por hecha.
  assert.equal(allowed(state({ ...fresh, finalReview: null })), true);
  assert.equal(allowed(state({ ...fresh, finalReview: { rounds: 0, ok: true } })), false);
});

test('a final review run with agents is noted and then applied with the real keys', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso', labels: ['bot'], subtasks: ['AB-2', 'AB-3'], state: { subtasks: ['AB-2', 'AB-3'], programming: true } });
  jira.add('AB-2', { parent: 'AB-1', status: 'Finalizada', labels: ['bot', 'front'] });
  jira.add('AB-3', { parent: 'AB-1', status: 'Finalizada', labels: ['bot', 'back'] });
  const journal = new JournalJira(snapshotOf(jira, ['AB-1', 'AB-2', 'AB-3']));
  // Un error y un criterio sin verificar del mismo repo: una sola subtarea de arreglo, como pide la política.
  const agent = fakeAgent([{ role: 'finalReviewer', result: ok({
    errores: [{ repo: 'front', archivo: 'a.ts:1', problema: 'p', por_que: 'q', arreglo: 'r' }],
    sugerencias: [],
    choques: [],
    criterios: [{ repo: 'front', criterio: 'c', verificado: false, evidencia: 'e' }],
  }) }]);

  await finalReview('AB-1', { jira: journal, dispatcher: new JournalDispatcher(journal.ops), git: fakeGit(), agent, dirs: { back: '/b', front: '/f' }, log: () => {} });
  assert.equal(jira.comments.length, 0);
  const dispatcher = new FakeGitHub();
  await replay(JSON.parse(JSON.stringify(journal.ops)), { jira, dispatcher }, finalReviewPolicy({ ticket: 'AB-1', subtasks: ['AB-2', 'AB-3'], rounds: 0, deep: false, pilot: false }));

  assert.deepEqual(jira.issues['AB-1'].state.subtasks, ['AB-2', 'AB-3', 'AB-900']);
  assert.deepEqual(jira.issues['AB-1'].state.finalReview, { rounds: 1, ok: false });
  assert.deepEqual(jira.issues['AB-900'].labels, ['bot', 'front']);
  assert.doesNotMatch(jira.commentsOn('AB-1').join('\n'), /AB-NUEVA/);
  assert.equal(dispatcher.dispatches.length, 1);
});

const review = (overrides = {}) => finalReviewPolicy({ ticket: 'AB-1', subtasks: ['AB-2', 'AB-3'], rounds: 1, deep: false, pilot: false, ...overrides });
const fix = (n, labels) => ({ op: 'create', placeholder: `AB-NUEVA-${n}`, parent: 'AB-1', type: 'Subtask', summary: 's', description: 'd', labels });
const reviewState = (set) => ({ op: 'state', key: 'AB-1', set, addCosts: { finalReviewer: 1, total: 1 } });
const nextRun = { op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } };

test('a final review journal may only comment on and stop its own ticket', () => {
  const allowed = review();

  assert.equal(allowed({ op: 'comment', key: 'AB-1', text: 'x' }), true);
  assert.equal(allowed({ op: 'comment', key: 'AB-2', text: 'x' }), false);
  assert.equal(allowed({ op: 'labels', key: 'AB-1', add: ['bot-trabado'], remove: [] }), true);
  assert.equal(allowed({ op: 'labels', key: 'AB-1', add: ['bot-piloto'], remove: [] }), false);
  assert.equal(allowed({ op: 'labels', key: 'AB-1', add: [], remove: ['bot-trabado'] }), false);
  assert.equal(allowed({ op: 'labels', key: 'AB-2', add: ['bot-trabado'], remove: [] }), false);
  assert.equal(allowed({ op: 'move', key: 'AB-1', status: 'En revisión' }), false);
  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Tareas por hacer' }), false);
  assert.equal(allowed({ op: 'create', parent: null, type: 'Error', summary: 's', description: 'd', labels: ['bot'] }), false);
  assert.equal(allowed(reviewState({ halted: true })), true);
  assert.equal(allowed({ ...reviewState({ halted: true }), key: 'AB-2' }), false);
  assert.equal(allowed(reviewState({ halted: false })), false);
  assert.equal(allowed(reviewState({ programming: false })), false);
});

test('a final review journal applies one outcome and asks for the next run only after it', () => {
  let allowed = review();
  assert.equal(allowed(nextRun), false);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 1, ok: true } })), true);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 1, ok: true } })), false);
  assert.equal(allowed({ ...nextRun, workflow: 'deploy.yml', ref: 'bot/AB-1' }), false);
  assert.equal(allowed({ ...nextRun, inputs: { ticket: 'AB-9' } }), false);
  assert.equal(allowed(nextRun), true);
  assert.equal(allowed(nextRun), false);

  allowed = review();
  assert.equal(allowed(fix(1, ['bot', 'back'])), true);
  assert.equal(allowed(fix(2, ['bot', 'back'])), false);
  assert.equal(allowed(fix(1, ['bot', 'front'])), false);
  assert.equal(allowed(fix(3, ['bot', 'front'])), true);
  assert.equal(allowed(reviewState({ subtasks: ['AB-2', 'AB-3', 'AB-NUEVA-1', 'AB-NUEVA-3'], finalReview: { rounds: 2, ok: false } })), true);
  assert.equal(allowed(nextRun), true);
});

test('a final review journal refuses fixes without progress, a dropped subtask and a second outcome', () => {
  const allowed = review();

  assert.equal(allowed(reviewState({ subtasks: ['AB-2', 'AB-3'], finalReview: { rounds: 2, ok: false } })), false);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 1, ok: false } })), false);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 2, ok: true } })), false);
  assert.equal(allowed(reviewState({ halted: true, finalReview: { rounds: 1, ok: false, exhausted: true } })), false);
  assert.equal(allowed(fix(1, ['bot', 'back'])), true);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 1, ok: true } })), false);
  assert.equal(allowed(reviewState({ subtasks: ['AB-3', 'AB-NUEVA-1'], finalReview: { rounds: 2, ok: false } })), false);
  assert.equal(allowed(reviewState({ subtasks: ['AB-2', 'AB-3', 'AB-NUEVA-1'], finalReview: { rounds: 2, ok: false, extra: 1 } })), false);
  assert.equal(allowed(reviewState({ subtasks: ['AB-2', 'AB-3', 'AB-NUEVA-1'], finalReview: { rounds: 2, ok: false } })), true);
  assert.equal(allowed(fix(2, ['bot', 'front'])), false);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 2, ok: true } })), false);
});

test('at the cap the final review may only stop the ticket, and a stopped or pilot ticket gets no next run', () => {
  let allowed = review({ rounds: 2 });
  assert.equal(allowed(fix(1, ['bot', 'back'])), false);
  assert.equal(allowed(reviewState({ finalReview: { rounds: 2, ok: false, exhausted: true } })), false);
  assert.equal(allowed(reviewState({ halted: true, finalReview: { rounds: 2, ok: false, exhausted: true } })), true);
  assert.equal(allowed(nextRun), false);

  allowed = review();
  assert.equal(allowed(reviewState({ halted: true, finalReview: { rounds: 1, ok: false, question: true } })), true);
  assert.equal(allowed(nextRun), false);

  allowed = review({ pilot: true });
  assert.equal(allowed(reviewState({ finalReview: { rounds: 1, ok: true } })), true);
  assert.equal(allowed(nextRun), false);
  assert.equal(allowed(reviewState({ halted: true })), true);
});

test('the fix subtasks carry riesgo exactly when the ticket has it, and one repo each', () => {
  assert.equal(review({ deep: true })(fix(1, ['bot', 'back'])), false);
  assert.equal(review({ deep: true })(fix(1, ['bot', 'back', 'riesgo'])), true);
  assert.equal(review({ deep: false })(fix(1, ['bot', 'back', 'riesgo'])), false);
  for (const labels of [['bot', 'back', 'front'], ['bot', 'front', 'bot-piloto'], ['front'], ['bot', 'bot', 'front']]) {
    assert.equal(review()(fix(1, labels)), false, labels.join());
  }
  assert.equal(review()({ ...fix(1, ['bot', 'front']), parent: 'AB-5' }), false);
});

test('the fingerprint of a final review changes when the plan or the round changes', () => {
  const base = { subtasks: ['AB-2', 'AB-3'], finalReview: { rounds: 1, ok: false }, programming: true };

  assert.equal(reviewFingerprint(base), reviewFingerprint({ ...structuredClone(base), programming: false }));
  assert.notEqual(reviewFingerprint(base), reviewFingerprint({ ...base, subtasks: ['AB-4'] }));
  assert.notEqual(reviewFingerprint(base), reviewFingerprint({ ...base, finalReview: { rounds: 2, ok: false } }));
  assert.notEqual(reviewFingerprint(base), reviewFingerprint({ ...base, finalReview: null }));
  // Aplicada una revisión, la misma no se vuelve a aplicar.
  assert.notEqual(reviewFingerprint(base), reviewFingerprint({ ...base, finalReview: { rounds: 1, ok: true } }));
  assert.equal(reviewFingerprint(base), reviewFingerprint({ ...base, finalReview: { ok: false, rounds: 1 } }));
});

test('a subtask journal asks for the next run only once, and only after finishing its subtask', () => {
  const allowed = subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' });
  const next = { op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } };

  assert.equal(allowed(next), false);
  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Finalizada' }), true);
  // Terminada, no vuelve atrás: si no, la corrida siguiente la repetiría sin fin.
  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'En curso' }), false);
  assert.equal(allowed(next), true);
  assert.equal(allowed(next), false);
});

test('a subtask journal of a pilot stops instead of asking for the next run, and never unhalts the ticket', () => {
  const allowed = subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2', pilot: true });
  const next = { op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } };

  assert.equal(allowed({ op: 'move', key: 'AB-2', status: 'Finalizada' }), true);
  assert.equal(allowed(next), false);
  assert.equal(allowed({ op: 'state', key: 'AB-1', set: { halted: true }, addCosts: {} }), true);
  assert.equal(subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' })({ op: 'state', key: 'AB-1', set: { halted: false }, addCosts: {} }), false);
});

test('a final review journal that creates fixes without saving them, or stops after asking for the next run, applies nothing', async () => {
  const journals = [
    [fix(1, ['bot', 'back']), reviewState({ halted: true })],
    [fix(1, ['bot', 'back'])],
    [reviewState({ finalReview: { rounds: 1, ok: true } }), nextRun, reviewState({ halted: true })],
  ];
  for (const ops of journals) {
    const jira = new FakeJira();
    jira.add('AB-1', { status: 'En curso', labels: ['bot'], state: { subtasks: ['AB-2', 'AB-3'], finalReview: { rounds: 1, ok: false } } });

    await assert.rejects(replay(ops, { jira, dispatcher: new FakeGitHub() }, review()), /does not end in an outcome/, JSON.stringify(ops));
    assert.equal(jira.issues['AB-1'].subtasks.length, 0);
  }
});

test('a journal with one refused operation applies nothing', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso' });
  jira.add('AB-2', { parent: 'AB-1' });
  const ops = [{ op: 'comment', key: 'AB-2', text: 'hola' }, { op: 'move', key: 'AB-1', status: 'Finalizada' }];

  await assert.rejects(replay(ops, { jira, dispatcher: new FakeGitHub() }, subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' })), /1 operation\(s\) this step may not do: move/);
  assert.equal(jira.comments.length, 0);
  assert.equal(jira.issues['AB-1'].status, 'En curso');
});

test('the envelope of a subtask carries its own last comments, cut short, but not those of the main ticket', async () => {
  const jira = new FakeJira();
  jira.add('AB-1', { status: 'En curso', subtasks: ['AB-2'], comments: [{ author: 'Equipo', body: 'del ticket', created: '1' }], state: { subtasks: ['AB-2'] } });
  jira.add('AB-2', { parent: 'AB-1', labels: ['bot', 'front'], comments: [
    ...Array.from({ length: 25 }, (_, index) => ({ author: 'Equipo', body: `viejo ${index} ${'x'.repeat(5000)}`, created: String(index) })),
    { author: 'Equipo', body: 'Que la fecha se muestre en la hora local.', created: '99' },
  ] });

  const snapshot = await subtaskSnapshot(jira, 'AB-1', 'AB-2');

  assert.deepEqual(snapshot.issues['AB-1'].comments, []);
  const comments = snapshot.issues['AB-2'].comments;
  assert.equal(comments.length, 20);
  assert.equal(comments.at(-1).body, 'Que la fecha se muestre en la hora local.');
  assert.ok(comments.every((comment) => comment.body.length <= 3000));
  assert.deepEqual(snapshot.states['AB-1'], { subtasks: ['AB-2'] });
});
