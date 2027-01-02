// Command line of the private build. What it does and why: README.md.
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { parseArgs } from 'node:util';
import { build } from './build.mjs';
import { pin } from './pin.mjs';

const backend = path.resolve(import.meta.dirname, '..', '..');
const { values: options } = parseArgs({ options: {
  manifest: { type: 'string' }, output: { type: 'string' }, pin: { type: 'string' }, start: { type: 'string' },
  draft: { type: 'boolean', default: false }, test: { type: 'boolean', default: false },
} });

try {
  if (!options.manifest) throw new Error('usage: node run.mjs --manifest <file> [--pin <run>] [--draft] [--output <folder>] [--test] [--start <installation>]');
  if (options.pin) {
    const base = await pin({ manifestPath: options.manifest, run: Number(options.pin) });
    console.log(`private-build: pinned run ${base.run}: ArquitecturaBase ${base.backend}, ArquitecturaBaseFront ${base.frontend}`);
  } else {
    await buildAndRun();
  }
} catch (error) {
  console.error(`private-build: ${error.message}`);
  process.exitCode = 1;
}

async function buildAndRun() {
  const output = path.resolve(options.output ?? path.join(tmpdir(), 'private-build'));
  const record = build({
    manifestPath: options.manifest, output, draft: options.draft,
    repositories: { backend, frontend: path.resolve(backend, '..', 'ArquitecturaBaseFront') },
  });
  const copy = path.join(output, 'ArquitecturaBase');
  console.log(`private-build: ${options.draft ? 'draft' : 'approved revisions'} in ${output}`);
  for (const module of record.modules) {
    console.log(`  ${module.id}: ${module.files.length + module.screens.length} files, for ${module.installations.join(', ')}`);
    if (module.leftOut.length) console.log(`    left out: ${module.leftOut.join(', ')}`);
  }
  if (options.test) await test(record, copy, path.join(output, '.private-build', 'record.json'));
  if (options.start) await start(record, copy, options.start);
}

/** The architecture rules, the parity of the texts, the isolation between installations and what each module brings. */
async function test(record, copy, file) {
  const project = name => `tests/ArquitecturaBase.${name}/ArquitecturaBase.${name}.csproj`;
  const own = name => record.modules.filter(module => module.files.some(source => source.path.startsWith(`tests/ArquitecturaBase.${name}/`)))
    .flatMap(module => ['--filter-class', `ArquitecturaBase.${name}.Modules.${module.id}.*`]);
  const steps = [['build', 'ArquitecturaBase.slnx'], ['test', '--no-build', '--project', project('ArchitectureTests')]];
  for (const [name, common] of [
    ['Domain.UnitTests', []],
    ['Application.UnitTests', ['--filter-class', 'ArquitecturaBase.Application.UnitTests.Resources.ResourceParityTests']],
    ['Api.IntegrationTests', ['--filter-class', 'ArquitecturaBase.Api.IntegrationTests.Hosting.PrivateModuleIsolationTests']],
  ]) {
    const filters = [...common, ...own(name)];
    if (filters.length) steps.push(['test', '--no-build', '--project', project(name), '--', ...filters]);
  }
  const commands = steps.map(args => ['dotnet', args, copy]);
  // The compilation of the front also stops if a file of a module ends up out of its folder.
  if (record.modules.some(module => module.screens.length)) {
    const front = path.join(path.dirname(copy), 'ArquitecturaBaseFront');
    commands.push(['npm', ['ci', '--no-audit', '--no-fund'], front], ['npm', ['run', 'build'], front],
      ['npx', ['vitest', 'run', 'src/modules', 'src/test/architecture', 'src/layouts'], front]);
  }
  const checks = [];
  for (const [program, args, folder] of commands) {
    const started = Date.now(), code = await run(program, args, folder);
    checks.push({ command: `${program} ${args.join(' ')}`, passed: code === 0, seconds: Math.round((Date.now() - started) / 1000) });
    if (code !== 0) break;
  }
  writeFileSync(file, JSON.stringify({ ...JSON.parse(readFileSync(file, 'utf8')), checks }, null, 2) + '\n');
  const failed = checks.find(check => !check.passed);
  if (failed) throw new Error(`failed: ${failed.command}`);
  console.log(`private-build: ${checks.length} checks passed.`);
}

/** Aspire and the SPA in the copy, as one installation, with the modules that the manifest gives it. */
async function start(record, copy, installation) {
  const own = record.modules.filter(module => module.installations.includes(installation));
  if (!own.length) throw new Error(`no module is assigned to the installation ${installation}.`);
  const env = { Installation__Id: installation, ...Object.fromEntries(own.map(module => [`Modules__${module.id}__Enabled`, 'true'])) };
  console.log(`private-build: starting ${installation} with ${own.map(module => module.id).join(', ')}. End it with: aspire stop`);
  process.exitCode = await run('aspire', ['run'], copy, env);
}

function run(program, args, cwd, env = {}) {
  return new Promise((resolve, reject) => {
    const child = spawn(program, args, { cwd, env: { ...process.env, ...env }, stdio: 'inherit', shell: process.platform === 'win32' && program.startsWith('np') });
    child.on('error', reject);
    child.on('close', resolve);
  });
}
