import { execFileSync } from 'node:child_process';
import { appendFileSync, readFileSync } from 'node:fs';
import { setTimeout } from 'node:timers/promises';
import { pathToFileURL } from 'node:url';

const hmacCommit = '06caaba4825d9a1560827e9e1ed717e1c8aa7fbd';
const hashKey = 'Authentication__LoginCode__HashKey';
const compatibility = 'WHATSAPP_DISPATCH_COMPATIBILITY';
const phoneNumber = 'WhatsApp__PhoneNumberId';
const resumePhoneNumber = 'WHATSAPP_DISPATCH_RESUME_PHONE_NUMBER_ID';
const revisionFields = `signature:env[?name=='${compatibility}'].value | [0],` +
  `secretRef:env[?name=='${hashKey}'].secretRef | [0],phone:env[?name=='${phoneNumber}'].value | [0],` +
  `phoneRef:env[?name=='${phoneNumber}'].secretRef | [0],` +
  `resumePhone:env[?name=='${resumePhoneNumber}'].value | [0]`;
const template = 'properties.template.containers[0]';
const appQuery = '{mode:properties.configuration.activeRevisionsMode, revision:properties.latestRevisionName,' +
  `latestReady:properties.latestReadyRevisionName, container:${template}.name, image:${template}.image,` +
  `secrets:properties.configuration.secrets[].{name:name,keyVaultUrl:keyVaultUrl}, settings:${template}.{ ${revisionFields} }}`;
const revisionQuery = `${template}.{ ${revisionFields} }`;
const placeholderImage = 'mcr.microsoft.com/k8se/quickstart:latest';
const inactiveTurnWaitMs = 60_000;
const digestPattern = /^sha256:[a-f0-9]{64}$/;
const pinnedImagePattern = /^[a-z0-9][a-z0-9.-]*\.azurecr\.io\/[a-z0-9][a-z0-9._/-]*@sha256:[a-f0-9]{64}$/;

function az(inputs, command, ...args) {
  return inputs.run('az', ['containerapp', ...command.split(' '), '--resource-group', inputs.group,
    '--name', inputs.name, ...args]);
}

function readApp(inputs) {
  const { settings, ...app } = az(inputs, 'show', '--query', appQuery, '--output', 'json');
  if (app.mode !== 'Single') throw new Error('La Container App debe usar revisiones Single.');
  return { ...app, ...settings };
}

function targetFormat(inputs) {
  if (!/^[a-f0-9]{40}$/.test(inputs.backend)) throw new Error('El paquete carece de un commit de backend válido.');
  const comparison = inputs.run('gh', ['api', `repos/${inputs.repository}/compare/${hmacCommit}...${inputs.backend}?per_page=1`,
    '--jq', '.status']);
  if (comparison === 'behind') return 'sha256';
  if (comparison === 'ahead' || comparison === 'identical') return 'hmac-v1';
  throw new Error('No se pudo determinar la procedencia del formato de turno del paquete.');
}

function resolveSecretRef(inputs, app) {
  const secretRef = inputs.targetRef || app.secretRef;
  const secret = app.secrets?.find(({ name }) => name === secretRef);
  if (!secret || !/^[a-z][a-z0-9-]{0,30}$/.test(secretRef)) {
    throw new Error('Configurá una referencia válida a un secreto de clave de códigos en la Container App.');
  }
  if (secret.keyVaultUrl && !/^https:\/\/[^/]+\/secrets\/[^/]+\/[a-f0-9]{32}$/i.test(secret.keyVaultUrl)) {
    throw new Error('La referencia de Key Vault debe fijar la versión del secreto.');
  }
  return secretRef;
}

function readReadyRevision(inputs, app) {
  if (!app.latestReady) return null;
  return az(inputs, 'revision show', '--revision', app.latestReady, '--query', revisionQuery, '--output', 'json');
}

function assertPaused(inputs, app, ready) {
  if (!ready || app.revision !== app.latestReady || app.phone !== '' || ready.phone !== '' ||
    app.phoneRef || ready.phoneRef || app.resumePhone !== ready.resumePhone) {
    throw new Error('El corte requiere una revisión de pausa lista y sin número de WhatsApp.');
  }
  if (app.resumePhone && !/^\d+$/.test(app.resumePhone)) {
    throw new Error('El identificador de número para reanudar WhatsApp no es válido.');
  }
  const revisions = readRevisions(inputs);
  if (!revisions.some(revision => revision.name === app.revision && revision.active === true)) {
    throw new Error('Azure no confirmó la revisión de pausa activa.');
  }
  for (const revision of revisions.filter(revision => revision.name !== app.revision)) {
    if (revision.active !== false || revision.replicas > 0) {
      throw new Error('Todavía hay revisiones activas o réplicas de WhatsApp.');
    }
    // Azure puede omitir el conteo de una revisión inactiva. Confirmá ese caso en el inventario de réplicas.
    if (revision.replicas !== 0) {
      const replicas = az(inputs, 'replica list', '--revision', revision.name, '--output', 'json');
      if (!Array.isArray(replicas) || replicas.length !== 0) throw new Error('Todavía hay réplicas de WhatsApp.');
    }
  }
}

function readRevisions(inputs) {
  return az(inputs, 'revision list', '--all', '--query',
    `[].{name:name,active:properties.active,replicas:properties.replicas,image:${template}.image}`, '--output', 'json');
}

function isFirstPublish(inputs, app) {
  if (app.image !== placeholderImage) return false;
  const revisions = readRevisions(inputs);
  return revisions.some(revision => revision.name === app.revision) &&
    revisions.every(revision => revision.image === placeholderImage);
}

// Sólo dev sube imágenes al registry compartido (AB-369). Cada instalación publica la huella que la imagen tiene ahí,
// y sólo si su configuración es la del paquete: una etiqueta pisada después no cambia lo que corre una instalación.
export function resolveImage(inputs) {
  const separator = inputs.packageImage?.lastIndexOf(':') ?? -1;
  if (!digestPattern.test(inputs.packageConfig ?? '') || separator < 1) {
    throw new Error('No se pudo leer la imagen del paquete.');
  }
  const repository = inputs.packageImage.slice(0, separator);
  let digest = '';
  try {
    digest = inputs.run('az', ['acr', 'repository', 'show', '--name', inputs.registry, '--image', inputs.packageImage,
      '--query', 'digest', '--output', 'tsv']);
  } catch {
    // Sin la imagen en el registry, el mensaje de abajo dice qué falta.
  }
  if (!digestPattern.test(digest)) {
    throw new Error('La imagen del paquete no está en el registry: la sube sólo la publicación en dev.');
  }
  const manifest = JSON.parse(inputs.run('az', ['acr', 'manifest', 'show', '--registry', inputs.registry,
    '--name', `${repository}@${digest}`, '--raw']));
  if (manifest.config?.digest !== inputs.packageConfig) {
    throw new Error('La imagen del registry no es la del paquete: no se publica.');
  }
  return `${inputs.registry}.azurecr.io/${repository}@${digest}`;
}

export function prepareRelease(inputs) {
  if ((inputs.costsEndpoint || inputs.costsAudience) &&
      (!/^https:\/\/[a-z0-9.-]+$/i.test(inputs.costsEndpoint) ||
       !/^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(inputs.costsAudience))) {
    throw new Error('Revisá el origen HTTPS y el identificador de aplicación del servicio de costos.');
  }
  const format = targetFormat(inputs);
  const app = readApp(inputs);
  const secretRef = resolveSecretRef(inputs, app);
  const signature = `${format}:${secretRef}`;
  const ready = readReadyRevision(inputs, app);
  const compatible = ready && !app.resumePhone && app.signature === signature &&
    ready.signature === signature && ready.secretRef === secretRef && app.secretRef === secretRef;
  const cut = !compatible && !isFirstPublish(inputs, app);
  if (cut) {
    if (inputs.cutPackage !== inputs.backend) {
      throw new Error('El cambio de turno requiere un corte autorizado para el commit de este paquete.');
    }
    assertPaused(inputs, app, ready);
  }
  return { app, secretRef, signature, cut };
}

export async function createRevision(inputs) {
  if (!pinnedImagePattern.test(inputs.image ?? '')) {
    throw new Error('La revisión se crea con la imagen fijada por su huella (@sha256:), nunca por etiqueta.');
  }
  const { app, secretRef, signature, cut } = prepareRelease(inputs);
  if (cut) {
    await inputs.wait(inactiveTurnWaitMs);
    const current = readApp(inputs);
    assertPaused(inputs, current, readReadyRevision(inputs, current));
    if (current.revision !== app.revision || current.resumePhone !== app.resumePhone ||
      resolveSecretRef(inputs, current) !== secretRef) {
      throw new Error('Cambió la configuración del corte durante la espera.');
    }
    inputs.record(`- Corte de WhatsApp: ${app.revision} lista, revisiones anteriores inactivas y sin réplicas, ` +
      `60 s de espera y comprobación final. Backend: ${inputs.backend}.`);
  }

  const env = [
    `${compatibility}=${signature}`,
    `${hashKey}=secretref:${secretRef}`,
  ];
  if (inputs.costsEndpoint) env.push(
    `ArtificialIntelligence__Costs__Endpoint=${inputs.costsEndpoint}`,
    `ArtificialIntelligence__Costs__Audience=${inputs.costsAudience}`,
  );
  if (app.resumePhone) env.push(`${phoneNumber}=${app.resumePhone}`, `${resumePhoneNumber}=`);
  az(inputs, 'update', '--container-name', app.container, '--image', inputs.image,
    '--revision-suffix', inputs.suffix, '--set-env-vars', ...env, '--output', 'none');
  const expected = `${inputs.name}--${inputs.suffix}`;
  if (readApp(inputs).revision !== expected) throw new Error('Azure no confirmó la revisión solicitada.');
  return expected;
}

function run(program, args) {
  try {
    const result = execFileSync(program, args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    return args.includes('json') ? JSON.parse(result) : result;
  } catch {
    // Azure CLI puede incluir parámetros de la orden ante un error. Publicá sólo la operación.
    const operation = program === 'az' ? args.slice(0, 3).filter(arg => !arg.startsWith('-')).join(' ') : 'api compare';
    throw new Error(`Falló la operación ${program} ${operation}.`);
  }
}

async function main() {
  const { backend, image } = JSON.parse(readFileSync('package/manifest.json', 'utf8'));
  if (process.argv[2] === 'image') {
    const target = resolveImage({ registry: process.env.AZURE_REGISTRY, packageImage: image,
      packageConfig: process.env.PACKAGE_CONFIG, run });
    appendFileSync(process.env.GITHUB_OUTPUT, `target=${target}\n`);
    return;
  }
  const inputs = {
    backend, image: process.env.IMAGE, repository: process.env.GITHUB_REPOSITORY,
    targetRef: process.env.AZURE_LOGIN_CODE_HASH_KEY_SECRET_REF, cutPackage: process.env.AZURE_WHATSAPP_CUT_PACKAGE,
    group: process.env.AZURE_RESOURCE_GROUP, name: process.env.AZURE_CONTAINER_APP,
    costsEndpoint: process.env.AI_COSTS_ENDPOINT, costsAudience: process.env.AI_COSTS_AUDIENCE,
    suffix: `gh${process.env.GITHUB_RUN_ID}-a${process.env.GITHUB_RUN_ATTEMPT}`,
    run, wait: setTimeout, record: message => appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${message}\n`),
  };
  if (process.argv[2] === 'check') {
    prepareRelease(inputs);
  } else {
    const revision = await createRevision(inputs);
    appendFileSync(process.env.GITHUB_OUTPUT, `name=${revision}\n`);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch(error => {
    process.stderr.write(`::error::${error.message}\n`);
    process.exitCode = 1;
  });
}
