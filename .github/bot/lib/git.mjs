// Git del bot. En el trabajo de los agentes no hay ninguna credencial: la rama sale de ahí como un paquete de git
// (`createBundle`), y otro trabajo, en otra máquina y sin agentes, la empuja desde una copia nueva (`deliverBundle`).

import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { OWNER, PROTECTED_PATHS } from '../config.mjs';
import { redact } from './text.mjs';

const githubRemote = (repo, token) => (token ? `https://x-access-token:${token}@github.com/${OWNER}/${repo}.git` : `https://github.com/${OWNER}/${repo}.git`);

// Para empujar, un entorno armado de cero: ninguna variable GIT_* ni configuración que haya podido dejar otro.
const BASE_ENV = ['PATH', 'Path', 'HOME', 'USERPROFILE', 'SystemRoot', 'SYSTEMROOT', 'ComSpec', 'PATHEXT', 'TEMP', 'TMP', 'TMPDIR', 'LANG'];

export function cleanEnv(source = process.env, extra = {}) {
  return { ...Object.fromEntries(BASE_ENV.filter((name) => source[name] !== undefined).map((name) => [name, source[name]])), ...extra };
}

function runner(run, env) {
  return (cwd, args) => {
    try {
      return run('git', args, { cwd, encoding: 'utf8', env, stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    } catch (error) {
      throw new Error(redact(`git ${args.find((arg) => !arg.startsWith('-') && !arg.includes('=')) ?? ''} failed: ${error.stderr || error.message}`));
    }
  };
}

export function createGit({ run = execFileSync, remote = githubRemote } = {}) {
  const git = runner(run, process.env);

  return {
    head: (cwd) => git(cwd, ['rev-parse', 'HEAD']),

    // La rama del ticket se retoma si existe, sin unirle main: si main cambió un workflow, la App del bot no podría
    // empujar esa unión. Ponerla al día es del PR.
    prepareBranch(cwd, repo, branch) {
      git(cwd, ['fetch', '--quiet', remote(repo), '+refs/heads/main:refs/remotes/origin/main']);
      const exists = git(cwd, ['ls-remote', '--heads', remote(repo), branch]) !== '';
      if (!exists) {
        git(cwd, ['checkout', '--quiet', '-B', branch, 'origin/main']);
        return;
      }
      git(cwd, ['fetch', '--quiet', remote(repo), `+refs/heads/${branch}:refs/remotes/origin/${branch}`]);
      git(cwd, ['checkout', '--quiet', '-B', branch, `origin/${branch}`]);
    },

    commitPending(cwd, message) {
      if (git(cwd, ['status', '--porcelain']) === '') return false;
      git(cwd, ['add', '-A']);
      git(cwd, ['commit', '--quiet', '-m', message]);
      return true;
    },

    // Después de revisar o verificar, la copia vuelve a como estaba antes de ese agente: esos roles no escriben.
    discard(cwd, head) {
      git(cwd, ['reset', '--quiet', '--hard', head]);
      git(cwd, ['clean', '-fdq']);
    },

    log: (cwd, base) => git(cwd, ['log', '--format=%h %s', `${base}..HEAD`]).split('\n').filter(Boolean),

    // Sin detectar renombres: mover un CLAUDE.md a otro nombre también lo cambia.
    changedFiles: (cwd, base) => git(cwd, ['diff', '--no-renames', '--name-only', `${base}..HEAD`]).split('\n').filter(Boolean),
  };
}

// En el trabajo de los agentes: el paquete con la rama del ticket, si la copia está en ella.
export function createBundle({ cwd, branch, out, run = execFileSync }) {
  const git = runner(run, process.env);
  if (git(cwd, ['rev-parse', '--abbrev-ref', 'HEAD']) !== branch) return { bundled: false, reason: `la copia no está en ${branch}` };
  git(cwd, ['bundle', 'create', out, branch]);
  return { bundled: true };
}

// En el trabajo de entrega: una copia nueva con lo que trae el paquete, que se empuja sólo si agrega algo a main y no
// cambia lo que gobierna al bot.
export function deliverBundle({ bundle, repo, branch, token, temp, run = execFileSync, remote = githubRemote }) {
  const scratch = mkdtempSync(path.join(temp, 'entrega-'));
  const emptyConfig = path.join(scratch, 'gitconfig');
  const noHooks = path.join(scratch, 'sin-hooks');
  writeFileSync(emptyConfig, '');
  mkdirSync(noHooks);
  const git = runner(run, cleanEnv(process.env, { GIT_CONFIG_GLOBAL: emptyConfig, GIT_CONFIG_NOSYSTEM: '1', GIT_TERMINAL_PROMPT: '0' }));
  const safe = ['-c', 'core.fsmonitor=false', '-c', `core.hooksPath=${noHooks}`];

  const clean = path.join(scratch, 'copia');
  git(scratch, ['init', '--quiet', clean]);
  git(clean, [...safe, 'fetch', '--quiet', bundle, `+refs/heads/${branch}:refs/heads/${branch}`]);
  git(clean, [...safe, 'fetch', '--quiet', remote(repo), '+refs/heads/main:refs/remotes/origin/main']);

  const touched = git(clean, [...safe, 'diff', '--no-renames', '--name-only', `origin/main...${branch}`]).split('\n').filter((file) => file && PROTECTED_PATHS.test(file));
  if (touched.length) return { pushed: false, protected: touched };
  if (git(clean, [...safe, 'rev-list', '--count', `origin/main..${branch}`]) === '0') return { pushed: false, reason: 'sin cambios' };

  git(clean, [...safe, 'push', '--quiet', '--no-verify', remote(repo, token), `refs/heads/${branch}:refs/heads/${branch}`]);
  return { pushed: true };
}
