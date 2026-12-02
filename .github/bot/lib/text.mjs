// Textos que salen del bot: los repos son públicos y Jira lo lee el equipo, así que nada sale sin pasar por acá.

const SECRET_PATTERNS = [
  /sk-ant-[A-Za-z0-9_-]{8,}/g,
  /\bgh[pousr]_[A-Za-z0-9]{20,}/g,
  /\bgithub_pat_[A-Za-z0-9_]{20,}/g,
  /\bATATT[A-Za-z0-9_=-]{16,}/g,
  /x-access-token:[^@\s]+@/g,
  /-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----/g,
];

export function redact(text) {
  return SECRET_PATTERNS.reduce((value, pattern) => value.replace(pattern, '[oculto]'), String(text ?? ''));
}

export function truncate(text, max = 4000) {
  const value = String(text ?? '');
  return value.length <= max ? value : `${value.slice(0, max - 1)}…`;
}

// Lo último es lo que más importa en una conversación: si no entra, se pierde el principio.
export function lastPart(text, max) {
  const value = String(text ?? '');
  return value.length <= max ? value : `…${value.slice(value.length - max + 1)}`;
}

// La clave llega de afuera (Jira, un formulario de Actions): se valida antes de usarla en cualquier lado.
export function validTicket(value) {
  if (!/^AB-[1-9]\d{0,5}$/.test(String(value ?? ''))) throw new Error(`Invalid ticket key: ${JSON.stringify(value)}`);
  return value;
}

// Jira lee el texto de la API 2 como wiki, donde un «#» al principio del renglón es una lista numerada: un «### Lo que
// vi» de un agente salía «1. 1. Lo que vi» (AB-170). Los títulos de Markdown pasan a los de la wiki.
export function wikiHeadings(text) {
  return String(text ?? '').replace(/^(#{1,6})[ \t]+(?=\S)/gm, (_, hashes) => `h${hashes.length}. `);
}

export function bullets(items) {
  return items.length ? items.map((item) => `- ${item}`).join('\n') : '- (nada)';
}
