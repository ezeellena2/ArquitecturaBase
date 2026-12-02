// Dobles en memoria de Jira, GitHub, git y los agentes: los tests del orquestador no llaman a nada real.

import { addCosts } from '../lib/jira.mjs';

export class FakeJira {
  constructor() {
    this.issues = {};
    this.comments = [];
    this.searchResults = [];
    this.searches = [];
    this.nextId = 900;
  }

  add(key, data = {}) {
    this.issues[key] = {
      key,
      project: 'AB',
      summary: key,
      description: '',
      status: 'Tareas por hacer',
      labels: [],
      assignee: null,
      parent: null,
      subtasks: [],
      comments: [],
      state: null,
      ...data,
    };
    return this.issues[key];
  }

  async issue(key) {
    const issue = this.issues[key];
    if (!issue) throw new Error(`No issue ${key}`);
    const { state, type, ...rest } = issue;
    return structuredClone(rest);
  }

  async moveTo(key, status) {
    this.issues[key].status = status;
  }

  async comment(key, text) {
    this.comments.push([key, text]);
  }

  async labels(key, { add = [], remove = [] }) {
    const issue = this.issues[key];
    issue.labels = [...new Set([...issue.labels.filter((label) => !remove.includes(label)), ...add])];
  }

  async create({ parent = null, type, summary, description, labels }) {
    const key = `AB-${this.nextId++}`;
    this.add(key, { parent, type, summary, description, labels });
    if (parent) this.issues[parent].subtasks.push(key);
    return key;
  }

  async state(key) {
    return structuredClone(this.issues[key].state ?? null);
  }

  async updateState(key, { set = {}, addCosts: extra = {} }) {
    const current = this.issues[key].state ?? {};
    this.issues[key].state = structuredClone({ ...current, ...set, costs: addCosts(current.costs, extra) });
  }

  async search(jql) {
    this.searches.push(jql);
    return typeof this.searchResults === 'function' ? this.searchResults(jql) : this.searchResults;
  }

  commentsOn(key) {
    return this.comments.filter(([target]) => target === key).map(([, text]) => text);
  }
}

export class FakeGitHub {
  constructor() {
    this.branches = {};
    this.ahead = {};
    this.pulls = {};
    this.statuses = [];
    this.dispatches = [];
    this.deleted = [];
    this.updated = [];
    this.runJobs = [];
    this.nextPr = 10;
    this.merges = [];
    this.mergeResults = {};
    this.changes = {};
  }

  async dispatch(repo, workflow, ref, inputs) {
    this.dispatches.push({ repo, workflow, ref, inputs });
  }

  async branchSha(repo, branch) {
    return this.branches[`${repo}:${branch}`] ?? null;
  }

  async createBranch(repo, branch, sha) {
    this.branches[`${repo}:${branch}`] = sha;
  }

  async updateBranch(repo, branch, sha) {
    this.updated.push(`${repo}:${branch}`);
    this.branches[`${repo}:${branch}`] = sha;
  }

  async deleteBranch(repo, branch) {
    this.deleted.push(`${repo}:${branch}`);
    delete this.branches[`${repo}:${branch}`];
  }

  async aheadBy(repo, branch) {
    return this.ahead[`${repo}:${branch}`] ?? 0;
  }

  // Unir main a la rama: por defecto ya lo tenía; «merged» la mueve a un commit nuevo.
  async mergeMain(repo, branch) {
    const key = `${repo}:${branch}`;
    this.merges.push(key);
    const result = this.mergeResults[key] ?? 'current';
    if (result === 'merged') this.branches[key] = `${this.branches[key]}+main`;
    return result;
  }

  async changedFiles(repo, base, head) {
    return this.changes[`${repo}:${base}...${head}`] ?? [];
  }

  async openPullRequest(repo, { head, title, body }) {
    const number = this.nextPr++;
    const pr = {
      number,
      html_url: `https://github.com/ezeellena2/${repo}/pull/${number}`,
      head: { sha: this.branches[`${repo}:${head}`] },
      state: 'open',
      merged_at: null,
      title,
      body,
    };
    this.pulls[`${repo}#${number}`] = pr;
    return pr;
  }

  async pullRequest(repo, number) {
    return this.pulls[`${repo}#${number}`];
  }

  async setStatus(repo, sha, status) {
    this.statuses.push({ repo, sha, ...status });
  }

  async jobs() {
    return this.runJobs;
  }
}

export function fakeGit({ protectedFiles = [] } = {}) {
  const calls = [];
  return {
    calls,
    head: () => 'base123',
    prepareBranch: (...args) => calls.push(['prepare', ...args]),
    commitPending: (...args) => {
      calls.push(['commit', ...args]);
      return false;
    },
    discard: (...args) => calls.push(['discard', ...args]),
    log: () => ['abc1234 feat(front): algo (AB-900)'],
    protectedFiles: () => protectedFiles,
  };
}

// Cada resultado lleva el rol que se espera, así un test falla si el orquestador llama a otro agente.
export function fakeAgent(results) {
  const queue = [...results];
  const calls = [];
  return {
    calls,
    async run(options) {
      calls.push(options);
      const next = queue.shift();
      if (!next) throw new Error(`Unexpected agent call: ${options.role}`);
      if (next.role !== options.role) throw new Error(`Expected the ${next.role}, got the ${options.role}`);
      return next.result;
    },
    remaining: () => queue.length,
  };
}

export const ok = (output, cost = 1) => ({ ok: true, output, cost, turns: 10 });
export const failed = (error, cost = 1) => ({ ok: false, error, cost, turns: 150 });

// Un despliegue de dev que sí creó la revisión, como lo informa la API de los trabajos de una corrida.
export const publishedJob = (conclusion = 'success') => ({
  name: 'Publicar en Azure dev / Publicar en dev',
  conclusion: 'success',
  steps: [{ name: 'Omitir paquetes superados por cambios nuevos', conclusion: 'success' }, { name: 'Crear revisión de la aplicación', conclusion }],
});
