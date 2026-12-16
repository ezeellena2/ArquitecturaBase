import { readMonth } from './costs.mjs';
import { readCredits } from './openrouter.mjs';

const uuid = /^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/;

export function createDirectory({ PROJECTS, OPENAI_USAGE_KEY, OPENROUTER_WORKSPACES, OPENROUTER_USAGE_KEY }) {
  const directory = new Map();
  const assigned = new Set();
  function add(oid, provider, scope, read) {
    const adapters = directory.get(oid) ?? new Map();
    if (!uuid.test(oid) || assigned.has(scope) || adapters.has(provider))
      throw new Error('Invalid or duplicate billing mapping');
    assigned.add(scope);
    adapters.set(provider, read);
    directory.set(oid, adapters);
  }
  if (PROJECTS) {
    for (const pair of PROJECTS.split(',')) {
      const [oid, project, ...extra] = pair.split(':');
      if (!OPENAI_USAGE_KEY || !/^proj_[A-Za-z0-9_-]+$/.test(project) || extra.length)
        throw new Error('Invalid OpenAI configuration');
      add(oid, 'OpenAI', project, (month, now, request) => readMonth(project, month, OPENAI_USAGE_KEY, now, request));
    }
  }
  if (OPENROUTER_WORKSPACES) {
    const names = new Set();
    for (const [oid, workspace] of Object.entries(JSON.parse(OPENROUTER_WORKSPACES))) {
      if (!OPENROUTER_USAGE_KEY || !uuid.test(workspace.id) || typeof workspace.name !== 'string' ||
          !workspace.name.trim() || names.has(workspace.name) || uuid.test(workspace.name))
        throw new Error('Invalid OpenRouter configuration');
      names.add(workspace.name);
      add(oid, 'OpenRouter', workspace.id, (month, now, request) => readCredits(workspace, month, OPENROUTER_USAGE_KEY, now, request));
    }
  }
  if (!directory.size) throw new Error('Missing billing mappings');
  return directory;
}

export function readReports(adapters, month, now, request = fetch) {
  return Promise.all(Array.from(adapters, async ([provider, read]) => {
    try {
      return { provider, amountUsd: await read(month, now, request) };
    } catch {
      // Never substitute an estimate or another provider's amount on errors.
      return { provider, amountUsd: null };
    }
  }));
}
