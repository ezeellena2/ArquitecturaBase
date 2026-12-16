import test from 'node:test';
import assert from 'node:assert/strict';
import { readMonth, resolveProject } from './costs.mjs';

const now = Date.parse('2026-03-15T12:00:00Z');
const projects = new Map([['a', 'proj_X'], ['b', 'proj_Y']]);
const bucket = (id, value) => ({ results: [{ project_id: id, amount: { currency: 'usd', value } }] });
const read = (fetch, month = '2026-03') => readMonth('proj_X', month, 'test', now, fetch);

test('only registered workloads can select their assigned project', () => {
  assert.equal(resolveProject({ oid: 'a' }, projects), 'proj_X');
  assert.equal(resolveProject({ oid: 'b' }, projects), 'proj_Y');
  assert.throws(() => resolveProject({ oid: 'c', project_id: 'proj_X' }, projects));
  assert.throws(() => resolveProject({ oid: 'a', scp: 'user' }, projects));
});

test('requests just that project for the UTC month, follows pages and preserves fractions', async () => {
  let calls = 0;
  const total = await read(async (url, options) => {
    const q = url.searchParams;
    assert.equal(url.origin, 'https://api.openai.com');
    assert.equal(options.redirect, 'error');
    assert.equal(q.get('project_ids'), 'proj_X');
    assert.equal(q.get('group_by'), 'project_id');
    assert.equal(+q.get('start_time'), Date.UTC(2026, 2) / 1000);
    assert.equal(+q.get('end_time'), now / 1000);
    assert.equal(q.get('page'), calls ? '+/=' : null);
    return Response.json({ data: [bucket('proj_X', 0.0012)], has_more: ++calls === 1, next_page: '+/=' });
  });
  assert.equal(total, 0.0024);
  assert.equal(calls, 2);
});

test('a valid empty report is zero, partial, foreign and malformed reports fail closed', async () => {
  assert.equal(await read(async () => Response.json({ data: [{ results: [] }], has_more: false })), 0);
  for (const page of [
    { data: [bucket('proj_Y', 9)], has_more: false },
    { data: [bucket(null, 9)], has_more: false },
    { data: [bucket('proj_X', null)], has_more: false },
    { data: [bucket('proj_X', 1)], has_more: true },
    { data: [] }, { data: [{}], has_more: false },
  ]) await assert.rejects(read(async () => Response.json(page)));
  await assert.rejects(read(async () => new Response(null, { status: 403 })));
  for (const month of ['2026-13', '2026-04', '2026-02&project_ids=other'])
    await assert.rejects(read(async () => assert.fail(), month), /month/);
});
