// Cada agente es Claude Code sin pantalla (`claude -p`): el pedido entra por la entrada estándar, la respuesta sale
// como eventos JSON y el resumen final con el esquema de su rol. Los registros de Actions son públicos: de cada
// evento se imprime sólo la herramienta y el archivo, nunca el contenido.

import { execSync, spawn as nodeSpawn } from 'node:child_process';
import path from 'node:path';
import { MODEL, ROLES } from '../config.mjs';
import { redact, truncate } from './text.mjs';

export function buildArgs({ role, schema, extraDir }) {
  const { maxTurns, effort, tools } = ROLES[role];
  const args = [
    '-p',
    '--model', MODEL,
    '--effort', effort,
    '--max-turns', String(maxTurns),
    '--permission-mode', 'dontAsk',
    // --tools deja ver sólo las herramientas del rol, y --allowedTools las aprueba: con la lista sola, el planificador
    // veía Bash, lo intentaba y dontAsk se lo rechazaba.
    '--tools', tools.join(','),
    '--allowedTools', tools.join(','),
    '--output-format', 'stream-json',
    '--verbose',
    '--json-schema', JSON.stringify(schema),
    // Sin Monitor el agente no se queda mirando la salida de un comando: lo corre y espera (ver BASH_SETTINGS).
    '--disallowedTools', 'Monitor',
    // Ningún servidor MCP, tampoco los conectores de la cuenta: lo que el agente hace afuera pasa sólo por lo anotado.
    '--strict-mcp-config',
  ];
  if (extraDir) args.push('--add-dir', extraDir);
  return args;
}

const SUBCOMMAND = /^[a-z][a-z0-9:._-]*$/;

export function progressLine(event, root = '') {
  if (event?.type !== 'assistant') return null;
  const lines = [];
  for (const block of event.message?.content ?? []) {
    if (block.type !== 'tool_use' || block.name === 'StructuredOutput') continue;
    const input = block.input ?? {};
    let detail = '';
    if (typeof input.file_path === 'string') detail = shortPath(input.file_path, root);
    else if (block.name === 'Bash' && typeof input.command === 'string') {
      const [command, subcommand] = input.command.trim().split(/\s+/);
      detail = SUBCOMMAND.test(subcommand ?? '') ? `${command} ${subcommand}` : command;
    }
    lines.push(`    · ${block.name}${detail ? ` ${detail}` : ''}`);
  }
  return lines.length ? lines.join('\n') : null;
}

function shortPath(file, root) {
  const normalized = file.replaceAll('\\', '/');
  const base = root.replaceAll('\\', '/').replace(/\/+$/, '');
  return base && normalized.startsWith(`${base}/`) ? normalized.slice(base.length + 1) : path.posix.basename(normalized);
}

export function finalResult(events) {
  const result = [...events].reverse().find((event) => event.type === 'result');
  if (!result) return { ok: false, error: 'Claude terminó sin resultado.', cost: 0, turns: 0 };
  const base = { cost: result.total_cost_usd ?? 0, turns: result.num_turns ?? 0 };
  if (result.subtype !== 'success') return { ok: false, error: `Claude terminó con «${result.subtype ?? 'error'}».`, ...base };
  // Un error de la API (la credencial, el cupo, el modelo) llega como «success» con is_error: el texto dice cuál fue.
  if (result.is_error) return { ok: false, error: `Claude respondió con un error: «${truncate(redact(result.result ?? ''), 300)}».`, ...base };
  if (!result.structured_output) return { ok: false, error: 'Claude no devolvió su resumen.', ...base };
  return { ok: true, output: result.structured_output, ...base };
}

// En Windows el paquete de npm trae un claude.exe, que se lanza sin pasar por una consola.
export function claudeBinary(env = process.env, platform = process.platform) {
  if (env.CLAUDE_BIN) return env.CLAUDE_BIN;
  if (platform !== 'win32') return 'claude';
  const root = execSync('npm root -g', { encoding: 'utf8' }).trim();
  return path.join(root, '@anthropic-ai', 'claude-code', 'bin', 'claude.exe');
}

// Un agente no recibe nada que parezca una credencial, salvo la de Claude (el token de la suscripción del titular o, si
// algún día se cambia, una clave de la API), que su CLI necesita. Los pasos con
// agentes ya corren sin las otras: esto cuida que tampoco aparezcan si alguien las agrega al entorno por error.
const SECRET_NAME = /TOKEN|SECRET|PASSWORD|PRIVATE|CREDENTIAL|^JIRA_|^BOT_APP|^ACTIONS_/i;
// Un comando espera en primer plano hasta 30 minutos y nunca pasa a segundo plano: en el piloto, el build y las escenas
// iban a segundo plano y el agente los esperaba con `sleep` y Monitor, turno tras turno (docs: env-vars y tools-reference).
// Con 10 minutos, las pruebas del front en el runner de Windows se cortaban (AB-125); en la suite completa, el trabajo
// más largo tiene 30.
const BASH_SETTINGS = { BASH_DEFAULT_TIMEOUT_MS: '1800000', BASH_MAX_TIMEOUT_MS: '1800000', CLAUDE_CODE_DISABLE_BACKGROUND_TASKS: '1' };
const CLAUDE_CREDENTIALS = ['CLAUDE_CODE_OAUTH_TOKEN', 'ANTHROPIC_API_KEY'];

export function agentEnv(env = process.env) {
  return Object.fromEntries(Object.entries(env).filter(([name]) => CLAUDE_CREDENTIALS.includes(name) || !SECRET_NAME.test(name)));
}

export function runAgent({ role, prompt, cwd, schema, extraDir, env = process.env, spawn = nodeSpawn, log = console.log, binary = claudeBinary() }) {
  // Sin credencial, o con un espacio en el medio, el CLI sólo dice «Not logged in»: mejor decir qué pasa con el secreto, y
  // no lanzarlo. Los espacios de los bordes los recorta el CLI.
  const credential = CLAUDE_CREDENTIALS.map((name) => env[name]?.trim()).find(Boolean);
  if (!credential) return Promise.resolve({ ok: false, error: 'Falta la credencial de Claude: el secreto BOT_CLAUDE_TOKEN está vacío.', cost: 0, turns: 0 });
  if (/\s/.test(credential)) {
    return Promise.resolve({ ok: false, error: 'El secreto BOT_CLAUDE_TOKEN tiene un espacio o un salto de línea en el medio: cargalo de nuevo en una sola línea.', cost: 0, turns: 0 });
  }
  return new Promise((resolve, reject) => {
    const child = spawn(binary, buildArgs({ role, schema, extraDir }), { cwd, env: { ...agentEnv(env), ...BASH_SETTINGS }, stdio: ['pipe', 'pipe', 'pipe'] });
    const results = [];
    let buffer = '';
    let stderr = '';
    let ended = false;
    let closed = false;

    const take = (line) => {
      if (!line.trim()) return;
      let event;
      try {
        event = JSON.parse(line);
      } catch {
        return;
      }
      if (event.type === 'result') results.push(event);
      const progress = progressLine(event, cwd);
      if (progress) log(redact(progress));
    };
    const finish = () => {
      if (!ended || !closed) return;
      const result = finalResult(results);
      if (!result.ok && stderr) log(`    ! ${redact(stderr.trim().split('\n').slice(-3).join(' | '))}`);
      resolve(result);
    };

    child.stdout.setEncoding('utf8');
    child.stdout.on('data', (chunk) => {
      buffer += chunk;
      let index;
      while ((index = buffer.indexOf('\n')) >= 0) {
        take(buffer.slice(0, index));
        buffer = buffer.slice(index + 1);
      }
    });
    child.stdout.on('end', () => {
      take(buffer);
      ended = true;
      finish();
    });
    child.stderr.setEncoding('utf8');
    child.stderr.on('data', (chunk) => {
      stderr = (stderr + chunk).slice(-2000);
    });
    child.on('error', reject);
    child.on('close', () => {
      closed = true;
      finish();
    });
    child.stdin.end(prompt);
  });
}
