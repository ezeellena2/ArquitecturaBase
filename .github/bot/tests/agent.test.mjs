import { test } from 'node:test';
import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { PassThrough } from 'node:stream';
import { agentEnv, buildArgs, claudeBinary, finalResult, progressLine, runAgent } from '../lib/agent.mjs';

const schema = { type: 'object', properties: { ok: { type: 'boolean' } }, required: ['ok'], additionalProperties: false };

test('the programmer runs with Opus, its turn limit, an allowlist and the other repo', () => {
  const args = buildArgs({ role: 'programmer', schema, extraDir: '/w/ArquitecturaBase' });

  const value = (flag) => args[args.indexOf(flag) + 1];
  assert.equal(args[0], '-p');
  assert.equal(value('--model'), 'claude-opus-5-5');
  assert.equal(value('--effort'), 'high');
  assert.equal(value('--max-turns'), '150');
  assert.equal(value('--permission-mode'), 'dontAsk');
  assert.equal(value('--allowedTools'), 'Read,Grep,Glob,Edit,Write,Bash');
  // Con --tools el agente ve sólo las herramientas de su rol; --allowedTools las aprueba.
  assert.equal(value('--tools'), 'Read,Grep,Glob,Edit,Write,Bash');
  assert.equal(value('--output-format'), 'stream-json');
  assert.ok(args.includes('--verbose'));
  assert.deepEqual(JSON.parse(value('--json-schema')), schema);
  assert.equal(value('--add-dir'), '/w/ArquitecturaBase');
  // Ningún conector MCP de la cuenta: lo que el agente hace afuera pasa sólo por lo anotado y su política.
  assert.ok(args.includes('--strict-mcp-config'));
  assert.ok(!args.includes('--mcp-config'));
});

test('the planner only reads and the verifier spends little effort', () => {
  const planner = buildArgs({ role: 'planner', schema });
  const verifier = buildArgs({ role: 'verifier', schema });

  assert.equal(planner[planner.indexOf('--allowedTools') + 1], 'Read,Grep,Glob');
  // Ni siquiera ve Bash: con --allowedTools solo lo veía, lo intentaba y dontAsk se lo rechazaba.
  assert.equal(planner[planner.indexOf('--tools') + 1], 'Read,Grep,Glob');
  assert.ok(!planner.includes('--add-dir'));
  assert.equal(verifier[verifier.indexOf('--effort') + 1], 'low');
});

test('a progress line names the tool and the file, never the content', () => {
  const event = {
    type: 'assistant',
    message: {
      content: [
        { type: 'text', text: 'Pienso en el cliente La Empresa' },
        { type: 'tool_use', name: 'Edit', input: { file_path: 'D:\\a\\w\\ArquitecturaBaseFront\\src\\shared\\ui\\PhotoViewer.tsx', old_string: 'x', new_string: 'secreto' } },
        { type: 'tool_use', name: 'Bash', input: { command: 'npx vitest related --run src/a.tsx' } },
        { type: 'tool_use', name: 'Bash', input: { command: 'echo "La Empresa" > nota.txt' } },
        { type: 'tool_use', name: 'Grep', input: { pattern: 'La Empresa' } },
        { type: 'tool_use', name: 'StructuredOutput', input: { ok: true } },
      ],
    },
  };

  const line = progressLine(event, 'D:\\a\\w\\ArquitecturaBaseFront');

  assert.equal(line, [
    '    · Edit src/shared/ui/PhotoViewer.tsx',
    '    · Bash npx vitest',
    '    · Bash echo',
    '    · Grep',
  ].join('\n'));
  assert.doesNotMatch(line, /Empresa|secreto/);
});

test('events without tools print nothing', () => {
  assert.equal(progressLine({ type: 'user', message: { content: [] } }), null);
  assert.equal(progressLine({ type: 'assistant', message: { content: [{ type: 'text', text: 'hola' }] } }), null);
});

test('the final result takes the structured output, the cost and the turns', () => {
  const result = finalResult([{ type: 'system' }, { type: 'result', subtype: 'success', is_error: false, num_turns: 12, total_cost_usd: 1.25, structured_output: { ok: true } }]);

  assert.deepEqual(result, { ok: true, output: { ok: true }, cost: 1.25, turns: 12 });
});

test('a run that hit its limit or gave no summary is a failure', () => {
  assert.equal(finalResult([{ type: 'result', subtype: 'error_max_turns', is_error: true, num_turns: 150, total_cost_usd: 9 }]).ok, false);
  assert.match(finalResult([{ type: 'result', subtype: 'success', is_error: false, total_cost_usd: 1 }]).error, /resumen/);
  assert.match(finalResult([]).error, /sin resultado/);
});

test('a run that Claude answered with an error says which error, without a credential in it', () => {
  const result = finalResult([{ type: 'result', subtype: 'success', is_error: true, num_turns: 0, total_cost_usd: 0, result: 'Invalid API key sk-ant-oat01-abcdefghijk · Please run /login' }]);

  assert.equal(result.ok, false);
  assert.equal(result.error, 'Claude respondió con un error: «Invalid API key [oculto] · Please run /login».');
});

test('an agent gets the Claude credential and the environment it works with, never another credential', () => {
  const env = agentEnv({
    CLAUDE_CODE_OAUTH_TOKEN: 'suscripcion', ANTHROPIC_API_KEY: 'clave', PATH: '/bin', HOME: '/home/runner', DOTNET_ROOT: '/dotnet', RUNNER_TEMP: '/tmp',
    BOT_APP_TOKEN: 'a', GITHUB_TOKEN: 'b', JIRA_TOKEN: 'c', JIRA_EMAIL: 'd', BOT_APP_PRIVATE_KEY: 'e', ACTIONS_ID_TOKEN_REQUEST_TOKEN: 'f', NPM_TOKEN: 'g', DB_PASSWORD: 'h',
  });

  assert.deepEqual(Object.keys(env).sort(), ['ANTHROPIC_API_KEY', 'CLAUDE_CODE_OAUTH_TOKEN', 'DOTNET_ROOT', 'HOME', 'PATH', 'RUNNER_TEMP']);
});

test('the claude binary can be fixed by CLAUDE_BIN, and outside Windows it is claude', () => {
  assert.equal(claudeBinary({ CLAUDE_BIN: '/opt/claude' }, 'linux'), '/opt/claude');
  assert.equal(claudeBinary({}, 'linux'), 'claude');
});

test('runAgent sends the prompt by stdin, prints progress and returns the result', async () => {
  const stdout = new PassThrough();
  const stderr = new PassThrough();
  let prompt = '';
  const stdin = new PassThrough();
  stdin.on('data', (chunk) => { prompt += chunk; });
  const child = Object.assign(new EventEmitter(), { stdout, stderr, stdin });
  const spawned = [];
  const spawn = (binary, args, options) => {
    spawned.push({ binary, args, options });
    setImmediate(() => {
      stdout.write(`${JSON.stringify({ type: 'assistant', message: { content: [{ type: 'tool_use', name: 'Read', input: { file_path: '/w/repo/a.md' } }] } })}\n`);
      stdout.write(`${JSON.stringify({ type: 'result', subtype: 'success', is_error: false, num_turns: 3, total_cost_usd: 0.5, structured_output: { ok: true } })}`);
      stdout.end();
      child.emit('close', 0);
    });
    return child;
  };
  const logs = [];

  const env = { CLAUDE_CODE_OAUTH_TOKEN: 'suscripcion', PATH: '/bin' };

  const result = await runAgent({ role: 'verifier', prompt: 'corré las pruebas', cwd: '/w/repo', schema, env, spawn, log: (line) => logs.push(line), binary: 'claude' });

  assert.deepEqual(result, { ok: true, output: { ok: true }, cost: 0.5, turns: 3 });
  assert.equal(prompt, 'corré las pruebas');
  assert.equal(spawned[0].options.cwd, '/w/repo');
  assert.deepEqual(spawned[0].options.env, { ...env, BASH_DEFAULT_TIMEOUT_MS: '1800000', BASH_MAX_TIMEOUT_MS: '1800000', CLAUDE_CODE_DISABLE_BACKGROUND_TASKS: '1' });
  assert.deepEqual(spawned[0].args.slice(spawned[0].args.indexOf('--disallowedTools'), spawned[0].args.indexOf('--disallowedTools') + 2), ['--disallowedTools', 'Monitor']);
  assert.deepEqual(logs, ['    · Read a.md']);
});

test('an agent without the Claude credential stops at once and says which secret is empty', async () => {
  let spawned = false;

  const result = await runAgent({ role: 'planner', prompt: 'p', cwd: '/w', schema, env: { CLAUDE_CODE_OAUTH_TOKEN: ' \n', PATH: '/bin' }, spawn: () => { spawned = true; }, binary: 'claude' });

  assert.equal(spawned, false);
  assert.deepEqual(result, { ok: false, error: 'Falta la credencial de Claude: el secreto BOT_CLAUDE_TOKEN está vacío.', cost: 0, turns: 0 });
});

// Copiado de una terminal que lo partió en dos renglones, el token queda con un espacio y el CLI sólo dice «Not logged in».
test('an agent with a Claude credential broken by a space or a line break stops and says so', async () => {
  let spawned = false;
  const run = (token) => runAgent({ role: 'planner', prompt: 'p', cwd: '/w', schema, env: { CLAUDE_CODE_OAUTH_TOKEN: token }, spawn: () => { spawned = true; }, binary: 'claude' });
  const broken = { ok: false, error: 'El secreto BOT_CLAUDE_TOKEN tiene un espacio o un salto de línea en el medio: cargalo de nuevo en una sola línea.', cost: 0, turns: 0 };

  assert.deepEqual(await run('sk-ant-oat01-abc def'), broken);
  assert.deepEqual(await run('sk-ant-oat01-abc\ndef\n'), broken);
  assert.equal(spawned, false);
});
