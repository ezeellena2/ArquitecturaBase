import { createServer } from 'node:http';
import { createRemoteJWKSet, jwtVerify } from 'jose';
import { readMonth, resolveProject } from './costs.mjs';

const { TENANT, AUDIENCE, OPENAI_USAGE_KEY, PROJECTS } = process.env;
const projects = new Map(PROJECTS.split(',').map(pair => pair.split(':')));
if (!TENANT || !AUDIENCE || !OPENAI_USAGE_KEY ||
    [...projects].some(([id, project]) => !/^[0-9a-f-]{36}$/.test(id) || !/^proj_[A-Za-z0-9_-]+$/.test(project)) ||
    new Set(projects.values()).size !== projects.size)
  throw new Error('Invalid configuration');

const keys = createRemoteJWKSet(new URL('https://login.microsoftonline.com/' + TENANT + '/discovery/keys'));
const validation = {
  algorithms: ['RS256'], issuer: 'https://sts.windows.net/' + TENANT + '/', audience: AUDIENCE,
  requiredClaims: ['exp', 'oid', 'tid'],
};

createServer(async (req, res) => {
  res.setHeader('Cache-Control', 'no-store');
  const match = /^\/costs\/(20\d\d-\d\d)$/.exec(req.url);
  if (req.method !== 'GET' || !match) return res.writeHead(404).end();
  let project;
  try {
    const bearer = /^Bearer (\S+)$/i.exec(req.headers.authorization ?? '');
    if (!bearer) return res.writeHead(401).end();
    const { payload } = await jwtVerify(bearer[1], keys, validation);
    if (payload.tid !== TENANT) return res.writeHead(403).end();
    project = resolveProject(payload, projects);
  } catch {
    return res.writeHead(403).end();
  }
  try {
    const month = match[1];
    const now = Date.now();
    const amountUsd = await readMonth(project, month, OPENAI_USAGE_KEY, now);
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ month, amountUsd, checkedAtUtc: new Date(now).toISOString() }));
  } catch (error) {
    res.writeHead(error instanceof RangeError ? 400 : 502).end();
  }
}).listen(8080);
