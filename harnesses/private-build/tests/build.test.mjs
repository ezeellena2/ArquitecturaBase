import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, symlinkSync, utimesSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { pathToFileURL } from 'node:url';
import { build } from '../build.mjs';
import { pin } from '../pin.mjs';

const COMPOSITION = 'ArquitecturaBase/src/ArquitecturaBase.Api/Program.PrivateModules.Packaged.cs';
const SCREENS = 'ArquitecturaBaseFront/src/modules';
const NO_LANDINGS = 'export const privateLandings = {};\n';

function write(root, files) {
  for (const [name, content] of Object.entries(files)) {
    const file = path.join(root, name);
    mkdirSync(path.dirname(file), { recursive: true });
    writeFileSync(file, content);
  }
}

const git = (root, ...args) => execFileSync('git', ['-C', root, '-c', 'user.name=t', '-c', 'user.email=t@example.test', ...args],
  { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();

function commit(root, message) {
  git(root, 'add', '-A');
  git(root, 'commit', '-q', '--allow-empty', '-m', message);
  return git(root, 'rev-parse', 'HEAD');
}

// What origin/main has is what passed the review of the public repositories.
const approve = root => git(root, 'update-ref', 'refs/remotes/origin/main', 'HEAD');

/** Three repositories side by side, as in the PC: both public ones and the private one with a folder per company. */
function workspace(t) {
  const root = mkdtempSync(path.join(tmpdir(), 'private-build-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const backend = path.join(root, 'ArquitecturaBase'), frontend = path.join(root, 'ArquitecturaBaseFront'), source = path.join(root, 'private');
  write(backend, {
    '.gitignore': 'bin/\nobj/\n',
    'src/ArquitecturaBase.Api/Program.cs': 'run();\n',
    'src/ArquitecturaBase.Domain/Modules/Tides/Tide.cs': 'class Tide;\n',
    'src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20260101000000_First.cs': '',
    'src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20260202000000_Second.cs': '',
    'src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20260202000000_Second.Designer.cs': '',
    'src/ArquitecturaBase.Infrastructure/Persistence/Migrations/ApplicationDbContextModelSnapshot.cs': '',
  });
  write(frontend, { 'package.json': '{}\n', 'src/main.tsx': 'start();\n', 'src/modules/packaged.ts': NO_LANDINGS, 'src/modules/Tides/Landing.tsx': 'tides\n' });
  write(source, {
    'NorthCompany/backend/Domain/LighthouseErrors.cs': 'class LighthouseErrors;\n',
    'NorthCompany/backend/Application/LighthouseApplicationRegistration.cs': 'class A;\n',
    'NorthCompany/backend/Application/Resources/Errors.resx': '<root/>\n',
    'NorthCompany/backend/Infrastructure/LighthouseInfrastructureRegistration.cs': 'class I;\n',
    'NorthCompany/backend/Api/LighthouseApiRegistration.cs': 'class P;\n',
    'NorthCompany/tests/Api.IntegrationTests/LighthouseTests.cs': 'class T;\n',
    'NorthCompany/docs/index.mdx': 'the manual\n',
    'SouthCompany/backend/Api/HarborApiRegistration.cs': 'class H;\n',
  });
  for (const repository of [backend, frontend, source]) { git(repository, 'init', '-q', '-b', 'main'); commit(repository, 'first'); }
  approve(backend);
  approve(frontend);
  const modules = [
    { id: 'Lighthouse', folder: 'NorthCompany', installations: ['north'] },
    { id: 'Harbor', folder: 'SouthCompany', installations: ['south', 'east'] },
  ];
  const space = {
    root, backend, frontend, source, modules, output: path.join(root, 'output'), manifest: path.join(source, 'build.json'),
    /** Saves the manifest with the current commits as the approved ones, and commits it. */
    declare(changes = {}) {
      const base = { backend: git(backend, 'rev-parse', 'HEAD'), frontend: git(frontend, 'rev-parse', 'HEAD'), run: 7 };
      writeFileSync(space.manifest, JSON.stringify({ base, modules: space.modules, ...changes }));
      commit(source, 'manifest');
      return base;
    },
    build: (options = {}) => build({ manifestPath: space.manifest, output: space.output, repositories: { backend, frontend }, versions: () => ({ node: 'test' }), ...options }),
    // Git for Windows may write the copy with its own line endings.
    read: name => readFileSync(path.join(space.output, name), 'utf8').replaceAll('\r\n', '\n'),
    has: name => existsSync(path.join(space.output, name)),
  };
  space.declare();
  return space;
}

test('the public application builds alone: the copy is the approved revision and nothing else', t => {
  const space = workspace(t);
  space.modules = [];
  const base = space.declare();

  const result = space.build();

  assert.equal(space.read('ArquitecturaBase/src/ArquitecturaBase.Api/Program.cs'), 'run();\n');
  assert.equal(space.read('ArquitecturaBaseFront/src/main.tsx'), 'start();\n');
  assert.equal(space.has(COMPOSITION), false);
  for (const name of ['ArquitecturaBase', 'ArquitecturaBaseFront']) {
    const copy = path.join(space.output, name);
    assert.deepEqual([git(copy, 'status', '--porcelain'), git(copy, 'remote'), git(copy, 'branch', '--show-current')], ['', '', '']);
  }
  assert.deepEqual(readdirSync(space.output).sort(), ['.private-build', 'ArquitecturaBase', 'ArquitecturaBaseFront']);
  assert.deepEqual([result.revisions.backend, result.revisions.frontend, result.modules], [base.backend, base.frontend, []]);
});

test('each layer goes to the folder of its module, and only sources travel', t => {
  const space = workspace(t);
  write(space.source, {
    'NorthCompany/backend/Api/appsettings.json': '{"Password":"x"}',
    'NorthCompany/backend/Application/AGENTS.md': 'rules',
    'NorthCompany/backend/Infrastructure/.env': 'KEY=1',
    'NorthCompany/tests/Api.IntegrationTests/Fixtures/answer.json': '{}',
    'NorthCompany/tests/Api.IntegrationTests/Fixtures/balances.xlsx': 'data',
  });
  space.declare();

  const result = space.build();

  const north = result.modules.find(module => module.id === 'Lighthouse');
  assert.deepEqual(north.files.map(file => file.path), [
    'src/ArquitecturaBase.Api/Modules/Lighthouse/LighthouseApiRegistration.cs',
    'src/ArquitecturaBase.Application/Modules/Lighthouse/LighthouseApplicationRegistration.cs',
    'src/ArquitecturaBase.Application/Modules/Lighthouse/Resources/Errors.resx',
    'src/ArquitecturaBase.Domain/Modules/Lighthouse/LighthouseErrors.cs',
    'src/ArquitecturaBase.Infrastructure/Modules/Lighthouse/LighthouseInfrastructureRegistration.cs',
    'tests/ArquitecturaBase.Api.IntegrationTests/Modules/Lighthouse/Fixtures/answer.json',
    'tests/ArquitecturaBase.Api.IntegrationTests/Modules/Lighthouse/LighthouseTests.cs',
  ]);
  for (const file of north.files) assert.ok(space.has(path.join('ArquitecturaBase', file.path)), file.path);
  assert.deepEqual(north.leftOut, [
    'backend/Api/appsettings.json', 'backend/Application/AGENTS.md', 'backend/Infrastructure/.env',
    'tests/Api.IntegrationTests/Fixtures/balances.xlsx',
  ]);
  assert.doesNotMatch(JSON.stringify(result), /NorthCompany|SouthCompany|the manual/);
});

test('the composition lists the modules of the manifest with the layers that each one has', t => {
  const space = workspace(t);

  space.build();

  assert.equal(space.read(COMPOSITION), `// <auto-generated>The private build wrote this file from its manifest (ADR 0048).</auto-generated>
using ArquitecturaBase.Api.Hosting;
using ArquitecturaBase.Api.Modules.Harbor;
using ArquitecturaBase.Api.Modules.Lighthouse;
using ArquitecturaBase.Application.Modules.Lighthouse;
using ArquitecturaBase.Infrastructure.Modules.Lighthouse;

public partial class Program
{
    static partial void AddPackagedModules(ICollection<PrivateModule> modules)
    {
        modules.Add(new("Harbor", ["south", "east"], (services, configuration) => services
            .AddHarborApi()));
        modules.Add(new("Lighthouse", ["north"], (services, configuration) => services
            .AddLighthouseApplication()
            .AddLighthouseInfrastructure(configuration)
            .AddLighthouseApi()));
    }
}
`);
});

test('the screens of a module go to its folder of the front, which lists its landing', t => {
  const space = workspace(t);
  write(space.source, {
    'NorthCompany/frontend/Landing.tsx': 'landing\n',
    'NorthCompany/frontend/Landing.test.tsx': 'test\n',
    'NorthCompany/frontend/landing.css': 'css\n',
    'NorthCompany/frontend/images/boat.jpg': 'boat',
    'NorthCompany/frontend/fonts/title.woff2': 'font',
    'NorthCompany/frontend/AGENTS.md': 'rules',
    'NorthCompany/frontend/.env': 'KEY=1',
    'NorthCompany/frontend/customers.json': '{}',
  });
  space.declare();

  const result = space.build();

  const north = result.modules.find(module => module.id === 'Lighthouse');
  assert.deepEqual(north.screens.map(file => file.path), ['Landing.test.tsx', 'Landing.tsx', 'fonts/title.woff2', 'images/boat.jpg', 'landing.css']
    .map(name => `src/modules/Lighthouse/${name}`));
  for (const file of north.screens) assert.ok(space.has(path.join('ArquitecturaBaseFront', file.path)), file.path);
  assert.deepEqual(north.leftOut, ['frontend/.env', 'frontend/AGENTS.md', 'frontend/customers.json']);
  assert.equal(space.read(`${SCREENS}/packaged.ts`), `// The private build wrote this file from its manifest (ADR 0048).
import { lazy, type ComponentType } from "react";

export const privateLandings: Readonly<Record<string, ComponentType>> = {
  Lighthouse: lazy(() => import("./Lighthouse/Landing")),
};
`);
  assert.match(space.read(COMPOSITION), /\.AddLighthouseApi\(\), HasLanding: true\)\);/);
  assert.match(space.read(COMPOSITION), /\.AddHarborApi\(\)\)\);/);

  rmSync(path.join(space.source, 'NorthCompany/frontend'), { recursive: true });
  space.declare();
  const without = space.build();

  assert.equal(space.has(`${SCREENS}/Lighthouse`), false);
  assert.equal(space.read(`${SCREENS}/packaged.ts`), NO_LANDINGS);
  assert.notEqual(without.fingerprint, result.fingerprint);
});

test('a module can be only its landing', t => {
  const space = workspace(t);
  write(space.source, { 'WestCompany/frontend/Landing.tsx': 'landing\n' });
  space.modules = [{ id: 'Beacon', folder: 'WestCompany', installations: ['west'] }];
  space.declare();

  space.build();

  assert.equal(space.read(COMPOSITION), `// <auto-generated>The private build wrote this file from its manifest (ADR 0048).</auto-generated>
using ArquitecturaBase.Api.Hosting;

public partial class Program
{
    static partial void AddPackagedModules(ICollection<PrivateModule> modules)
    {
        modules.Add(new("Beacon", ["west"], (_, _) => { }, HasLanding: true));
    }
}
`);
});

test('screens without a landing, two landings in one installation or a folder of the template are rejected', t => {
  const space = workspace(t);
  write(space.source, { 'NorthCompany/frontend/Home.tsx': 'another name\n' });
  space.declare();
  assert.throws(() => space.build(), /Landing\.tsx/);

  rmSync(path.join(space.source, 'NorthCompany/frontend'), { recursive: true });
  write(space.source, { 'NorthCompany/frontend/Landing.tsx': 'one\n', 'SouthCompany/frontend/Landing.tsx': 'two\n' });
  space.modules[0].installations = ['north', 'east'];
  space.declare();
  assert.throws(() => space.build(), /east has the landings of Harbor and Lighthouse/);

  space.modules = [{ id: 'Tides', folder: 'NorthCompany', installations: ['north'] }];
  space.declare();
  assert.throws(() => space.build(), /already in the template/);
});

test('private screens without a commit are rejected', t => {
  const space = workspace(t);
  write(space.source, { 'NorthCompany/frontend/Landing.tsx': 'landing\n' });

  assert.throws(() => space.build(), /without a commit/);
});

test('building again brings what changed, takes away what is gone and leaves the rest untouched', t => {
  const space = workspace(t);
  space.build();
  const old = new Date('2026-01-01T00:00:00Z');
  const copy = name => path.join(space.output, 'ArquitecturaBase', name);
  const kept = ['src/ArquitecturaBase.Domain/Modules/Tides/Tide.cs', 'src/ArquitecturaBase.Domain/Modules/Lighthouse/LighthouseErrors.cs'];
  write(space.output, { 'ArquitecturaBase/src/ArquitecturaBase.Api/bin/app.dll': 'compiled' });
  utimesSync(copy(kept[1]), old, old);
  const written = statSync(copy(kept[0])).mtimeMs;

  write(space.backend, { 'src/ArquitecturaBase.Api/Program.cs': 'run(2);\n', 'src/ArquitecturaBase.Api/New.cs': 'new\n' });
  rmSync(path.join(space.backend, 'src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20260202000000_Second.cs'));
  commit(space.backend, 'second');
  approve(space.backend);
  write(space.source, { 'NorthCompany/backend/Api/LighthouseApiRegistration.cs': 'class P2;\n' });
  rmSync(path.join(space.source, 'NorthCompany/backend/Application/Resources/Errors.resx'));
  writeFileSync(copy(kept[0]), 'edited by hand in the copy');
  space.modules = space.modules.slice(0, 1);
  space.declare();
  space.build();

  assert.equal(space.read('ArquitecturaBase/src/ArquitecturaBase.Api/Program.cs'), 'run(2);\n');
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/New.cs'));
  assert.equal(space.has('ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Persistence/Migrations/20260202000000_Second.cs'), false);
  assert.equal(space.read('ArquitecturaBase/src/ArquitecturaBase.Api/Modules/Lighthouse/LighthouseApiRegistration.cs'), 'class P2;\n');
  assert.equal(space.has('ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Lighthouse/Resources/Errors.resx'), false);
  assert.equal(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/Modules/Harbor'), false);
  assert.doesNotMatch(space.read(COMPOSITION), /Harbor/);
  assert.equal(space.read(`ArquitecturaBase/${kept[0]}`), 'class Tide;\n');
  assert.equal(statSync(copy(kept[1])).mtimeMs, old.getTime());
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/bin/app.dll'));
  assert.ok(written > 0);
});

test('a repository cloned with a short history also brings its new commits', t => {
  const space = workspace(t);
  commit(space.backend, 'second');
  const short = path.join(space.root, 'short');
  git(space.root, 'clone', '-q', '--depth', '1', pathToFileURL(space.backend).href, short);
  const options = { draft: true, repositories: { backend: short, frontend: space.frontend } };
  space.build(options);
  write(short, { 'src/ArquitecturaBase.Api/Later.cs': 'later\n' });
  const later = commit(short, 'later');

  const result = space.build(options);

  assert.equal(result.revisions.backend, later);
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/Later.cs'));
  assert.equal(git(path.join(space.output, 'ArquitecturaBase'), 'rev-list', '--count', 'HEAD'), '2');
});

test('the public repositories stay as they were', t => {
  const space = workspace(t);
  const state = () => [space.backend, space.frontend, space.source].map(root => [
    git(root, 'status', '--porcelain', '--ignored'), git(root, 'rev-parse', 'HEAD'), git(root, 'for-each-ref'), git(root, 'worktree', 'list'),
    readFileSync(path.join(root, '.git/index')).toString('base64'),
  ]);
  const before = state();

  space.build();
  space.build();

  assert.deepEqual(state(), before);
});

for (const [name, change, message] of [
  ['a revision that is not in main', space => { write(space.backend, { 'x.cs': '' }); commit(space.backend, 'not approved'); }, /ArquitecturaBase [0-9a-f]{12} is not in its main/],
  ['a revision of the front that is not in main', space => { write(space.frontend, { 'x.ts': '' }); commit(space.frontend, 'not approved'); }, /ArquitecturaBaseFront [0-9a-f]{12} is not in its main/],
]) {
  test(`${name} is rejected`, t => {
    const space = workspace(t);
    change(space);
    space.declare();

    assert.throws(() => space.build(), message);
    assert.equal(existsSync(space.output), false);
  });
}

test('a revision without a green run, abbreviated or missing is rejected', t => {
  const space = workspace(t);
  const base = space.declare();
  for (const [wrong, message] of [
    [{ ...base, run: undefined }, /green run/],
    [{ ...base, backend: base.backend.slice(0, 12) }, /full commit/],
    [{ ...base, backend: 'main' }, /full commit/],
    [{ ...base, frontend: '0'.repeat(40) }, /is not in its main/],
    [undefined, /full commit/],
  ]) {
    space.declare({ base: wrong });
    assert.throws(() => space.build(), message);
  }
});

test('a manifest that names a path, repeats a module or takes the name of one of the template is rejected', t => {
  const space = workspace(t);
  const [north, south] = space.modules;
  for (const [modules, message] of [
    [[{ ...north, folder: '../outside' }], /folder/],
    [[{ ...north, folder: 'NorthCompany/backend' }], /folder/],
    [[{ ...north, folder: '..' }], /folder/],
    [[{ ...north, folder: '/etc' }], /folder/],
    [[{ ...north, folder: 'Missing' }], /has no sources/],
    [[{ ...north, id: 'north-company' }], /module id/],
    [[{ ...north, id: 'E01' }], /module id/],
    [[north, { ...south, id: 'Lighthouse' }], /repeated/],
    [[north, { ...south, folder: 'NorthCompany' }], /repeated/],
    [[{ ...north, installations: [] }], /installation/],
    [[{ ...north, installations: ['Not Valid'] }], /installation/],
    [[{ ...north, id: 'Tides' }], /already in the template/],
  ]) {
    space.modules = modules;
    space.declare();
    assert.throws(() => space.build(), message, JSON.stringify(modules));
  }
});

test('a source in a layer that does not exist is rejected instead of being lost', t => {
  const space = workspace(t);
  write(space.source, { 'NorthCompany/backend/Web/Page.cs': 'class W;\n' });
  space.declare();

  assert.throws(() => space.build(), /backend\/Web\/Page\.cs/);
});

test('a link does not bring files from outside', { skip: process.platform === 'win32' }, t => {
  const space = workspace(t);
  write(space.root, { 'secret.cs': 'class Secret;\n' });
  symlinkSync(path.join(space.root, 'secret.cs'), path.join(space.source, 'NorthCompany/backend/Api/Secret.cs'));
  space.declare();

  assert.throws(() => space.build(), /link/);
});

test('the copy never goes inside a repository nor over a folder that is not a copy', t => {
  const space = workspace(t);
  for (const output of [path.join(space.backend, '.artifacts/copy'), space.frontend, path.join(space.source, 'copy'), space.root]) {
    assert.throws(() => space.build({ output }), /outside the repositories/, output);
  }
  write(space.root, { 'mine/notes.txt': 'keep' });
  assert.throws(() => space.build({ output: path.join(space.root, 'mine') }), /is not a private build/);
  assert.equal(readFileSync(path.join(space.root, 'mine/notes.txt'), 'utf8'), 'keep');
  assert.deepEqual(git(space.backend, 'status', '--porcelain'), '');
});

test('a link left inside the copy does not take a file out of it', { skip: process.platform === 'win32' }, t => {
  const space = workspace(t);
  space.build();
  const outside = path.join(space.root, 'outside');
  mkdirSync(outside);
  rmSync(path.join(space.output, 'ArquitecturaBase/src/ArquitecturaBase.Api/Modules'), { recursive: true });
  symlinkSync(outside, path.join(space.output, 'ArquitecturaBase/src/ArquitecturaBase.Api/Modules'));

  space.build();

  assert.deepEqual(readdirSync(outside), []);
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/Modules/Lighthouse/LighthouseApiRegistration.cs'));
});

test('private changes without a commit are rejected; a draft takes them and says that it is one', t => {
  const space = workspace(t);
  write(space.source, { 'NorthCompany/backend/Api/LighthouseApiRegistration.cs': 'class Draft;\n', 'NorthCompany/backend/Api/New.cs': 'class New;\n' });
  write(space.backend, { 'src/ArquitecturaBase.Api/Point.cs': 'point\n' });
  const local = commit(space.backend, 'an extension point that main does not have yet');

  assert.throws(() => space.build(), /without a commit/);
  const result = space.build({ draft: true });

  assert.equal(result.draft, true);
  assert.equal(result.revisions.backend, local);
  assert.equal(space.read('ArquitecturaBase/src/ArquitecturaBase.Api/Modules/Lighthouse/LighthouseApiRegistration.cs'), 'class Draft;\n');
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/Modules/Lighthouse/New.cs'));
  assert.ok(space.has('ArquitecturaBase/src/ArquitecturaBase.Api/Point.cs'));
});

test('writing the manual of a company does not stop the build', t => {
  const space = workspace(t);
  write(space.source, { 'NorthCompany/docs/index.mdx': 'more manual\n' });

  assert.equal(space.build().draft, false);
});

test('the record holds what is needed to repeat it, and the same sources give the same fingerprint', t => {
  const space = workspace(t);
  const base = space.declare();

  const first = space.build();
  const second = space.build();

  const saved = JSON.parse(space.read('.private-build/record.json'));
  assert.deepEqual(saved, second);
  assert.deepEqual(first.revisions, { ...base, private: git(space.source, 'rev-parse', 'HEAD') });
  assert.deepEqual(first.versions, { node: 'test' });
  assert.deepEqual(first.migrations, { count: 2, last: '20260202000000_Second' });
  assert.deepEqual(first.modules.map(module => [module.id, module.installations]), [['Harbor', ['south', 'east']], ['Lighthouse', ['north']]]);
  assert.match(first.fingerprint, /^[0-9a-f]{64}$/);
  assert.equal(second.fingerprint, first.fingerprint);

  write(space.source, { 'SouthCompany/backend/Api/HarborApiRegistration.cs': 'class H2;\n' });
  space.declare();
  assert.notEqual(space.build().fingerprint, first.fingerprint);
});

test('pinning takes both revisions of one green run of main', async t => {
  const space = workspace(t);
  const run = { path: '.github/workflows/deploy.yml', head_branch: 'main', conclusion: 'success', head_sha: 'a'.repeat(40) };
  const github = changes => ({ run: async () => ({ ...run, ...changes }), testedFrontend: async () => `${'b'.repeat(40)}\n` });

  await pin({ manifestPath: space.manifest, run: 42, github: github() });

  const saved = JSON.parse(readFileSync(space.manifest, 'utf8'));
  assert.deepEqual(saved.base, { backend: 'a'.repeat(40), frontend: 'b'.repeat(40), run: 42 });
  assert.deepEqual(saved.modules, space.modules);
  for (const changes of [{ conclusion: 'failure' }, { conclusion: null }, { head_branch: 'bot/AB-1' }, { path: '.github/workflows/other.yml' }]) {
    await assert.rejects(pin({ manifestPath: space.manifest, run: 43, github: github(changes) }), /not a green run of main/);
  }
  assert.equal(JSON.parse(readFileSync(space.manifest, 'utf8')).base.run, 42);
});
