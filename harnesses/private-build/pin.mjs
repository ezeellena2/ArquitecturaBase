// Fixes in the manifest the two public commits of one green run of deploy.yml in main: the pair that was tested together.
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

export async function pin({ manifestPath, run, github = readGitHub() }) {
  const { path: workflow, head_branch: branch, conclusion, head_sha: backend } = await github.run(run);
  if (workflow !== '.github/workflows/deploy.yml' || branch !== 'main' || conclusion !== 'success') {
    throw new Error(`The run ${run} is not a green run of main (${workflow}, ${branch}, ${conclusion ?? 'unfinished'}).`);
  }
  const base = { backend, frontend: (await github.testedFrontend(run)).trim(), run };
  const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
  writeFileSync(manifestPath, JSON.stringify({ ...manifest, base }, null, 2) + '\n');
  return base;
}

/** gh with the session of the person. The commit of the front comes from what its tests saved, not from the package. */
function readGitHub() {
  const repository = 'repos/{owner}/{repo}/actions';
  // Its own message is not repeated: when a download fails it carries a signed address.
  const gh = (...args) => {
    try {
      return execFileSync('gh', args, { cwd: import.meta.dirname, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], maxBuffer: 16 * 1024 * 1024 });
    } catch {
      throw new Error('gh could not read that run. Check its number, and the session with: gh auth status');
    }
  };
  return {
    run: run => JSON.parse(gh('api', `${repository}/runs/${run}`)),
    testedFrontend: run => {
      const folder = mkdtempSync(path.join(tmpdir(), 'tested-frontend-'));
      try {
        gh('run', 'download', String(run), '--name', 'tested-frontend-unit-1', '--dir', folder);
        return readFileSync(path.join(folder, 'tested-frontend-sha.txt'), 'utf8');
      } finally {
        rmSync(folder, { recursive: true, force: true });
      }
    },
  };
}
