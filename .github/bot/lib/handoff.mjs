// Lo que pasa de un trabajo de GitHub al siguiente (lo leído de Jira, lo que anotaron los agentes) viaja como salida
// del trabajo, y GitHub imprime en el registro público el entorno de cada paso. Por eso va sellado con AES-256-GCM, con
// una clave que sale de la credencial de Claude del bot y del destino del sobre. Sellar no lo hace confiable: quien tiene
// la clave puede armar otro sobre, y por eso lo anotado igual se aplica con la política de su paso.

import { createCipheriv, createDecipheriv, hkdfSync, randomBytes } from 'node:crypto';

const ALGORITHM = 'aes-256-gcm';

function keyFor(secret, purpose) {
  if (!String(secret ?? '').trim()) throw new Error('Sealing needs the Claude credential of the bot.');
  return Buffer.from(hkdfSync('sha256', secret, 'ab-bot-sobre', purpose, 32));
}

export function seal(value, { secret, purpose }) {
  const iv = randomBytes(12);
  const cipher = createCipheriv(ALGORITHM, keyFor(secret, purpose), iv);
  const body = Buffer.concat([cipher.update(JSON.stringify(value), 'utf8'), cipher.final()]);
  return Buffer.concat([iv, cipher.getAuthTag(), body]).toString('base64');
}

export function unseal(sealed, { secret, purpose }) {
  const raw = Buffer.from(String(sealed ?? ''), 'base64');
  if (raw.length < 29) throw new Error('The envelope is empty.');
  const decipher = createDecipheriv(ALGORITHM, keyFor(secret, purpose), raw.subarray(0, 12));
  decipher.setAuthTag(raw.subarray(12, 28));
  return JSON.parse(Buffer.concat([decipher.update(raw.subarray(28)), decipher.final()]).toString('utf8'));
}
