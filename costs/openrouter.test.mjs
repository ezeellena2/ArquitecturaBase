import test from 'node:test';
import assert from 'node:assert/strict';
import { readCredits } from './openrouter.mjs';
import { createDirectory, readReports } from './reports.mjs';

const now = Date.parse('2026-03-15T12:00:00Z');
const a = '00000000-0000-4000-8000-000000000001';
const b = '00000000-0000-4000-8000-000000000002';
const workspace = { id: a, name: 'Test A' };
const row = { workspace: 'Test A', date__day: '2026-03-01T00:00:00Z', credits_usage: 0.0019475, byok_usage: 8 };
const reply = (rows, extra) => Response.json({ data: { data: rows,
  metadata: { row_count: rows.length, truncated: false }, ...extra } });
const read = (request, month = '2026-03') => readCredits(workspace, month, 'fake', now, request);

test('only the requested UTC month and workspace, credits exclude BYOK', async () => {
  const result = await read(async (url, options) => {
    assert.equal(url, 'https://openrouter.ai/api/v1/analytics/query');
    assert.equal(options.redirect, 'error');
    assert.equal(options.method, 'POST');
    const body = JSON.parse(options.body);
    assert.deepEqual(body.metrics, ['credits_usage']);
    assert.deepEqual(body.filters, [{ field: 'workspace', operator: 'eq', value: a }]);
    assert.deepEqual(body.time_range, { start: '2026-03-01T00:00:00.000Z', end: '2026-03-15T12:00:00.000Z' });
    return reply([row, { ...row, workspace: a, date__day: '2026-03-02T00:00:00Z' }]);
  });
  assert.equal(result, 0.003895);
  assert.equal(await read(async (_, options) => {
    assert.equal(JSON.parse(options.body).time_range.end, '2024-03-01T00:00:00.000Z');
    return reply([]);
  }, '2024-02'), 0);
});

test('never present an invalid, truncated, cross-tenant or wrong-period report as zero', async () => {
  for (const broken of [
    reply([{ ...row, workspace: b }]), reply([{ ...row, workspace: null }]),
    reply([{ ...row, credits_usage: null }]), reply([{ ...row, date__day: '2026-02-02T00:00:00Z' }]),
    reply([row, row]), reply([], { warnings: ['ignored filter'] }),
    reply([], { metadata: { truncated: true, row_count: 0 } }),
    reply([], { metadata: { truncated: false, row_count: 1 } }),
    new Response(null, { status: 429 }), new Response('invalid'),
  ]) await assert.rejects(read(async () => broken));
  await assert.rejects(read(async () => assert.fail(), '2026-04'), /month/);
});

test('a workload can use both adapters, a single adapter, or neither', async () => {
  const settings = { PROJECTS: a + ':proj_A', OPENAI_USAGE_KEY: 'fake', OPENROUTER_USAGE_KEY: 'fake',
    OPENROUTER_WORKSPACES: JSON.stringify({ [a]: workspace, [b]: { id: b, name: 'Test B' } }) };
  assert.equal(createDirectory({ OPENROUTER_WORKSPACES: settings.OPENROUTER_WORKSPACES,
    OPENROUTER_USAGE_KEY: 'fake' }).get(a).size, 1);
  const directory = createDirectory(settings);
  const reports = await readReports(directory.get(a), '2026-03', now, async url => {
    if (String(url).includes('api.openai.com')) throw new Error('offline');
    return reply([row]);
  });
  assert.deepEqual(reports, [{ provider: 'OpenAI', amountUsd: null }, { provider: 'OpenRouter', amountUsd: row.credits_usage }]);
  assert.deepEqual(await readReports(directory.get(b), '2026-03', now, async () => reply([row])),
    [{ provider: 'OpenRouter', amountUsd: null }]);
  assert.equal(directory.has('unknown'), false);
  assert.throws(() => createDirectory({ ...settings, OPENROUTER_WORKSPACES: JSON.stringify({ [a]: workspace, [b]: workspace }) }));
  assert.throws(() => createDirectory({ ...settings, PROJECTS: a + ':proj_A,' + a + ':proj_B' }));
  assert.equal(createDirectory({ PROJECTS: a + ':proj_A', OPENAI_USAGE_KEY: 'fake' }).size, 1);
});
