// Con git real, en carpetas temporales: un repo «remoto» desnudo y la copia donde trabajarían los agentes.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createGit, deliverBranch } from '../lib/git.mjs';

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
  run(copy, 'add', '-A');
  run(copy, 'commit', '--quiet', '-m', 'inicio');
  run(copy, 'push', '--quiet', 'origin', 'main');
  const remote = () => bare;
  return { root, bare, copy, remote, git: createGit({ remote }), cleanup: () => rmSync(root, { recursive: true, force: true }) };
}

test('a new ticket branch starts at main, and a read-only agent leaves nothing behind', (t) => {
  const w = world();
  t.after(w.cleanup);

  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  const base = w.git.head(w.copy);
  writeFileSync(path.join(w.copy, 'nuevo.txt'), 'x');
  assert.equal(w.git.commitPending(w.copy, 'feat: nuevo (AB-2)'), true);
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

test('the delivery pushes the branch from a clean copy, without the hooks of the agents copy', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  writeFileSync(path.join(w.copy, 'nuevo.txt'), 'x');
  w.git.commitPending(w.copy, 'feat: nuevo (AB-2)');
  const marker = path.join(w.root, 'el-hook-corrio');
  const hooks = path.join(w.copy, '.git', 'hooks');
  mkdirSync(hooks, { recursive: true });
  writeFileSync(path.join(hooks, 'pre-push'), `#!/bin/sh\necho corrio > "${marker.replaceAll('\\', '/')}"\n`);
  chmodSync(path.join(hooks, 'pre-push'), 0o755);

  const result = deliverBranch({ cwd: w.copy, repo: 'Repo', branch: 'bot/AB-1', token: 't', remote: w.remote, temp: w.root });

  assert.deepEqual(result, { pushed: true });
  assert.equal(run(w.bare, 'rev-parse', 'refs/heads/bot/AB-1'), w.git.head(w.copy));
  assert.equal(existsSync(marker), false);
});

test('the delivery refuses a branch that changes what governs the bot', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  mkdirSync(path.join(w.copy, '.github', 'workflows'), { recursive: true });
  writeFileSync(path.join(w.copy, '.github', 'workflows', 'x.yml'), 'on: push');
  w.git.commitPending(w.copy, 'ci: algo (AB-2)');

  const result = deliverBranch({ cwd: w.copy, repo: 'Repo', branch: 'bot/AB-1', token: 't', remote: w.remote, temp: w.root });

  assert.deepEqual(result, { pushed: false, protected: ['.github/workflows/x.yml'] });
  assert.throws(() => run(w.bare, 'rev-parse', '--verify', '--quiet', 'refs/heads/bot/AB-1'));
});

test('the delivery has nothing to push when the branch adds nothing to main', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');

  assert.deepEqual(deliverBranch({ cwd: w.copy, repo: 'Repo', branch: 'bot/AB-1', token: 't', remote: w.remote, temp: w.root }), { pushed: false, reason: 'sin cambios' });
});

test('an existing ticket branch is taken up again as it is, without merging main', (t) => {
  const w = world();
  t.after(w.cleanup);
  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');
  writeFileSync(path.join(w.copy, 'primera.txt'), 'x');
  w.git.commitPending(w.copy, 'feat: primera (AB-2)');
  deliverBranch({ cwd: w.copy, repo: 'Repo', branch: 'bot/AB-1', token: 't', remote: w.remote, temp: w.root });
  run(w.copy, 'checkout', '--quiet', 'main');
  writeFileSync(path.join(w.copy, 'main.txt'), 'y');
  run(w.copy, 'add', '-A');
  run(w.copy, 'commit', '--quiet', '-m', 'otro cambio en main');
  run(w.copy, 'push', '--quiet', 'origin', 'main');

  w.git.prepareBranch(w.copy, 'Repo', 'bot/AB-1');

  assert.equal(w.git.head(w.copy), run(w.bare, 'rev-parse', 'refs/heads/bot/AB-1'));
  assert.equal(existsSync(path.join(w.copy, 'main.txt')), false);
});
