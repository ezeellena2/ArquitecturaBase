import { createServer } from 'node:http';
import { createRemoteJWKSet, jwtVerify } from 'jose';
import { resolveProject } from './costs.mjs';
import { createDirectory, readReports } from './reports.mjs';

const { TENANT, AUDIENCE } = process.env;
if (!TENANT || !AUDIENCE) throw new Error('Invalid configuration');
const directory = createDirectory(process.env);

const keys = createRemoteJWKSet(new URL('https://login.microsoftonline.com/' + TENANT + '/discovery/keys'));
const validation = {
  algorithms: ['RS256'], issuer: 'https://sts.windows.net/' + TENANT + '/', audience: AUDIENCE,
  requiredClaims: ['exp', 'oid', 'tid'],
};

createServer(async (req, res) => {
  res.setHeader('Cache-Control', 'no-store');
  const match = /^\/costs\/(20\d\d-\d\d)$/.exec(req.url);
  if (req.method !== 'GET' || !match) return res.writeHead(404).end();
  let adapters;
  try {
    const bearer = /^Bearer (\S+)$/i.exec(req.headers.authorization ?? '');
    if (!bearer) return res.writeHead(401).end();
    const { payload } = await jwtVerify(bearer[1], keys, validation);
    if (payload.tid !== TENANT) return res.writeHead(403).end();
    adapters = resolveProject(payload, directory);
  } catch {
    return res.writeHead(403).end();
  }
  try {
    const month = match[1];
    const now = Date.now();
    if (!/^20\d\d-(0[1-9]|1[012])$/.test(month) || Date.parse(month + '-01T00:00:00Z') >= now)
      return res.writeHead(400).end();
    const reports = await readReports(adapters, month, now);
    const amountUsd = reports.find(row => row.provider === 'OpenAI')?.amountUsd ?? null;
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ month, amountUsd, reports, checkedAtUtc: new Date(now).toISOString() }));
  } catch (error) {
    res.writeHead(error instanceof RangeError ? 400 : 502).end();
  }
}).listen(8080);
