// Builds the application with the private code of a company in a copy apart (ADR 0048). It never writes in the repositories.
import { execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { hash } from '../shared/core.mjs';

const NAMES = { backend: 'ArquitecturaBase', frontend: 'ArquitecturaBaseFront' };
const COMPOSITION = 'src/ArquitecturaBase.Api/Program.PrivateModules.Packaged.cs';
const LANDINGS = 'src/modules/packaged.ts';
const MIGRATIONS = 'src/ArquitecturaBase.Infrastructure/Persistence/Migrations';
const RECORD = '.private-build';

// Where each folder of a company goes, and the only files that travel: no documents, settings, data or credentials.
const LAYERS = ['Domain', 'Application', 'Infrastructure', 'Api'];
const TESTS = ['Domain.UnitTests', 'Application.UnitTests', 'Api.IntegrationTests', 'ArchitectureTests'];
const DESTINATIONS = Object.fromEntries([
  ...LAYERS.map(layer => [`backend/${layer}`, { project: `src/ArquitecturaBase.${layer}`, sources: ['.cs', '.resx'] }]),
  ...TESTS.map(project => [`tests/${project}`, { project: `tests/ArquitecturaBase.${project}`, sources: ['.cs', '.json'] }]),
]);

// The screens go to the folder of the module in the front, with their images and fonts.
const SCREENS = ['.ts', '.tsx', '.css', '.png', '.jpg', '.webp', '.svg', '.woff2'];

const check = (condition, message) => { if (!condition) throw new Error(message); };

/** GIT_OPTIONAL_LOCKS: reading the state of a repository does not rewrite its index. */
const git = (root, args) => execFileSync('git', ['-c', `safe.directory=${root.replaceAll('\\', '/')}`, ...args], {
  cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024, env: { ...process.env, GIT_OPTIONAL_LOCKS: '0' },
});

const succeeds = action => { try { action(); return true; } catch { return false; } };
const lines = text => text.split('\0').filter(Boolean);

export function build({ manifestPath, output, repositories, draft = false, versions = toolVersions }) {
  const source = path.dirname(path.resolve(manifestPath));
  const manifest = readManifest(manifestPath);
  const target = path.resolve(output);
  checkOutput(target, [repositories.backend, repositories.frontend, source]);

  const revisions = {
    backend: revision('backend', repositories.backend, manifest.base, draft),
    frontend: revision('frontend', repositories.frontend, manifest.base, draft),
    run: draft ? null : manifest.base.run,
    private: git(source, ['rev-parse', 'HEAD']).trim(),
  };
  const modules = manifest.modules.map(module => readModule(source, module, path.basename(manifestPath), draft));
  checkLandings(modules);

  mkdirSync(path.join(target, RECORD), { recursive: true });
  const trees = Object.keys(NAMES).map(name => exportTree(repositories[name], revisions[name], target, name));
  const copy = path.join(target, NAMES.backend), frontCopy = path.join(target, NAMES.frontend);
  for (const { id } of modules) {
    check(!git(copy, ['ls-files', '--', `src/*/Modules/${id}/*`]) && !git(frontCopy, ['ls-files', '--', `src/modules/${id}/*`]),
      `The module ${id} is already in the template.`);
  }

  const files = new Map(modules.flatMap(module => module.files.map(file => [file.path, file.content])));
  if (modules.length) files.set(COMPOSITION, Buffer.from(composition(modules)));
  placeFiles(copy, files);
  const screens = new Map(modules.flatMap(module => module.screens.map(file => [file.path, file.content])));
  if (screens.size) screens.set(LANDINGS, Buffer.from(landings(modules)));
  placeFiles(frontCopy, screens);

  const migrations = readdirSync(path.join(copy, MIGRATIONS)).filter(name => /^\d{14}_\w+\.cs$/.test(name)).sort();
  const hashed = own => own.map(file => ({ path: file.path, hash: hash(file.content) }));
  const listed = modules.map(({ id, installations, files: own, screens, leftOut }) =>
    ({ id, installations, files: hashed(own), screens: hashed(screens), leftOut }));
  const record = {
    draft, revisions, versions: versions(copy), modules: listed,
    migrations: { count: migrations.length, last: migrations.at(-1)?.slice(0, -'.cs'.length) ?? null },
    fingerprint: hash(JSON.stringify([trees, [...files, ...screens].map(([name, content]) => [name, hash(content)]).sort()])),
  };
  writeFileSync(path.join(target, RECORD, 'record.json'), JSON.stringify(record, null, 2) + '\n');
  return record;
}

function readManifest(file) {
  const { base = {}, modules } = JSON.parse(readFileSync(file, 'utf8'));
  check(Array.isArray(modules), 'The manifest needs its list of modules.');
  const seen = new Set();
  for (const { id, folder, installations } of modules) {
    // The id names folders, namespaces and the first segment of an error code, and is visible in routes: never the company.
    check(/^[A-Z][A-Za-z]{2,29}$/.test(id), `Invalid module id: ${id}. Letters only, starting with a capital.`);
    check(/^[A-Za-z0-9][A-Za-z0-9_-]*$/.test(folder), `Invalid folder of the module ${id}: a folder of the private repository, by its name.`);
    check(Array.isArray(installations) && installations.length > 0 && installations.every(name => /^[a-z][a-z0-9]{1,11}$/.test(name)),
      `The module ${id} needs at least one valid installation, as the one of provision-azure.sh.`);
    for (const key of [`id ${id.toLowerCase()}`, `folder ${folder.toLowerCase()}`]) {
      check(!seen.has(key), `The manifest has a repeated ${key}.`);
      seen.add(key);
    }
  }
  return { base, modules: modules.toSorted((a, b) => a.id < b.id ? -1 : 1) };
}

/** A draft takes the current commit. Otherwise both come from the green run that the manifest names, and are in main. */
function revision(name, repository, base, draft) {
  if (draft) return git(repository, ['rev-parse', 'HEAD']).trim();
  const sha = base[name];
  check(/^[0-9a-f]{40}$/.test(sha), `The manifest needs the full commit of ${NAMES[name]}.`);
  check(Number.isSafeInteger(base.run) && base.run > 0, 'The manifest needs the green run that verified both commits. Use --pin <run>.');
  check(succeeds(() => git(repository, ['merge-base', '--is-ancestor', sha, 'refs/remotes/origin/main'])),
    `${NAMES[name]} ${sha.slice(0, 12)} is not in its main. Fetch it, or pin another run.`);
  return sha;
}

function readModule(source, { id, folder, installations }, manifestName, draft) {
  const parts = [`${folder}/backend`, `${folder}/tests`, `${folder}/frontend`];
  check(draft || !git(source, ['status', '--porcelain', '--', manifestName, ...parts]),
    `The private repository has changes of ${id} without a commit. Commit them, or build a draft.`);
  const names = [...new Set(lines(git(source, ['ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', ...parts])))].sort();
  const files = [], screens = [], leftOut = [];
  for (const name of names) {
    const absolute = path.join(source, name);
    if (!existsSync(absolute)) continue; // Deleted in a draft.
    const relative = name.slice(folder.length + 1);
    check(realpathSync(absolute) === path.join(realpathSync(source), name), `${relative} is a link: only the files of the module travel.`);
    const [area, layer, ...rest] = relative.split('/');
    const destination = DESTINATIONS[`${area}/${layer}`], extension = path.extname(name);
    if (destination && rest.length && destination.sources.includes(extension)) {
      files.push({ path: `${destination.project}/Modules/${id}/${rest.join('/')}`, content: readFileSync(absolute) });
    } else if (area === 'frontend' && SCREENS.includes(extension)) {
      screens.push({ path: `src/modules/${id}/${relative.slice('frontend/'.length)}`, content: readFileSync(absolute) });
    } else {
      check(extension !== '.cs', `${relative} is not in a known layer: ${Object.keys(DESTINATIONS).join(', ')}.`);
      leftOut.push(relative);
    }
  }
  const layers = LAYERS.slice(1).filter(layer => files.some(file => file.path.startsWith(`src/ArquitecturaBase.${layer}/`)));
  const hasLanding = screens.some(file => file.path === `src/modules/${id}/Landing.tsx`);
  check(hasLanding || !screens.length, `The module ${id} has a frontend without Landing.tsx, the only screen that it can bring.`);
  check(layers.length || hasLanding, `The module ${id} has no sources in backend/${LAYERS.slice(1).join(', backend/')} nor frontend/Landing.tsx.`);
  const sorted = list => list.sort((a, b) => a.path < b.path ? -1 : 1);
  return { id, installations, layers, hasLanding, files: sorted(files), screens: sorted(screens), leftOut };
}

/** An installation shows one landing: with two, which one would depend on the order. */
function checkLandings(modules) {
  const owners = new Map();
  for (const { id, installations } of modules.filter(module => module.hasLanding)) {
    for (const name of installations) {
      check(!owners.has(name), `The installation ${name} has the landings of ${owners.get(name)} and ${id}.`);
      owners.set(name, id);
    }
  }
}

/** The list of the front (src/modules/packaged.ts). Each landing is asked for only where it is shown. */
function landings(modules) {
  return `// The private build wrote this file from its manifest (ADR 0048).
import { lazy, type ComponentType } from "react";

export const privateLandings: Readonly<Record<string, ComponentType>> = {
${modules.filter(module => module.hasLanding).map(({ id }) => `  ${id}: lazy(() => import("./${id}/Landing")),`).join('\n')}
};
`;
}

/** The other part of Program (src/ArquitecturaBase.Api/Program.PrivateModules.cs): explicit, nothing is discovered. */
function composition(modules) {
  const usings = modules.flatMap(({ id, layers }) => layers.map(layer => `using ArquitecturaBase.${layer}.Modules.${id};`));
  const added = modules.map(({ id, layers, installations, hasLanding }) => {
    const calls = layers.map(layer => `\n            .Add${id}${layer}(${layer === 'Infrastructure' ? 'configuration' : ''})`);
    const register = calls.length ? `(services, configuration) => services${calls.join('')}` : '(_, _) => { }';
    return `        modules.Add(new("${id}", [${installations.map(name => `"${name}"`).join(', ')}], ${register}${hasLanding ? ', HasLanding: true' : ''}));`;
  });
  return `// <auto-generated>The private build wrote this file from its manifest (ADR 0048).</auto-generated>
${['using ArquitecturaBase.Api.Hosting;', ...usings].sort().join('\n')}

public partial class Program
{
    static partial void AddPackagedModules(ICollection<PrivateModule> modules)
    {
${added.join('\n')}
    }
}
`;
}

/** The copy is outside every repository, and a folder is reused only if this tool made it. */
function checkOutput(target, repositories) {
  const inside = (parent, child) => { const relative = path.relative(parent, child); return !relative.startsWith('..') && !path.isAbsolute(relative); };
  let existing = target;
  while (!existsSync(existing)) existing = path.dirname(existing);
  const real = path.join(realpathSync(existing), path.relative(existing, target));
  for (const repository of repositories.map(root => realpathSync(root))) {
    check(!inside(repository, real) && !inside(real, repository), `The copy goes outside the repositories: ${target}`);
  }
  check(!existsSync(target) || !readdirSync(target).length || existsSync(path.join(target, RECORD)),
    `${target} has files and is not a private build. Choose another folder.`);
}

/**
 * The files of a commit, in a repository that borrows the objects of the original and has no remote: nothing of the copy can be pushed.
 * A new commit only changes what differs, and what somebody edited in the copy goes back.
 */
function exportTree(repository, sha, target, name) {
  const copy = path.join(target, NAMES[name]);
  if (!existsSync(copy)) git(target, ['init', '--quiet', copy]);
  // By hand and not with a shared clone, which copies the objects once when the original has a short history.
  const original = git(repository, ['rev-parse', '--path-format=absolute', '--git-common-dir']).trim();
  writeFileSync(path.join(copy, '.git/objects/info/alternates'), `${original}/objects\n`);
  if (existsSync(path.join(original, 'shallow'))) copyFileSync(path.join(original, 'shallow'), path.join(copy, '.git/shallow'));
  git(copy, ['checkout', '--quiet', '--force', '--detach', sha]);
  return git(copy, ['rev-parse', 'HEAD^{tree}']).trim();
}

/** Only what changed is written, so the next compilation is short. What the copy has and nobody declares goes away. */
function placeFiles(copy, files) {
  const added = lines(git(copy, ['ls-files', '-z', '--others', '--exclude-standard']));
  for (const name of added.filter(name => !files.has(name))) {
    rmSync(path.join(copy, name));
    for (let folder = path.dirname(name); folder !== '.' && !readdirSync(path.join(copy, folder)).length; folder = path.dirname(folder)) {
      rmSync(path.join(copy, folder), { recursive: true });
    }
  }
  for (const [name, content] of files) {
    const file = path.join(copy, name);
    if (existsSync(file) && readFileSync(file).equals(content)) continue;
    mkdirSync(path.dirname(file), { recursive: true });
    writeFileSync(file, content);
  }
}

function toolVersions(copy) {
  const version = (program, ...args) => execFileSync(program, args, { cwd: copy, encoding: 'utf8', shell: process.platform === 'win32' }).trim();
  return { dotnet: version('dotnet', '--version'), node: process.version, npm: version('npm', '--version'), git: version('git', '--version') };
}
