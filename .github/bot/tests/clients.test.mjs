import { test } from 'node:test';
import assert from 'node:assert/strict';
import { BOT_ACCOUNT, STATUS, STATUS_IDS } from '../config.mjs';
import { Jira } from '../lib/jira.mjs';
import { GitHub } from '../lib/github.mjs';

// Un fetch falso que responde por método y ruta, y guarda lo que se le pidió.
function fakeFetch(routes) {
  const calls = [];
  const fetch = async (url, options) => {
    const { pathname, search } = new URL(url);
    calls.push({ method: options.method, path: pathname + search, body: options.body ? JSON.parse(options.body) : undefined, headers: options.headers });
    const route = routes[`${options.method} ${pathname}`];
    if (!route) return new Response('not found', { status: 404 });
    const { status = 200, body = null } = typeof route === 'function' ? route(options) : route;
    return new Response(body === null ? null : JSON.stringify(body), { status });
  };
  return { fetch, calls };
}

const jira = (routes) => {
  const fake = fakeFetch(routes);
  return { client: new Jira({ baseUrl: 'https://sitio.atlassian.net/', email: 'bot@example.com', token: 'secreto', fetch: fake.fetch }), calls: fake.calls };
};
const at = (status) => ({ body: { fields: { status } } });

test('Every column of the board has its status id, so no lookup depends on the language of the account', () => {
  for (const name of Object.values(STATUS)) assert.match(STATUS_IDS[name] ?? '', /^\d+$/, name);
});

test('Jira moves an issue through the transition that reaches the target status', async () => {
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-1': at({ id: '10006', name: 'Para planificar' }),
    'GET /rest/api/2/issue/AB-1/transitions': { body: { transitions: [{ id: '11', to: { id: '10003', name: 'Tareas por hacer' } }, { id: '61', to: { id: '10007', name: 'Plan por aprobar' } }] } },
    'POST /rest/api/2/issue/AB-1/transitions': { status: 204 },
  });

  await client.moveTo('AB-1', 'Plan por aprobar');

  assert.deepEqual(calls[2].body, { transition: { id: '61' } });
  assert.equal(calls[2].headers.Authorization, `Basic ${Buffer.from('bot@example.com:secreto').toString('base64')}`);
});

test('Jira moves by id when the account sees the statuses in another language', async () => {
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-1': at({ id: '10003', name: 'To Do' }),
    'GET /rest/api/2/issue/AB-1/transitions': { body: { transitions: [{ id: '21', to: { id: '3', name: 'In Progress' } }] } },
    'POST /rest/api/2/issue/AB-1/transitions': { status: 204 },
  });

  await client.moveTo('AB-1', 'En curso');

  assert.deepEqual(calls[2].body, { transition: { id: '21' } });
});

test('Jira does nothing when the issue is already where it should go', async () => {
  const { client, calls } = jira({ 'GET /rest/api/2/issue/AB-1': at({ id: '10004', name: 'Done' }) });

  await client.moveTo('AB-1', 'Finalizada');

  assert.equal(calls.length, 1);
});

test('Jira fails clearly when the status cannot be reached', async () => {
  const { client } = jira({
    'GET /rest/api/2/issue/AB-1': at({ id: '3', name: 'En curso' }),
    'GET /rest/api/2/issue/AB-1/transitions': { body: { transitions: [] } },
  });

  await assert.rejects(client.moveTo('AB-1', 'Finalizada'), /AB-1 has no transition to "Finalizada"/);
});

test('Jira comments carry the mark of the bot and are redacted before they leave', async () => {
  const { client, calls } = jira({ 'POST /rest/api/2/issue/AB-1/comment': { status: 201, body: {} } });

  await client.comment('AB-1', 'listo con sk-ant-api03-abcdefghijk');

  assert.equal(calls[0].body.body, '[Bot de desarrollo] listo con [oculto]');
});

test('Jira comments and descriptions carry wiki headings, so a plan by sections does not show «1. 1. Lo que vi»', async () => {
  const { client, calls } = jira({
    'POST /rest/api/2/issue/AB-1/comment': { status: 201, body: {} },
    'POST /rest/api/2/issue': { status: 201, body: { key: 'AB-7' } },
  });

  await client.comment('AB-1', 'Plan del bot.\n\n### Lo que vi\nEl visor.');
  await client.create({ parent: 'AB-1', type: 'Subtask', summary: 'Pasar la fecha', description: '## Criterios\n- uno', labels: ['bot'] });

  assert.equal(calls[0].body.body, '[Bot de desarrollo] Plan del bot.\n\nh3. Lo que vi\nEl visor.');
  assert.equal(calls[1].body.fields.description, 'h2. Criterios\n- uno');
});

test('Jira creates a subtask by the id of its type, under its parent and with its labels', async () => {
  const { client, calls } = jira({ 'POST /rest/api/2/issue': { status: 201, body: { key: 'AB-7' } } });

  const key = await client.create({ parent: 'AB-1', type: 'Subtask', summary: 'Pasar la fecha', description: 'd', labels: ['bot', 'front'] });

  assert.equal(key, 'AB-7');
  assert.deepEqual(calls[0].body.fields, { project: { key: 'AB' }, issuetype: { id: '10009' }, summary: 'Pasar la fecha', description: 'd', labels: ['bot', 'front'], parent: { key: 'AB-1' } });
});

test('Jira reads an issue with its status in the names of the board, and changes its labels', async () => {
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-1': { body: { key: 'AB-1', fields: { project: { key: 'AB' }, summary: 'Fecha', description: null, status: { id: '10005', name: 'In Review' }, labels: ['bot'], subtasks: [{ key: 'AB-2' }], comment: { comments: [{ author: { displayName: 'Eze' }, body: 'dale', created: '2026-11-29' }] } } } },
    'PUT /rest/api/2/issue/AB-1': { status: 204 },
  });

  const issue = await client.issue('AB-1');
  await client.labels('AB-1', { add: ['bot-trabado'], remove: ['bot-pregunta'] });

  assert.deepEqual(issue, { key: 'AB-1', project: 'AB', summary: 'Fecha', description: '', status: 'En revisión', labels: ['bot'], assignee: null, parent: null, subtasks: ['AB-2'], comments: [{ author: 'Eze', body: 'dale', created: '2026-11-29' }] });
  assert.deepEqual(calls[1].body, { update: { labels: [{ add: 'bot-trabado' }, { remove: 'bot-pregunta' }] } });
});

test('Jira reads a ticket under an epic as a main ticket, and a subtask with its ticket as parent', async () => {
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-88': { body: { key: 'AB-88', fields: { project: { key: 'AB' }, issuetype: { id: '10010', subtask: false }, parent: { key: 'AB-7' }, status: { id: '10006' } } } },
    'GET /rest/api/2/issue/AB-90': { body: { key: 'AB-90', fields: { project: { key: 'AB' }, issuetype: { id: '10009', subtask: true }, parent: { key: 'AB-88' }, status: { id: '10003' } } } },
  });

  const ticket = await client.issue('AB-88');
  const subtask = await client.issue('AB-90');

  assert.equal(ticket.parent, null);
  assert.equal(subtask.parent, 'AB-88');
  assert.match(calls[0].path, /fields=[^&]*issuetype/);
});

test('Jira reads who is assigned by account id, so the bot knows which tickets are its own', async () => {
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-1': { body: { key: 'AB-1', fields: { project: { key: 'AB' }, status: { id: '10006' }, assignee: { accountId: BOT_ACCOUNT.id, displayName: 'Bot de desarrollo' } } } },
    'GET /rest/api/2/issue/AB-2': { body: { key: 'AB-2', fields: { project: { key: 'AB' }, status: { id: '10006' }, assignee: null } } },
  });

  assert.equal((await client.issue('AB-1')).assignee, BOT_ACCOUNT.id);
  assert.equal((await client.issue('AB-2')).assignee, null);
  assert.match(calls[0].path, /fields=[^&]*assignee/);
});

test('Jira keeps the bot state in an issue property, reads a missing one as empty and adds up costs', async () => {
  let stored = null;
  const { client, calls } = jira({
    'GET /rest/api/2/issue/AB-1/properties/ab-bot': () => (stored ? { body: { key: 'ab-bot', value: stored } } : { status: 404 }),
    'PUT /rest/api/2/issue/AB-1/properties/ab-bot': (options) => {
      stored = JSON.parse(options.body);
      return { status: 200 };
    },
  });

  assert.equal(await client.state('AB-1'), null);
  await client.updateState('AB-1', { set: { subtasks: ['AB-2'] }, addCosts: { planner: 1, total: 1 } });
  await client.updateState('AB-1', { set: { halted: true }, addCosts: { programmer: 2, total: 2 } });

  assert.deepEqual(stored, { subtasks: ['AB-2'], halted: true, costs: { planner: 1, programmer: 2, total: 3 } });
  assert.equal(calls.filter((call) => call.method === 'PUT').length, 2);
});

test('GitHub reuses the open pull request of a branch', async () => {
  const fake = fakeFetch({ 'GET /repos/ezeellena2/ArquitecturaBase/pulls': { body: [{ number: 4, html_url: 'u' }] } });
  const client = new GitHub({ token: 't', fetch: fake.fetch });

  const pr = await client.openPullRequest('ArquitecturaBase', { head: 'bot/AB-1', title: 'x', body: 'y' });

  assert.equal(pr.number, 4);
  assert.equal(fake.calls.length, 1);
  assert.match(fake.calls[0].path, /head=ezeellena2:bot\/AB-1/);
});

test('GitHub opens a pull request to main when there is none', async () => {
  const fake = fakeFetch({
    'GET /repos/ezeellena2/ArquitecturaBaseFront/pulls': { body: [] },
    'POST /repos/ezeellena2/ArquitecturaBaseFront/pulls': { status: 201, body: { number: 9 } },
  });
  const client = new GitHub({ token: 't', fetch: fake.fetch });

  await client.openPullRequest('ArquitecturaBaseFront', { head: 'bot/AB-1', title: 'AB-1 · Fecha', body: 'b' });

  assert.deepEqual(fake.calls[1].body, { head: 'bot/AB-1', base: 'main', title: 'AB-1 · Fecha', body: 'b' });
});

test('GitHub dispatches a workflow with its inputs, sets the suite status and moves a branch', async () => {
  const fake = fakeFetch({
    'POST /repos/ezeellena2/ArquitecturaBase/actions/workflows/deploy.yml/dispatches': { status: 204 },
    'POST /repos/ezeellena2/ArquitecturaBase/statuses/abc': { status: 201, body: {} },
    'PATCH /repos/ezeellena2/ArquitecturaBase/git/refs/heads/bot/AB-1': { status: 200, body: {} },
  });
  const client = new GitHub({ token: 't', fetch: fake.fetch });

  await client.dispatch('ArquitecturaBase', 'deploy.yml', 'bot/AB-1', { ticket: 'AB-1', frontend_ref: 'main' });
  await client.setStatus('ArquitecturaBase', 'abc', { state: 'pending', description: 'Corre la suite completa', targetUrl: 'https://x' });
  await client.updateBranch('ArquitecturaBase', 'bot/AB-1', 'mainsha');

  assert.deepEqual(fake.calls[0].body, { ref: 'bot/AB-1', inputs: { ticket: 'AB-1', frontend_ref: 'main' } });
  assert.deepEqual(fake.calls[1].body, { state: 'pending', context: 'bot/suite-completa', description: 'Corre la suite completa', target_url: 'https://x' });
  assert.deepEqual(fake.calls[2].body, { sha: 'mainsha', force: true });
});

test('GitHub merges main into a branch and tells merged, already current and conflict apart', async () => {
  const answers = [{ status: 201, body: { sha: 'm1' } }, { status: 204 }, { status: 409, body: { message: 'Merge conflict' } }];
  const fake = fakeFetch({ 'POST /repos/ezeellena2/ArquitecturaBase/merges': () => answers.shift() });
  const client = new GitHub({ token: 't', fetch: fake.fetch });

  assert.equal(await client.mergeMain('ArquitecturaBase', 'bot/AB-1'), 'merged');
  assert.equal(await client.mergeMain('ArquitecturaBase', 'bot/AB-1'), 'current');
  assert.equal(await client.mergeMain('ArquitecturaBase', 'bot/AB-1'), 'conflict');
  assert.deepEqual(fake.calls[0].body, { base: 'bot/AB-1', head: 'main', commit_message: 'Unir main a bot/AB-1' });
});

test('GitHub lists the files that changed between two refs', async () => {
  const fake = fakeFetch({ 'GET /repos/ezeellena2/ArquitecturaBase/compare/main...bot/AB-1': { body: { files: [{ filename: 'AGENTS.md' }, { filename: 'src/A.cs' }] } } });
  const client = new GitHub({ token: 't', fetch: fake.fetch });

  assert.deepEqual(await client.changedFiles('ArquitecturaBase', 'main', 'bot/AB-1'), ['AGENTS.md', 'src/A.cs']);
});

test('GitHub reads a missing branch as null', async () => {
  const client = new GitHub({ token: 't', fetch: fakeFetch({}).fetch });

  assert.equal(await client.branchSha('ArquitecturaBase', 'bot/AB-1'), null);
});
