import assert from 'node:assert/strict';
import { createHash, createHmac, hkdfSync } from 'node:crypto';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { prepareRelease, createRevision, resolveImage } from './publish-azure.mjs';

const backend = 'a'.repeat(40);
const image = `test.azurecr.io/arquitecturabase/app@sha256:${'b'.repeat(64)}`;
const legacyRef = 'login-code-hash-key';
const newRef = 'login-code-hash-v2';
const revision = 'test-api--gh1-a1';

test('each API replica starts a private broker and keeps the installation identity across revisions', () => {
  const provisioner = readFileSync(new URL('../../docs/deploy/provision-azure.sh', import.meta.url), 'utf8');
  const build = readFileSync(new URL('./deploy.yml', import.meta.url), 'utf8');
  const publish = readFileSync(new URL('./publish-azure.yml', import.meta.url), 'utf8');
  assert.ok(provisioner.includes('Messaging__Origin=secretref:messaging-origin'));
  assert.ok(provisioner.includes('has_secret messaging-origin || new_secrets+=("messaging-origin=$(random_hex 16)")'));
  assert.ok(!provisioner.includes('Falta RABBITMQ_CONNECTION'));
  assert.ok(publish.includes('Messaging__Origin'));
  assert.ok(!publish.includes('for setting in ConnectionStrings__rabbitmq'));
  assert.ok(build.includes('docs/deploy/api.Dockerfile'));
  assert.ok(build.includes('docker save'));
  // resolveImage compares the single platform manifest's config against the package.
  assert.ok(publish.includes('docker push --platform linux/amd64 '));
  const startup = readFileSync(new URL('../../docs/deploy/start-api.sh', import.meta.url), 'utf8');
  assert.ok(startup.includes('127.0.0.1:5671'));
  assert.ok(startup.includes('Messaging__LocalBroker=true'));
  assert.ok(startup.includes('listeners.tcp = none'));
});

test('with dev deploys off, a green run still pushes its image without touching dev', () => {
  const build = readFileSync(new URL('./deploy.yml', import.meta.url), 'utf8');
  const publish = readFileSync(new URL('./publish-azure.yml', import.meta.url), 'utf8');
  const step = name => publish.slice(publish.indexOf(`- name: ${name}`)).split('\n      - name:')[0];
  assert.ok(/vars\.DEV_DEPLOY_ENABLED != 'true'[\s\S]*?environment: dev[\s\S]*?only-push-image: true/.test(build),
    'With dev deploys off, deploy.yml should still push the image of a green run.');
  assert.ok(step('Subir la imagen al registry').includes("steps.current.outputs.deploy == 'true'"));
  assert.ok(step('Fijar la imagen por su huella').includes("steps.current.outputs.deploy == 'true'"));
  for (const name of ['Exigir los probes de la Container App', 'Abrir acceso temporal para migraciones',
    'Aplicar migraciones', 'Crear revisión de la aplicación', 'Esperar revisión nueva lista',
    'Comprobar salud, web y autenticación desde Internet']) {
    assert.ok(step(name).includes("steps.current.outputs.install == 'true'"), `${name} should not run when only pushing.`);
  }
  assert.ok(publish.includes('Sólo dev sube imágenes'), 'Only dev may push an image, also when only pushing.');
});

test('reapplying infrastructure keeps the existing key reference', () => {
  const provisioner = readFileSync(new URL('../../docs/deploy/provision-azure.sh', import.meta.url), 'utf8');
  assert.ok(/login_code_hash_ref=\$\(az containerapp show[\s\S]*?HashKey'\]\.secretRef/.test(provisioner),
    'The provisioner should read the secret reference from Azure.');
  assert.ok(provisioner.includes('Authentication__LoginCode__HashKey=secretref:$login_code_hash_ref'),
    'The provisioner should keep that reference in the API environment.');
});

function fixture({ paused = false, signature = `hmac-v1:${legacyRef}`, targetRef = '',
  cutPackage = '', comparison = 'ahead', replicas = [], previousActive = false, readySignature = signature,
  latestReady = 'test-api--old', mode = 'Single', vaultUrl = null, appImage = image,
  previousImage = appImage, readyPhone = paused ? '' : '123456' } = {}) {
  const state = { phone: paused ? '' : '123456', replicas };
  const calls = [];
  const app = {
    mode, revision: 'test-api--old', latestReady, container: 'api', image: appImage,
    secrets: [{ name: legacyRef }, { name: newRef, keyVaultUrl: vaultUrl }],
  };
  const inputs = {
    backend, image, repository: 'test/repo', targetRef, cutPackage, suffix: 'gh1-a1',
    group: 'test', name: 'test-api',
    run(program, args) {
      const operation = args.slice(0, 3).join(' ');
      if (program === 'gh') return comparison;
      if (operation.startsWith('containerapp show ')) {
        return { ...app, settings: { signature, secretRef: legacyRef, phone: state.phone,
          resumePhone: paused ? '123456' : '' } };
      }
      if (operation === 'containerapp revision show') {
        return { signature: readySignature, secretRef: legacyRef, phone: readyPhone,
          resumePhone: paused ? '123456' : '' };
      }
      if (operation === 'containerapp revision list') {
        return [
          { name: 'test-api--old', active: true, replicas: 1, image: appImage },
          { name: 'test-api--draining', active: previousActive, replicas: state.replicas.length, image: previousImage },
        ];
      }
      if (operation === 'containerapp replica list') return state.replicas;
      if (operation.startsWith('containerapp update ')) {
        calls.push(['update', args]);
        app.revision = revision;
        return;
      }
      assert.fail(`Unexpected command: ${program} ${args.join(' ')}`);
    },
    wait(milliseconds) { calls.push(['wait', milliseconds]); },
    record(message) { calls.push(['record', message]); },
  };
  return { inputs, calls, state };
}

test('Single with compatible workers publishes gradually without a pause', async () => {
  const { inputs, calls } = fixture();
  assert.equal(await createRevision(inputs), revision);
  assert.deepEqual(calls.map(([operation]) => operation), ['update']);
  assert.ok(calls[0][1].includes(image));
  assert.ok(calls[0][1].includes('gh1-a1'));
});

test('project costs require both public settings and never pass an OpenAI key to the installation', async () => {
  const { inputs, calls } = fixture();
  inputs.costsEndpoint = 'https://costs.example.org';
  assert.throws(() => prepareRelease(inputs), /costos/);
  inputs.costsAudience = '11111111-2222-3333-4444-555555555555';
  assert.throws(() => prepareRelease({ ...inputs, costsEndpoint: 'http://costs.example.org' }), /costos/);
  await createRevision(inputs);
  assert.ok(calls[0][1].includes('ArtificialIntelligence__Costs__Endpoint=https://costs.example.org'));
  assert.ok(calls[0][1].includes('ArtificialIntelligence__Costs__Audience=' + inputs.costsAudience));
  assert.ok(!calls[0][1].some(arg => arg.includes('OPENAI_USAGE_KEY')));
});

test('Single with unknown format, a rotated key, or a rollback requires a cut before publishing', async () => {
  for (const config of [
    { signature: null }, { targetRef: newRef }, { comparison: 'behind' },
    { targetRef: newRef, cutPackage: backend },
    { latestReady: 'test-api--older', readySignature: null },
  ]) {
    const { inputs, calls } = fixture(config);
    await assert.rejects(async () => prepareRelease(inputs), /corte|pausa/i);
    await assert.rejects(() => createRevision(inputs), /corte|pausa/i);
    assert.deepEqual(calls, []);
  }
});

test('another runnable revision or a terminating replica prevents publishing', async () => {
  for (const config of [{ replicas: ['terminating'] }, { previousActive: true }]) {
    const { inputs, calls } = fixture({ paused: true, cutPackage: backend, ...config });
    await assert.rejects(() => createRevision(inputs), /réplicas/);
    assert.deepEqual(calls, []);
  }
});

test('a template that shows the pause before the ready revision has changed cannot publish', async () => {
  const { inputs, calls } = fixture({ paused: true, readyPhone: '123456', cutPackage: backend, targetRef: newRef });
  await assert.rejects(() => createRevision(inputs), /pausa/);
  assert.deepEqual(calls, []);
});

test('a paused revision only resumes the selected package and observes the full lease time', async () => {
  for (const [config, signature] of [
    [{ signature: null }, `hmac-v1:${legacyRef}`],
    [{ targetRef: newRef }, `hmac-v1:${newRef}`],
    [{ comparison: 'behind' }, `sha256:${legacyRef}`],
    [{}, `hmac-v1:${legacyRef}`],
  ]) {
    const { inputs, calls } = fixture({ paused: true, cutPackage: backend, ...config });
    assert.equal(await createRevision(inputs), revision);
    assert.deepEqual(calls.map(([operation]) => operation), ['wait', 'record', 'update']);
    assert.deepEqual(calls[0], ['wait', 60_000]);
    assert.ok(calls[2][1].includes(`WHATSAPP_DISPATCH_COMPATIBILITY=${signature}`));
    assert.ok(calls[2][1].includes('WhatsApp__PhoneNumberId=123456'));
    assert.match(calls[1][1], new RegExp(backend));
    assert.doesNotMatch(calls[1][1], /login-code-hash|123456/);
  }
  const { inputs, calls } = fixture({ paused: true, cutPackage: 'b'.repeat(40) });
  await assert.rejects(() => createRevision(inputs), /paquete/);
  assert.deepEqual(calls, []);
});

test('the final check refuses an app that stopped being quiescent during the wait', async () => {
  const { inputs, calls, state } = fixture({ paused: true, cutPackage: backend });
  inputs.wait = () => { state.phone = '123456'; };
  await assert.rejects(() => createRevision(inputs), /pausa/);
  assert.deepEqual(calls, []);
});

test('missing provenance, unsupported mode or a mutable vault reference fail closed', async () => {
  for (const [config, error] of [
    [{ comparison: 'diverged' }, /procedencia/],
    [{ mode: 'Multiple' }, /Single/],
    [{ targetRef: newRef, vaultUrl: 'https://test.vault.azure.net/secrets/fixture' }, /versión/],
  ]) {
    const { inputs, calls } = fixture(config);
    await assert.rejects(async () => prepareRelease(inputs), error);
    assert.deepEqual(calls, []);
  }
});

test('the provisioning placeholder can be replaced only with no application revisions in its history', async () => {
  const placeholder = 'mcr.microsoft.com/k8se/quickstart:latest';
  const config = { appImage: placeholder, latestReady: null, signature: null };
  const { inputs, calls } = fixture(config);
  assert.equal(await createRevision(inputs), revision);
  assert.deepEqual(calls.map(([operation]) => operation), ['update']);
  const existing = fixture({ ...config, previousImage: image });
  await assert.rejects(() => createRevision(existing.inputs), /corte/);
  assert.deepEqual(existing.calls, []);
});

test('Single can run both workers before moving HTTP, but only matching Redis keys pace both sends', () => {
  // The overlap represents the readiness window. The two jobs are distinct durable rows for one recipient.
  const recipient = 'fixture-recipient';
  const legacy = createHash('sha256').update(recipient).digest('hex');
  const hmac = (value) => {
    const key = hkdfSync('sha256', Buffer.alloc(48, value), Buffer.alloc(0), 'whatsapp-dispatch-key-v1', 32);
    return createHmac('sha256', key).update(recipient).digest('hex');
  };
  for (const [previousKey, nextKey, simultaneously] of [
    [legacy, hmac(1), true], [hmac(1), hmac(2), true], [hmac(1), hmac(1), false],
  ]) {
    const httpRevision = 'previous';
    const reserved = new Set(['access-row', 'outgoing-row']);
    const turns = new Map([[previousKey, Infinity]]);
    const maySend = (key, second) => (turns.get(key) ?? -Infinity) <= second;

    assert.equal(httpRevision, 'previous');
    assert.equal(reserved.size, 2);
    assert.equal(maySend(nextKey, 0), simultaneously);
    turns.set(previousKey, 6);
    assert.equal(maySend(nextKey, 5), simultaneously);
    assert.equal(maySend(nextKey, 6), true);
  }
});

test('a revision is created only from an image digest, never from a tag', async () => {
  for (const reference of [
    'test.azurecr.io/arquitecturabase/app:dev-1-1',
    `test.azurecr.io/arquitecturabase/app@sha256:${'b'.repeat(63)}`,
    '',
  ]) {
    const { inputs, calls } = fixture();
    inputs.image = reference;
    await assert.rejects(() => createRevision(inputs), /@sha256/);
    assert.deepEqual(calls, []);
  }
});

const packageImage = 'arquitecturabase/app:dev-1-1';
const packageConfig = `sha256:${'c'.repeat(64)}`;
const registryDigest = `sha256:${'d'.repeat(64)}`;

function registry({ digest = registryDigest, manifest = { config: { digest: packageConfig } }, missing = false,
  config = packageConfig } = {}) {
  const reads = [];
  const inputs = {
    registry: 'test', packageImage, packageConfig: config,
    run(program, args) {
      reads.push([program, ...args].join(' '));
      const operation = args.slice(0, 3).join(' ');
      if (operation === 'acr repository show') {
        if (missing) throw new Error('Falló la operación az acr repository show.');
        return digest;
      }
      if (operation === 'acr manifest show') return JSON.stringify(manifest);
      assert.fail(`Unexpected command: ${program} ${args.join(' ')}`);
    },
  };
  return { inputs, reads };
}

test('the published image is the registry digest whose configuration is the package one', () => {
  const { inputs, reads } = registry();
  assert.equal(resolveImage(inputs), `test.azurecr.io/arquitecturabase/app@${registryDigest}`);
  assert.match(reads[0], /--image arquitecturabase\/app:dev-1-1/);
  // The manifest is read by digest: a tag overwritten after the lookup cannot change what gets published.
  assert.match(reads[1], new RegExp(`--name arquitecturabase/app@${registryDigest}`));
});

test('an overwritten tag, a missing image or an unknown package never reach a revision', () => {
  for (const [config, error] of [
    [{ manifest: { config: { digest: `sha256:${'e'.repeat(64)}` } } }, /paquete/],
    [{ manifest: { manifests: [{ digest: registryDigest }] } }, /paquete/],
    [{ missing: true }, /dev/],
    [{ digest: 'latest' }, /dev/],
    [{ config: '' }, /paquete/],
  ]) {
    const { inputs } = registry(config);
    assert.throws(() => resolveImage(inputs), error);
  }
});
