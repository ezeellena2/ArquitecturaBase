// GitHub por REST, con el token de la App del bot: ramas, PR, marcas de la suite y disparos de workflows en los dos
// repos. Sólo lo usan los pasos sin agentes.

import { OWNER, SUITE_CONTEXT } from '../config.mjs';
import { redact, truncate } from './text.mjs';

const CONFLICT = Symbol('conflict');

export class GitHub {
  constructor({ token, fetch = globalThis.fetch, owner = OWNER }) {
    if (!token) throw new Error('GitHub needs a token.');
    this.token = token;
    this.fetch = fetch;
    this.owner = owner;
  }

  async request(method, path, body, { allow404 = false, allow409 = false } = {}) {
    const response = await this.fetch(`https://api.github.com${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${this.token}`,
        Accept: 'application/vnd.github+json',
        'X-GitHub-Api-Version': '2022-11-28',
        'Content-Type': 'application/json',
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (allow404 && response.status === 404) return null;
    if (allow409 && response.status === 409) return CONFLICT;
    if (!response.ok) throw new Error(`GitHub ${method} ${path} failed with ${response.status}: ${truncate(redact(await response.text()), 300)}`);
    const text = response.status === 204 ? '' : await response.text();
    return text ? JSON.parse(text) : null;
  }

  repo(name) {
    return `/repos/${this.owner}/${name}`;
  }

  dispatch(repo, workflow, ref, inputs) {
    return this.request('POST', `${this.repo(repo)}/actions/workflows/${workflow}/dispatches`, { ref, inputs });
  }

  async branchSha(repo, branch) {
    const ref = await this.request('GET', `${this.repo(repo)}/git/ref/heads/${branch}`, undefined, { allow404: true });
    return ref?.object?.sha ?? null;
  }

  createBranch(repo, branch, sha) {
    return this.request('POST', `${this.repo(repo)}/git/refs`, { ref: `refs/heads/${branch}`, sha });
  }

  updateBranch(repo, branch, sha) {
    return this.request('PATCH', `${this.repo(repo)}/git/refs/heads/${branch}`, { sha, force: true });
  }

  deleteBranch(repo, branch) {
    return this.request('DELETE', `${this.repo(repo)}/git/refs/heads/${branch}`, undefined, { allow404: true });
  }

  async aheadBy(repo, branch) {
    const comparison = await this.request('GET', `${this.repo(repo)}/compare/main...${branch}`);
    return comparison.ahead_by;
  }

  // Une main a la rama con un merge commit de la App. GitHub responde 201 si la unió, 204 si ya lo tenía y 409 si chocan;
  // otra respuesta es un error.
  async mergeMain(repo, branch) {
    const merged = await this.request('POST', `${this.repo(repo)}/merges`, { base: branch, head: 'main', commit_message: `Unir main a ${branch}` }, { allow409: true });
    if (merged === CONFLICT) return 'conflict';
    return merged ? 'merged' : 'current';
  }

  // Los archivos que cambiaron en `head` desde que se separó de `base`.
  async changedFiles(repo, base, head) {
    const comparison = await this.request('GET', `${this.repo(repo)}/compare/${base}...${head}`);
    return (comparison.files ?? []).map((file) => file.filename);
  }

  async openPullRequest(repo, { head, title, body }) {
    const open = await this.request('GET', `${this.repo(repo)}/pulls?state=open&head=${this.owner}:${head}`);
    if (open.length) return open[0];
    return this.request('POST', `${this.repo(repo)}/pulls`, { head, base: 'main', title, body });
  }

  pullRequest(repo, number) {
    return this.request('GET', `${this.repo(repo)}/pulls/${number}`);
  }

  setStatus(repo, sha, { state, description, targetUrl }) {
    return this.request('POST', `${this.repo(repo)}/statuses/${sha}`, { state, context: SUITE_CONTEXT, description: truncate(description, 140), target_url: targetUrl });
  }

  async jobs(repo, runId) {
    const result = await this.request('GET', `${this.repo(repo)}/actions/runs/${runId}/jobs?per_page=100`);
    return result?.jobs ?? [];
  }
}
