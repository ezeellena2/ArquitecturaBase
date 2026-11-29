import { test } from 'node:test';
import assert from 'node:assert/strict';
import { JournalDispatcher, JournalJira, planPolicy, replay, subtaskPolicy } from '../lib/journal.mjs';
import { plan, workSubtask } from '../lib/steps.mjs';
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
  jira.add('AB-1', { status: 'Para el bot' });
  const journal = new JournalJira(snapshotOf(jira, ['AB-1']));

  await plan('AB-1', { jira: journal, agent: fakeAgent([{ role: 'planner', result: ok(planned) }]), dirs: { back: '/b', front: '/f' }, log: () => {} });
  assert.equal(jira.comments.length, 0);
  assert.equal(jira.issues['AB-1'].status, 'Para el bot');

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
});

test('a subtask journal asks for the next run only once', () => {
  const allowed = subtaskPolicy({ ticket: 'AB-1', subtask: 'AB-2' });
  const next = { op: 'dispatch', repo: 'ArquitecturaBase', workflow: 'bot-programar.yml', ref: 'main', inputs: { ticket: 'AB-1' } };

  assert.equal(allowed(next), true);
  assert.equal(allowed(next), false);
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
