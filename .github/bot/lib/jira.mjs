// Jira Cloud por REST, con la cuenta del bot. Descripciones y comentarios van en la API 2, que acepta texto plano.
// Los estados y los tipos se comparan por id: Jira traduce sus nombres al idioma de cada cuenta.

import { ISSUE_TYPE_IDS, PROJECT, STATE_PROPERTY, STATUS_IDS } from '../config.mjs';
import { redact, truncate, wikiHeadings } from './text.mjs';

const FIELDS = 'summary,description,status,labels,assignee,parent,subtasks,project,comment,issuetype';
const NAME_BY_ID = new Map(Object.entries(STATUS_IDS).map(([name, id]) => [id, name]));
// El bot usa el token del titular (BD10): sus comentarios salen a su nombre, y esta marca los distingue.
export const COMMENT_MARK = '[Bot de desarrollo]';

export const statusName = (status) => NAME_BY_ID.get(status?.id) ?? status?.name ?? '';

export function addCosts(current = {}, extra = {}) {
  const costs = { ...current };
  for (const [role, value] of Object.entries(extra)) costs[role] = (costs[role] ?? 0) + value;
  return costs;
}

export class Jira {
  constructor({ baseUrl, email, token, fetch = globalThis.fetch }) {
    if (!baseUrl || !email || !token) throw new Error('Jira needs JIRA_BASE_URL, JIRA_EMAIL and JIRA_TOKEN.');
    this.baseUrl = baseUrl.replace(/\/+$/, '');
    this.fetch = fetch;
    this.authorization = `Basic ${Buffer.from(`${email}:${token}`).toString('base64')}`;
  }

  async request(method, path, body, { allow404 = false } = {}) {
    const response = await this.fetch(`${this.baseUrl}${path}`, {
      method,
      headers: { Authorization: this.authorization, Accept: 'application/json', 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (allow404 && response.status === 404) return null;
    if (!response.ok) throw new Error(`Jira ${method} ${path} failed with ${response.status}: ${truncate(redact(await response.text()), 300)}`);
    const text = response.status === 204 ? '' : await response.text();
    return text ? JSON.parse(text) : null;
  }

  async issue(key) {
    const { fields, key: issueKey } = await this.request('GET', `/rest/api/2/issue/${key}?fields=${FIELDS}`);
    return {
      key: issueKey,
      project: fields.project?.key,
      summary: fields.summary ?? '',
      description: fields.description ?? '',
      status: statusName(fields.status),
      labels: fields.labels ?? [],
      // Por id de cuenta: el bot trabaja sólo con los tickets asignados a la suya (BD13).
      assignee: fields.assignee?.accountId ?? null,
      // En AB la épica también llega como `parent`: el padre que cuenta es sólo el ticket de una subtarea.
      parent: fields.issuetype?.subtask ? fields.parent?.key ?? null : null,
      subtasks: (fields.subtasks ?? []).map((subtask) => subtask.key),
      comments: (fields.comment?.comments ?? []).map((comment) => ({ author: comment.author?.displayName ?? '', body: comment.body ?? '', created: comment.created })),
    };
  }

  // Las transiciones de un tablero no se llaman como el estado al que llevan: se busca por el destino. Mover a donde ya
  // está no hace nada, así un paso que se repite no falla.
  async moveTo(key, status) {
    const current = await this.request('GET', `/rest/api/2/issue/${key}?fields=status`);
    if (statusName(current.fields.status) === status) return;
    const { transitions } = await this.request('GET', `/rest/api/2/issue/${key}/transitions`);
    const transition = transitions.find((candidate) => candidate.to?.id === STATUS_IDS[status]);
    if (!transition) throw new Error(`${key} has no transition to "${status}".`);
    await this.request('POST', `/rest/api/2/issue/${key}/transitions`, { transition: { id: transition.id } });
  }

  async comment(key, text) {
    await this.request('POST', `/rest/api/2/issue/${key}/comment`, { body: truncate(redact(`${COMMENT_MARK} ${wikiHeadings(text)}`), 30000) });
  }

  async labels(key, { add = [], remove = [] }) {
    const changes = [...add.map((label) => ({ add: label })), ...remove.map((label) => ({ remove: label }))];
    if (changes.length) await this.request('PUT', `/rest/api/2/issue/${key}`, { update: { labels: changes } });
  }

  async create({ parent = null, type, summary, description, labels }) {
    const fields = {
      project: { key: PROJECT },
      issuetype: ISSUE_TYPE_IDS[type] ? { id: ISSUE_TYPE_IDS[type] } : { name: type },
      summary: truncate(redact(summary), 250),
      description: truncate(redact(wikiHeadings(description)), 30000),
      labels,
    };
    if (parent) fields.parent = { key: parent };
    const created = await this.request('POST', '/rest/api/2/issue', { fields });
    return created.key;
  }

  // El estado del bot (subtareas en orden, PR, costos) vive en una propiedad del ticket: no se ve en pantalla.
  async state(key) {
    const property = await this.request('GET', `/rest/api/2/issue/${key}/properties/${STATE_PROPERTY}`, undefined, { allow404: true });
    return property?.value ?? null;
  }

  async saveState(key, value) {
    await this.request('PUT', `/rest/api/2/issue/${key}/properties/${STATE_PROPERTY}`, value);
  }

  // Cada paso cambia sólo lo suyo y suma sus costos: así no pisa lo que otro paso guardó mientras tanto.
  async updateState(key, { set = {}, addCosts: extra = {} }) {
    const current = (await this.state(key)) ?? {};
    await this.saveState(key, { ...current, ...set, costs: addCosts(current.costs, extra) });
  }

  async search(jql) {
    const result = await this.request('POST', '/rest/api/3/search/jql', { jql, fields: ['status', 'labels'], maxResults: 50 });
    return (result?.issues ?? []).map((issue) => ({ key: issue.key, status: statusName(issue.fields?.status), labels: issue.fields?.labels ?? [] }));
  }
}
