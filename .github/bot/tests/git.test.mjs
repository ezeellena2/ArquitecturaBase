// Con git real, en carpetas temporales: un repo «remoto» desnudo, la copia donde trabajarían los agentes y el paquete
// que viaja de un trabajo al otro.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { cleanEnv, createBundle, createGit, deliverBundle } from '../lib/git.mjs';

const run = (cwd, ...args) => execFileSync('git', args, { cwd, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();

function world() {
  const root = mkdtempSync(path.join(os.tmpdir(), 'bot-git-'));
  const bare = path.join(root, 'remoto.git');
  run(root, 'init', '--quiet', '--bare', '--initial-branch=main', bare);
  const copy = path.join(root, 'copia');
  run(root, 'clone', '--quiet', bare, copy);
  run(copy, 'config', 'user.name', 'Test');
  run(copy, 'config', 'user.email', 'test@example.com');
  run(copy, 'checkout', '--quiet', '-b', 'main');
  writeFileSync(path.join(copy, 'README.md'), 'hola\n');
  writeFileSync(path.join(copy, 'CLAUDE.md'), '@AGENTS.md\n');
  run(copy, 'add', '-A');
  run(copy, 'commit', '--quiet', '-m', 'inicio');
  run(copy, 'push', '--quiet', 'origin', 'main');
  const remote = () => bare;
  const git = createGit({ remote });
  const bundle = path.join(root, 'rama.bundle');
  const deliver = () => {
    const packed = createBundle({ cwd: copy, branch: 'bot/AB-1', out: bundle });
    if (!packed.bundled) return packed;
    return deliverBundle({ bundle, repo: 'Repo', branch: 'bot/AB-1', token: 't', remote, temp: root });
  };
  const change = (file, content, message) => {
    mkdirSync(path.dirname(path.join(copy, file)), { recursive: true });
    writeFileSync(path.join(copy, file), content);
    git.commitPending(copy, message);
  };
  return { root, bare, copy, git, deliver, change, cleanup: () => rmSync(root, { recursive: true, force: true }) };
}

test('a new ticket branch starts at main, and a read-only agent leaves nothing behind', (t) => {
  const w = world();
  t.after(w.cleanup);

  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  const base = w.git.head(w.copy);
  w.change('nuevo.txt', 'x', 'feat: nuevo (AB-2)');
  const after = w.git.head(w.copy);
  writeFileSync(path.join(w.copy, 'basura.txt'), 'y');
  run(w.copy, 'commit', '--quiet', '--allow-empty', '-m', 'lo que no debía');
  w.git.discard(w.copy, after);

  assert.equal(run(w.copy, 'rev-parse', '--abbrev-ref', 'HEAD'), 'bot/AB-1');
  assert.deepEqual(w.git.changedFiles(w.copy, base), ['nuevo.txt']);
  assert.equal(w.git.head(w.copy), after);
  assert.equal(existsSync(path.join(w.copy, 'basura.txt')), false);
  assert.deepEqual(w.git.log(w.copy, base).map((line) => line.split(' ').slice(1).join(' ')), ['feat: nuevo (AB-2)']);
});

test('renaming a CLAUDE.md counts as changing it', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  const base = w.git.head(w.copy);
  run(w.copy, 'mv', 'CLAUDE.md', 'notas.md');
  run(w.copy, 'commit', '--quiet', '-m', 'docs: mover (AB-2)');

  assert.deepEqual(w.git.changedFiles(w.copy, base).sort(), ['CLAUDE.md', 'notas.md']);
});

test('the delivery pushes the package from a clean copy, and the hooks of the agents copy never run', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  w.change('nuevo.txt', 'x', 'feat: nuevo (AB-2)');
  const marker = path.join(w.root, 'el-hook-corrio');
  const hooks = path.join(w.copy, '.git', 'hooks');
  mkdirSync(hooks, { recursive: true });
  writeFileSync(path.join(hooks, 'pre-push'), `#!/bin/sh\necho corrio > "${marker.replaceAll('\\', '/')}"\n`);
  chmodSync(path.join(hooks, 'pre-push'), 0o755);

  assert.deepEqual(w.deliver(), { pushed: true });
  assert.equal(run(w.bare, 'rev-parse', 'refs/heads/bot/AB-1'), w.git.head(w.copy));
  assert.equal(existsSync(marker), false);
});

for (const [name, file] of [['a workflow', '.github/workflows/x.yml'], ['the settings of the agents, in another case', '.Claude/settings.json'], ['a CLAUDE.md, in another case', 'src/claude.md']]) {
  test(`the delivery refuses a branch that changes ${name}`, (t) => {
    const w = world();
    t.after(w.cleanup);
    w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
    w.change(file, 'x', 'chore: algo (AB-2)');

    assert.deepEqual(w.deliver(), { pushed: false, protected: [file] });
    assert.throws(() => run(w.bare, 'rev-parse', '--verify', '--quiet', 'refs/heads/bot/AB-1'));
  });
}

test('the delivery catches a protected file moved away', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  run(w.copy, 'mv', 'CLAUDE.md', 'notas.md');
  run(w.copy, 'commit', '--quiet', '-m', 'docs: mover (AB-2)');

  assert.deepEqual(w.deliver(), { pushed: false, protected: ['CLAUDE.md'] });
});

test('the delivery has nothing to push when the branch adds nothing to main', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');

  assert.deepEqual(w.deliver(), { pushed: false, reason: 'sin cambios' });
});

test('there is no package when the agents copy is not on the ticket branch', (t) => {
  const w = world();
  t.after(w.cleanup);

  assert.deepEqual(createBundle({ cwd: w.copy, branch: 'bot/AB-1', out: path.join(w.root, 'x.bundle') }), { bundled: false, reason: 'la copia no está en bot/AB-1' });
});

test('an existing ticket branch is taken up again as it is, without merging main', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  w.change('primera.txt', 'x', 'feat: primera (AB-2)');
  w.deliver();
  run(w.copy, 'checkout', '--quiet', 'main');
  writeFileSync(path.join(w.copy, 'main.txt'), 'y');
  run(w.copy, 'add', '-A');
  run(w.copy, 'commit', '--quiet', '-m', 'otro cambio en main');
  run(w.copy, 'push', '--quiet', 'origin', 'main');

  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');

  assert.equal(w.git.head(w.copy), run(w.bare, 'rev-parse', 'refs/heads/bot/AB-1'));
  assert.equal(existsSync(path.join(w.copy, 'main.txt')), false);
});

test('the environment for pushing starts from scratch, without GIT_ variables', () => {
  const env = cleanEnv({ PATH: '/bin', HOME: '/h', GIT_CONFIG_COUNT: '1', GIT_CONFIG_KEY_0: 'url.x.insteadOf', GIT_EXEC_PATH: '/x', GIT_TRACE_CURL: '1', BOT_APP_TOKEN: 't' }, { GIT_CONFIG_NOSYSTEM: '1' });

  assert.deepEqual(env, { PATH: '/bin', HOME: '/h', GIT_CONFIG_NOSYSTEM: '1' });
});
