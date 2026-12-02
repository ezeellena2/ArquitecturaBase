// Los pasos del bot de desarrollo (ADR 0035, docs/decisions/0035-bot-de-desarrollo-en-github-actions.md). Cada uno recibe lo que usa
// para que los tests lo prueben con dobles. `plan`, `workSubtask` y `finalReview` corren con agentes: en la corrida real
// reciben un Jira que anota (lib/journal.mjs) y nada de GitHub. Los textos para el equipo, en español.

import { BOT_ACCOUNT, ISSUE_TYPES, LABELS, LIMITS, OWNER, PROJECT, REPOS, STATUS, SUITE_TITLE, WORKFLOWS, branchFor, statusClause } from '../config.mjs';
import { prompt } from './prompts.mjs';
import { SCHEMAS } from './schemas.mjs';
import { bullets, lastPart, redact, truncate, validTicket } from './text.mjs';

const MAIN_TICKETS = `project = ${PROJECT} AND labels = "${LABELS.bot}" AND issuetype not in subTaskIssueTypes()`;

// Freno 1: el planificador lee y propone; la persona aprueba pasando el ticket a «En curso».
export async function plan(ticket, deps) {
  const { jira, agent, dirs, log } = deps;
  validTicket(ticket);
  const issue = await jira.issue(ticket);
  if (issue.project !== PROJECT || issue.parent) return skip(log, `${ticket} no es un ticket principal de ${PROJECT}.`);
  if (issue.status !== STATUS.toPlan) return skip(log, `${ticket} está en «${issue.status}», no en «${STATUS.toPlan}».`);
  if (issue.assignee !== BOT_ACCOUNT.id) return skip(log, notAssigned(ticket));

  await jira.labels(ticket, { add: [LABELS.bot], remove: [LABELS.stuck, LABELS.question, LABELS.inDev] });
  const existing = await Promise.all(issue.subtasks.map((key) => jira.issue(key)));
  log(`Planificador: ${ticket}`);
  const result = await agent.run({
    role: 'planner',
    cwd: dirs.back,
    extraDir: dirs.front,
    schema: SCHEMAS.planner,
    prompt: prompt('planner', {
      ticket,
      titulo: issue.summary,
      descripcion: truncate(issue.description || '(sin descripción)', 15000),
      comentarios: commentsText(issue),
      subtareas: existing.length ? bullets(existing.map((subtask) => `${subtask.key} «${subtask.summary}» (${subtask.status})`)) : '- (ninguna)',
    }),
  });
  const spent = addCost({}, 'planner', result.cost);
  if (!result.ok) return backToTodo(ticket, jira, spent, `El planificador no terminó: ${result.error}`);

  const output = result.output;
  if (output.estado !== 'plan') return backToTodo(ticket, jira, spent, output.explicacion);
  if (!output.subtareas.length || output.subtareas.length > LIMITS.subtasks) {
    return backToTodo(ticket, jira, spent, `El plan tiene ${output.subtareas.length} subtareas y el tope es ${LIMITS.subtasks}: conviene partir el ticket en varios.`);
  }

  // Un plan nuevo reemplaza lo que el anterior dejó sin hacer; lo terminado queda.
  for (const old of existing.filter((subtask) => subtask.labels.includes(LABELS.bot) && subtask.status !== STATUS.done)) {
    await jira.labels(old.key, { add: [LABELS.discarded] });
    await jira.comment(old.key, 'Descartada: el plan nuevo la reemplaza.');
    await jira.moveTo(old.key, STATUS.done);
  }
  const keys = [];
  for (const subtask of output.subtareas) {
    keys.push(await jira.create({
      parent: ticket,
      type: ISSUE_TYPES.subtask,
      summary: subtask.titulo,
      description: `${subtask.descripcion}\n\nCriterios:\n${bullets(subtask.criterios)}`,
      labels: [LABELS.bot, subtask.repo, ...(subtask.riesgo ? [LABELS.risk] : [])],
    }));
  }
  await jira.updateState(ticket, {
    set: {
      title: redact(output.titulo_publico),
      summary: redact(output.resumen_publico),
      plan: truncate(output.plan, 8000),
      subtasks: keys,
      programming: false,
      halted: false,
      queued: false,
      prs: [],
      suite: null,
      finalReview: null,
    },
    addCosts: spent,
  });
  await jira.comment(ticket, [
    'Plan del bot para aprobar (freno 1).',
    output.plan,
    `Subtareas, en orden:\n${bullets(output.subtareas.map((subtask, index) => `${keys[index]} [${subtask.repo}] ${subtask.titulo}${subtask.riesgo ? ' (con riesgo)' : ''}`))}`,
    `Para aprobarlo, pasá el ticket a «${STATUS.inProgress}» y el bot empieza a programar. Para cambiarlo, comentá qué cambiar y devolvelo a «${STATUS.toPlan}».`,
  ].join('\n\n'));
  await jira.moveTo(ticket, STATUS.planReview);
  log(`Plan listo: ${keys.length} subtareas. ${ticket} queda en «${STATUS.planReview}».`);
  return { planned: keys };
}

// Qué toca en la próxima corrida de «Bot · Programar»: una subtarea, la revisión final, abrir los PR o nada. Un ticket
// frenado lo retoma una persona (Jira o Actions), nunca una corrida que disparó el mismo bot.
export async function choose(ticket, deps) {
  const { jira, dispatcher, byBot = false } = deps;
  validTicket(ticket);
  const issue = await jira.issue(ticket);
  if (issue.project !== PROJECT || issue.parent) return none(`${ticket} no es un ticket principal de ${PROJECT}.`);
  if (issue.status !== STATUS.inProgress) return none(`${ticket} está en «${issue.status}», no en «${STATUS.inProgress}».`);
  if (issue.assignee !== BOT_ACCOUNT.id) return takenBack(ticket, deps);
  const state = await jira.state(ticket);
  if (!state?.subtasks?.length) return none(`${ticket} no tiene un plan del bot.`);
  if (state.halted && byBot) return none(`${ticket} está frenado: lo retoma una persona, desde Actions.`);

  // Un ticket programándose por vez: dos ramas abiertas a la vez chocan en migraciones y archivos compartidos.
  if (!state.programming || state.halted) {
    const active = await findTicket(ticket, jira, (other) => other.programming && !other.halted);
    if (active) {
      await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket: active });
      if (!state.queued || state.programming || state.halted) {
        await jira.comment(ticket, `En cola: el bot termina primero ${active} y después sigue con este.`);
        await jira.updateState(ticket, { set: { queued: true, programming: false, halted: false } });
      }
      return { ...none(`${ticket} espera a ${active}.`), waiting: true };
    }
  }

  // La revisión final frena el ticket entero, no una subtarea.
  const stopped = [LABELS.stuck, LABELS.question].find((label) => issue.labels.includes(label));
  if (stopped) {
    if (!state.halted) await jira.updateState(ticket, { set: { halted: true } });
    return none(`${ticket} está frenado (${stopped}).`);
  }

  for (const key of state.subtasks) {
    const subtask = await jira.issue(key);
    if (subtask.labels.includes(LABELS.discarded)) continue;
    const stop = [LABELS.stuck, LABELS.question].find((label) => subtask.labels.includes(label));
    if (stop) {
      if (!state.halted) await jira.updateState(ticket, { set: { halted: true } });
      return none(`${key} está frenada (${stop}).`);
    }
    if (subtask.status !== STATUS.done) {
      if (!state.programming || state.halted || state.queued) await jira.updateState(ticket, { set: { programming: true, halted: false, queued: false } });
      return { action: 'subtask', subtask: key, repo: repoOf(subtask) };
    }
  }
  // Con más de una subtarea, una revisión final mira el cambio entero antes de abrir los PR (BD11). Si agotó sus vueltas
  // o dejó una consulta y una persona retomó el ticket, se abren igual.
  const review = state.finalReview ?? {};
  if (!review.ok && !review.exhausted && !review.question && (await reviewableSubtasks(issue, jira)).length > 1) {
    if (!state.programming || state.halted || state.queued) await jira.updateState(ticket, { set: { programming: true, halted: false, queued: false } });
    return { action: 'review' };
  }
  return { action: 'close' };
}

// Una subtarea entera: programar, revisar, hasta dos vueltas de arreglo y verificar (BD2, BD6). Los commits quedan en la
// copia; los empuja el paso de entrega, que no corre agentes.
export async function workSubtask(ticket, subtaskKey, deps) {
  const { jira, git, agent, dispatcher, dirs, log } = deps;
  validTicket(ticket);
  validTicket(subtaskKey);
  const parent = await jira.issue(ticket);
  const subtask = await jira.issue(subtaskKey);
  if (subtask.parent !== ticket) throw new Error(`${subtaskKey} is not a subtask of ${ticket}.`);

  const state = (await jira.state(ticket)) ?? {};
  const spent = {};
  const repo = subtask.labels.includes(LABELS.front) ? 'front' : 'back';
  const cwd = dirs[repo];
  const extraDir = dirs[repo === 'front' ? 'back' : 'front'];
  const branch = branchFor(ticket);
  const run = async (role, data) => {
    const result = await agent.run({ role, cwd, extraDir, schema: SCHEMAS[role], prompt: prompt(role, data) });
    addCost(spent, role, result.cost);
    return result;
  };
  // Revisor y verificador no escriben: lo que dejen se descarta.
  const readOnly = async (role, data) => {
    const before = git.head(cwd);
    try {
      return await run(role, data);
    } finally {
      git.discard(cwd, before);
    }
  };
  const halt = (reason, label = LABELS.stuck) => haltSubtask({ ticket, subtask: subtaskKey, reason, label, spent, jira, log });
  const protectedChange = (base) => {
    const touched = git.protectedFiles(cwd, base);
    return touched.length ? `La subtarea cambió archivos que gobiernan al bot o a los agentes (${touched.join(', ')}): eso lo decide una persona.` : null;
  };

  try {
    git.prepareBranch(cwd, REPOS[repo], branch);
  } catch (error) {
    return halt(`No pude preparar la rama ${branch}: ${error.message}`);
  }
  const base = git.head(cwd);
  const data = {
    ticket,
    subtarea: subtaskKey,
    titulo: subtask.summary,
    descripcion: truncate(subtask.description || '(sin descripción)', 15000),
    repo: REPOS[repo],
    rama: branch,
    base,
    plan: truncate(state.plan ?? state.summary ?? '', 8000),
    // Al retomar después de un freno, ahí están los errores de la revisión que frenó y lo que contestó una persona: sin
    // ellos, el programador no los arreglaba y el revisor volvía a encontrar el mismo choque.
    comentarios: commentsText(subtask),
  };

  await jira.moveTo(subtaskKey, STATUS.inProgress);
  log(`Programador: ${subtaskKey}`);
  const programmed = await run('programmer', data);
  if (!programmed.ok || !programmed.output.hecho) {
    git.commitPending(cwd, `wip(bot): lo que dejó el programador en ${subtaskKey}`);
    return halt(`El programador no terminó: ${programmed.ok ? programmed.output.motivo : programmed.error}`);
  }
  git.commitPending(cwd, `chore(bot): cambios sin commitear de ${subtaskKey}`);
  const guarded = protectedChange(base);
  if (guarded) return halt(guarded, LABELS.question);
  await jira.comment(subtaskKey, [
    `Programador: listo (${programmed.turns} turnos).`,
    programmed.output.resumen,
    `Commits:\n${bullets(git.log(cwd, base))}`,
    `Tests:\n${bullets(programmed.output.tests)}`,
  ].join('\n\n'));

  await jira.moveTo(subtaskKey, STATUS.inReview);
  const deep = subtask.labels.includes(LABELS.risk);
  const level = deep ? 'a fondo' : 'liviano';
  log(`Revisor (${level}): ${subtaskKey}`);
  const reviewed = await readOnly('reviewer', { ...data, nivel: level });
  if (!reviewed.ok) return halt(`El revisor no terminó: ${reviewed.error}`);
  const { errores, sugerencias, choques } = reviewed.output;
  await jira.comment(subtaskKey, [
    `Revisor (${level}): ${count(errores.length, 'error', 'errores', 'sin errores')}${sugerencias.length ? ` y ${count(sugerencias.length, 'sugerencia', 'sugerencias')}` : ''}.`,
    ...(errores.length ? [`Errores:\n${bullets(errores.map(formatError))}`] : []),
    ...(sugerencias.length ? [`Sugerencias, sin arreglo:\n${bullets(sugerencias)}`] : []),
  ].join('\n\n'));
  if (choques.length) {
    return halt([
      'El revisor encontró algo que choca con una decisión ya tomada:',
      bullets(choques.map((clash) => `${clash.decision}: ${clash.explicacion}`)),
      'No lo arreglo: lo decide una persona. Contestá acá qué hacer.',
    ].join('\n\n'), LABELS.question);
  }

  let pending = errores.map(formatError);
  let rounds = 0;
  for (;;) {
    if (pending.length) {
      if (rounds === LIMITS.fixRounds) return halt(`Agoté las ${LIMITS.fixRounds} vueltas de arreglo. Lo que sigue fallando:\n${bullets(pending)}`);
      rounds += 1;
      log(`Arreglador, vuelta ${rounds}: ${subtaskKey}`);
      const fixed = await run('fixer', { ...data, vuelta: rounds, pendientes: bullets(pending) });
      git.commitPending(cwd, `fix(bot): arreglos de la vuelta ${rounds} de ${subtaskKey}`);
      if (!fixed.ok || !fixed.output.hecho) return halt(`El arreglador no terminó: ${fixed.ok ? fixed.output.motivo : fixed.error}`);
      const fixedGuard = protectedChange(base);
      if (fixedGuard) return halt(fixedGuard, LABELS.question);
      await jira.comment(subtaskKey, `Arreglador, vuelta ${rounds}: ${fixed.output.resumen}\n\nCorregido:\n${bullets(fixed.output.corregidos)}`);
    }

    log(`Verificador: ${subtaskKey}`);
    const verified = await readOnly('verifier', data);
    if (!verified.ok) return halt(`El verificador no terminó: ${verified.error}`);
    const { ok, corrido, fallas, ajenas } = verified.output;
    await jira.comment(subtaskKey, [
      `Verificador: ${ok ? 'todo en verde' : 'falló'}.`,
      `Corrió:\n${bullets(corrido)}`,
      ...(fallas.length ? [`Falló:\n${bullets(fallas.map((failure) => failure.prueba))}`] : []),
    ].join('\n\n'));
    if (ajenas.length) {
      const bug = await jira.create({
        type: ISSUE_TYPES.bug,
        summary: `Falla también en main: ${ajenas[0].prueba}`,
        description: `La encontró el verificador del bot en ${subtaskKey}, y falla igual en main:\n\n${bullets(ajenas.map((foreign) => `${foreign.prueba}: ${foreign.evidencia}`))}`,
        labels: [LABELS.bot],
      });
      return halt(`La falla no es de esta subtarea: también pasa en main. La cargué en ${bug}.`);
    }
    if (ok) break;
    pending = fallas.length ? fallas.map((failure) => `${failure.prueba}: ${truncate(failure.salida, 1500)}`) : ['El verificador no dio verde y no dijo qué falló.'];
  }

  await jira.moveTo(subtaskKey, STATUS.done);
  if (parent.labels.includes(LABELS.pilot)) {
    await jira.updateState(ticket, { set: { halted: true }, addCosts: spent });
    await jira.comment(ticket, `Piloto: frené después de ${subtaskKey}, como estaba previsto. Para seguir, corré «Bot · Programar» con ${ticket} desde Actions.`);
    log(`${subtaskKey} terminada. Piloto: el bot espera.`);
    return { done: subtaskKey, paused: true };
  }
  await jira.updateState(ticket, { addCosts: spent });
  await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket });
  log(`${subtaskKey} terminada. Sigue el próximo paso de ${ticket}.`);
  return { done: subtaskKey };
}

// Con más de una subtarea, antes de abrir los PR: el cambio entero del ticket, back y front juntos (BD11). Lo que
// encuentra va a una subtarea de arreglo por repo, que sigue el camino de siempre, y después corre de nuevo, hasta dos
// vueltas. No escribe: lo que deje se descarta en los dos repos.
export async function finalReview(ticket, deps) {
  const { jira, git, agent, dispatcher, dirs, log } = deps;
  validTicket(ticket);
  const parent = await jira.issue(ticket);
  if (parent.project !== PROJECT || parent.parent) throw new Error(`${ticket} is not a main ticket of ${PROJECT}.`);
  const state = (await jira.state(ticket)) ?? {};
  const subtasks = await reviewableSubtasks(parent, jira);
  const rounds = state.finalReview?.rounds ?? 0;
  const spent = {};
  const branch = branchFor(ticket);
  const deep = subtasks.some((subtask) => subtask.labels.includes(LABELS.risk));
  const level = deep ? 'a fondo' : 'liviano';
  const halt = (reason, label = LABELS.stuck, set = {}) => haltTicket({ ticket, reason, label, set, spent, jira, log });
  const next = async (result) => {
    if (parent.labels.includes(LABELS.pilot)) {
      await jira.updateState(ticket, { set: { halted: true } });
      await jira.comment(ticket, `Piloto: frené después de la revisión final, como estaba previsto. Para seguir, corré «Bot · Programar» con ${ticket} desde Actions.`);
      log(`Revisión final de ${ticket} lista. Piloto: el bot espera.`);
      return { ...result, paused: true };
    }
    await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket });
    log(`Revisión final de ${ticket} lista. Sigue el próximo paso.`);
    return result;
  };

  const heads = {};
  for (const repo of ['back', 'front']) {
    try {
      git.prepareBranch(dirs[repo], REPOS[repo], branch);
      heads[repo] = git.head(dirs[repo]);
    } catch (error) {
      return halt(`No pude preparar la rama ${branch} de ${REPOS[repo]}: ${error.message}`);
    }
  }

  log(`Revisor final (${level}, revisión ${rounds + 1}): ${ticket}`);
  let reviewed;
  try {
    reviewed = await agent.run({
      role: 'finalReviewer',
      cwd: dirs.back,
      extraDir: dirs.front,
      schema: SCHEMAS.finalReviewer,
      prompt: prompt('finalReviewer', {
        ticket,
        titulo: parent.summary,
        descripcion: truncate(parent.description || '(sin descripción)', 15000),
        plan: truncate(state.plan ?? state.summary ?? '', 8000),
        // Con su descripción, que trae los criterios que el revisor final tiene que verificar uno por uno (BD12).
        subtareas: bullets(subtasks.map((subtask) => `${subtask.key} [${repoOf(subtask)}] ${subtask.summary}\n${indent(truncate(subtask.description || '(sin descripción)', 3000))}`)),
        nivel: level,
        rama: branch,
        vuelta: rounds + 1,
      }),
    });
  } finally {
    for (const repo of ['back', 'front']) git.discard(dirs[repo], heads[repo]);
  }
  addCost(spent, 'finalReviewer', reviewed.cost);
  if (!reviewed.ok) return halt(`El revisor final no terminó: ${reviewed.error}`);

  const { errores, sugerencias, choques, criterios } = reviewed.output;
  // Un criterio sin verificar nunca cuenta como cumplido: va a arreglo como un error de su repo (BD12).
  const unverified = criterios.filter((criterion) => !criterion.verificado);
  const findings = [
    ...errores.map((error) => ({ repo: error.repo, text: formatError(error) })),
    ...unverified.map((criterion) => ({ repo: criterion.repo, text: `Criterio sin verificar: ${criterion.criterio} (${criterion.evidencia})`, criterion: true })),
  ];
  const tally = [
    ...(errores.length || !unverified.length ? [count(errores.length, 'error', 'errores', 'sin errores')] : []),
    ...(unverified.length ? [count(unverified.length, 'criterio sin verificar', 'criterios sin verificar')] : []),
    ...(sugerencias.length ? [count(sugerencias.length, 'sugerencia', 'sugerencias')] : []),
  ];
  await jira.comment(ticket, [
    `Revisor final (${level}, revisión ${rounds + 1}): ${joinAnd(tally)}.`,
    ...(errores.length ? [`Errores:\n${bullets(errores.map(formatFinalError))}`] : []),
    `Criterios, ${criterios.length - unverified.length} de ${criterios.length} verificados:\n${bullets(criterios.map(formatCriterion))}`,
    ...(sugerencias.length ? [`Sugerencias, sin arreglo:\n${bullets(sugerencias)}`] : []),
  ].join('\n\n'));
  if (choques.length) {
    return halt([
      'El revisor final encontró algo que choca con una decisión ya tomada:',
      bullets(choques.map((clash) => `${clash.decision}: ${clash.explicacion}`)),
      'No lo arreglo: lo decide una persona.',
    ].join('\n\n'), LABELS.question, { finalReview: { rounds, ok: false, question: true } });
  }

  if (!findings.length) {
    await jira.updateState(ticket, { set: { finalReview: { rounds, ok: true } }, addCosts: spent });
    return next({ reviewed: ticket });
  }
  if (rounds >= LIMITS.fixRounds) {
    return halt(
      `Agoté las ${LIMITS.fixRounds} vueltas de la revisión final. Lo que sigue mal:\n${bullets(findings.map((finding) => `[${finding.repo}] ${finding.text}`))}`,
      LABELS.stuck,
      { finalReview: { rounds, ok: false, exhausted: true } },
    );
  }

  const fixes = [];
  for (const repo of ['back', 'front']) {
    const own = findings.filter((finding) => finding.repo === repo);
    if (!own.length) continue;
    fixes.push(await jira.create({
      parent: ticket,
      type: ISSUE_TYPES.subtask,
      summary: `Arreglos de la revisión final, vuelta ${rounds + 1} (${repo})`,
      description: [
        `La revisión final de ${ticket} miró el cambio entero, back y front juntos, y pide corregir en ${REPOS[repo]}:`,
        bullets(own.map((finding) => finding.text)),
        `Criterios:\n${bullets([
          'Cada punto queda corregido, con un test que lo pruebe en rojo antes del arreglo.',
          ...(own.some((finding) => finding.criterion) ? ['Cada criterio sin verificar queda cumplido y con el test que lo prueba.'] : []),
          'Si un punto es incorrecto, no se arregla: se explica en el resumen.',
        ])}`,
      ].join('\n\n'),
      labels: [LABELS.bot, repo, ...(deep ? [LABELS.risk] : [])],
    }));
  }
  await jira.updateState(ticket, { set: { subtasks: [...(state.subtasks ?? []), ...fixes], finalReview: { rounds: rounds + 1, ok: false } }, addCosts: spent });
  await jira.comment(ticket, `Creé ${fixes.join(' y ')} con los arreglos. Siguen el camino de siempre y después la revisión final corre de nuevo.`);
  return next({ fixes });
}

// Todas las subtareas terminaron: un PR por repo que cambió y la suite completa en deploy.yml (freno 2).
export async function close(ticket, deps) {
  const { jira, github, dispatcher, log } = deps;
  validTicket(ticket);
  const state = (await jira.state(ticket)) ?? {};
  const branch = branchFor(ticket);
  const changed = [];
  for (const repo of ['back', 'front']) {
    if ((await github.branchSha(REPOS[repo], branch)) && (await github.aheadBy(REPOS[repo], branch)) > 0) changed.push(repo);
  }

  // Antes de abrir los PR, main se une a cada rama: la suite prueba lo que va a entrar y, si chocan, GitHub no dejaría
  // unir el PR. Un choque lo resuelve una persona; se nombran los archivos que cambiaron de los dos lados. Si main cambió
  // un workflow, la App no puede empujarlo (no tiene el permiso Workflows): esa rama la pone al día el PR.
  const conflicts = [];
  const outdated = [];
  for (const repo of changed) {
    const onMain = await github.changedFiles(REPOS[repo], branch, 'main');
    if (onMain.some((file) => file.startsWith('.github/workflows/'))) {
      outdated.push(REPOS[repo]);
      continue;
    }
    if ((await github.mergeMain(REPOS[repo], branch)) !== 'conflict') continue;
    const ours = new Set(await github.changedFiles(REPOS[repo], 'main', branch));
    const both = onMain.filter((file) => ours.has(file));
    conflicts.push(`${REPOS[repo]}: ${both.length ? both.join(', ') : 'GitHub no dice en qué archivos'}`);
  }
  if (conflicts.length) {
    await jira.labels(ticket, { add: [LABELS.stuck] });
    await jira.comment(ticket, [
      `Antes de abrir los PR uní main a ${branch}, y choca. Cambiaron de los dos lados:`,
      bullets(conflicts),
      `Frené el ticket con la etiqueta ${LABELS.stuck}. Para seguir, resolvé el choque en ${branch} (por ejemplo, desde un chat), sacá la etiqueta y corré «Bot · Programar» con ${ticket} desde Actions: el bot vuelve a unir main y abre los PR.`,
    ].join('\n\n'));
    await jira.updateState(ticket, { set: { halted: true } });
    await releaseQueue(ticket, deps);
    log(`Frené ${ticket}: ${branch} choca con main.`);
    return { halted: ticket, conflicts };
  }

  const prs = [];
  for (const repo of changed) {
    const pr = await github.openPullRequest(REPOS[repo], { head: branch, title: redact(`${ticket} · ${state.title || ticket}`), body: redact(pullRequestBody(ticket, state)) });
    prs.push({ repo, number: pr.number, url: pr.html_url, sha: pr.head.sha });
  }

  let suite = null;
  if (prs.length) {
    // La suite corre desde una rama del back: la del ticket o, si sólo cambió el front, una igual a main de ahora. Así
    // nunca parece una corrida de main que se pueda publicar en un cliente.
    const backPr = prs.find((pr) => pr.repo === 'back');
    let sha = backPr?.sha;
    if (!backPr) {
      sha = await github.branchSha(REPOS.back, 'main');
      if (await github.branchSha(REPOS.back, branch)) await github.updateBranch(REPOS.back, branch, sha);
      else await github.createBranch(REPOS.back, branch, sha);
    }
    suite = { sha, front: prs.find((pr) => pr.repo === 'front')?.sha ?? 'main' };
    for (const pr of prs) {
      await github.setStatus(REPOS[pr.repo], pr.sha, { state: 'pending', description: 'Corre la suite completa', targetUrl: `https://github.com/${OWNER}/${REPOS.back}/actions/workflows/${WORKFLOWS.suite}` });
    }
  }
  await jira.updateState(ticket, { set: { programming: false, halted: false, queued: false, prs, suite } });

  if (!prs.length) {
    await jira.comment(ticket, `Las subtareas terminaron sin cambios en el código: no hay PR que unir. Revisalo y, si está bien, pasalo a «${STATUS.done}».`);
  } else {
    await dispatcher.dispatch(REPOS.back, WORKFLOWS.suite, branch, { ticket, frontend_ref: suite.front });
    await jira.comment(ticket, [
      `Abrí ${prs.map((pr) => pr.url).join(' y ')}.`,
      ...(outdated.length ? [`En ${outdated.join(' y ')}, main cambió un workflow desde que salió la rama y no puedo empujarlo: antes de unir el PR, ponelo al día con «Update branch».`] : []),
      'Ahora corre la suite completa del back y del front. Cuando dé verde, revisá el PR y aprobalo y unilo (freno 2): unirlo publica en Azure dev.',
    ].join('\n\n'));
  }
  await jira.moveTo(ticket, STATUS.inReview);
  const next = await findTicket(ticket, jira, (other) => other.subtasks?.length && !other.halted);
  if (next) await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket: next });
  log(`${ticket} queda en «${STATUS.inReview}» con ${prs.length} PR.`);
  return { prs };
}

// Lo que termina en deploy.yml: la suite de un ticket o un despliegue de main en dev.
export async function follow(run, deps) {
  const suite = SUITE_TITLE.exec(run.title ?? '');
  if (suite) return suiteFinished(suite[1], run, deps);
  if (run.branch === 'main') return devDeployFinished(run, deps);
  return { ignored: true };
}

// Una corrida cancelada no probó nada, y una que no corrió desde la rama y el commit que se pidieron no cuenta.
async function suiteFinished(ticket, run, { jira, github, log }) {
  const state = await jira.state(ticket);
  if (!state?.prs?.length || !state.suite) return { ignored: true };
  if (run.branch !== branchFor(ticket) || run.headSha !== state.suite.sha) return ignore(log, `La suite de ${ticket} no corrió sobre lo que pidió el bot: no la cuento.`);
  if (!['success', 'failure', 'timed_out', 'startup_failure'].includes(run.conclusion)) {
    await jira.comment(ticket, `La suite completa no terminó («${run.conclusion}», ${run.url}): el PR sigue sin su marca. Volvé a correrla desde Actions (Re-run).`);
    return ignore(log, `La suite de ${ticket} terminó «${run.conclusion}»: no la cuento.`);
  }

  const green = run.conclusion === 'success';
  for (const pr of state.prs) {
    const current = await github.pullRequest(REPOS[pr.repo], pr.number);
    if (current?.state !== 'open') continue;
    await github.setStatus(REPOS[pr.repo], pr.sha, { state: green ? 'success' : 'failure', description: green ? 'La suite completa dio verde' : 'La suite completa falló', targetUrl: run.url });
  }
  if (green) {
    await jira.comment(ticket, `La suite completa dio verde (${run.url}). El PR está listo: revisalo, aprobalo y unilo (freno 2). Unirlo publica en Azure dev.`);
  } else {
    await jira.labels(ticket, { add: [LABELS.stuck] });
    await jira.comment(ticket, `La suite completa falló (${run.url}): el PR no se puede unir. Mirá qué trabajo falló; para que el bot lo arregle, comentá lo que haga falta y devolvé el ticket a «${STATUS.toPlan}».`);
  }
  log(`Suite de ${ticket}: ${green ? 'verde' : 'roja'}.`);
  return { suite: green ? 'success' : 'failure' };
}

// Freno 3: cuando dev ya tiene lo unido, la persona prueba a mano y cierra el ticket. Un despliegue que se omitió por
// superado o se canceló no cuenta: publish-azure.yml termina en verde sin crear la revisión.
async function devDeployFinished(run, { jira, github, health, devUrl, log }) {
  const jobs = await github.jobs(REPOS.back, run.id);
  const deployed = jobs.some((job) => job.name.startsWith('Publicar en Azure dev') && job.conclusion === 'success'
    && (job.steps ?? []).some((step) => step.name === 'Crear revisión de la aplicación' && step.conclusion === 'success'));
  const failed = run.conclusion === 'failure';
  if (!deployed && !failed) return { ignored: true };

  const tickets = await jira.search(`${MAIN_TICKETS} AND ${statusClause(STATUS.inReview)} AND labels not in ("${LABELS.inDev}")`);
  for (const { key } of tickets) {
    const state = await jira.state(key);
    if (!state?.prs?.length) continue;
    const pulls = await Promise.all(state.prs.map((pr) => github.pullRequest(REPOS[pr.repo], pr.number)));
    if (!pulls.every((pull) => pull?.merged_at) || pulls.some((pull) => new Date(pull.merged_at) > new Date(run.createdAt))) continue;
    if (failed) {
      await jira.comment(key, `El despliegue en dev que incluye este cambio falló (${run.url}). No revierto nada: puede ser este cambio u otro que entró a la vez. Revisalo; si es de este ticket, comentá qué pasó y devolvelo a «${STATUS.toPlan}».`);
      continue;
    }
    const healthy = await health();
    const checked = healthy === null ? '' : healthy ? ` y /health responde bien (${devUrl})` : `, pero /health no respondió bien (${devUrl}): revisalo antes de probar`;
    await jira.labels(key, { add: [LABELS.inDev] });
    await jira.comment(key, `Se publicó en dev${checked}. Falta la prueba a mano (freno 3): si anda, pasá el ticket a «${STATUS.done}»; si algo falla, comentá qué y devolvelo a «${STATUS.toPlan}».`);
    if (!state.prs.some((pr) => pr.repo === 'back')) await github.deleteBranch(REPOS.back, branchFor(key));
    log(`${key} quedó en dev.`);
  }
  return { checked: tickets.length };
}

// Si un paso se corta sin dejar lo suyo, el ticket lo dice y no traba la cola de los demás.
export async function reportCrash(ticket, step, reason, { jira, subtask = null }) {
  validTicket(ticket);
  const text = `El bot se cortó en «${step}»: ${truncate(reason, 500)}\n\nCuando esté resuelto, se puede volver a correr desde Actions.`;
  if (subtask) {
    await jira.labels(subtask, { add: [LABELS.stuck] });
    await jira.comment(subtask, text);
  }
  await jira.comment(ticket, text);
  if (await jira.state(ticket)) await jira.updateState(ticket, { set: { halted: true } });
}

async function haltSubtask({ ticket, subtask, reason, label, spent, jira, log }) {
  await jira.labels(subtask, { add: [label] });
  const resume = `Para que el bot siga, sacá la etiqueta ${label} y corré «Bot · Programar» con ${ticket} desde Actions.`;
  await jira.comment(subtask, label === LABELS.question
    ? `${reason}\n\n${resume}`
    : `${reason}\n\nFrené esta subtarea con la etiqueta ${label}. Una persona decide: arreglarlo en un chat, cambiar el plan o partir la subtarea. ${resume}`);
  await jira.comment(ticket, `Frené en ${subtask}: ${reason.split('\n')[0]}`);
  await jira.updateState(ticket, { set: { halted: true }, addCosts: spent });
  log(`Frené en ${subtask}.`);
  return { halted: subtask };
}

// La revisión final frena el ticket entero. Si agotó sus vueltas o dejó una consulta y una persona lo retoma, se abren
// los PR igual: el revisor no lee los comentarios, así que volver a revisar daría lo mismo.
async function haltTicket({ ticket, reason, label, set, spent, jira, log }) {
  await jira.labels(ticket, { add: [label] });
  const resume = `Para seguir, sacá la etiqueta ${label} y corré «Bot · Programar» con ${ticket} desde Actions`;
  const opensAnyway = set.finalReview?.exhausted || set.finalReview?.question
    ? `${resume}: el bot abre los PR igual y esto queda acá para el freno 2.`
    : `${resume}: la revisión final corre de nuevo.`;
  await jira.comment(ticket, `${reason}\n\nFrené el ticket con la etiqueta ${label}. Una persona decide: cambiar el plan, comentando qué cambiar y devolviéndolo a «${STATUS.toPlan}», o seguir. ${opensAnyway}`);
  await jira.updateState(ticket, { set: { halted: true, ...set }, addCosts: spent });
  log(`Frené ${ticket} en la revisión final.`);
  return { halted: ticket };
}

// Las subtareas que cuentan para la revisión final: todas las del bot en el ticket, también las de un plan anterior, que
// siguen en la rama, menos las descartadas.
export async function reviewableSubtasks(issue, jira) {
  const subtasks = [];
  for (const key of issue.subtasks ?? []) {
    const subtask = await jira.issue(key);
    if (subtask.labels.includes(LABELS.bot) && !subtask.labels.includes(LABELS.discarded)) subtasks.push(subtask);
  }
  return subtasks;
}

export async function releaseQueue(ticket, { jira, dispatcher }) {
  const next = await findTicket(ticket, jira, (other) => other.subtasks?.length && !other.halted && !other.programming);
  if (next) await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket: next });
  return next;
}

export async function keepActiveMoving(ticket, { jira, dispatcher }) {
  const active = await findTicket(ticket, jira, (other) => other.programming && !other.halted);
  if (active) await dispatcher.dispatch(REPOS.back, WORKFLOWS.program, 'main', { ticket: active });
  return active;
}

// Sólo los tickets en curso que siguen asignados al bot: uno que una persona le sacó no ocupa la cola (BD13).
async function findTicket(ticket, jira, accept) {
  const candidates = await jira.search(`${MAIN_TICKETS} AND ${statusClause(STATUS.inProgress)} AND assignee = "${BOT_ACCOUNT.id}" AND key != ${ticket} ORDER BY updated ASC`);
  for (const candidate of candidates) {
    if (accept((await jira.state(candidate.key)) ?? {})) return candidate.key;
  }
  return null;
}

// BD13: las columnas son de todos, y el bot trabaja sólo con los tickets asignados a su cuenta. Si una persona se lo
// saca mientras programa, frena acá, al terminar el paso en curso, y deja su lugar para el siguiente de la cola.
async function takenBack(ticket, deps) {
  const state = await deps.jira.state(ticket);
  if (state?.programming) {
    await deps.jira.updateState(ticket, { set: { programming: false } });
    await releaseQueue(ticket, deps);
  }
  return none(notAssigned(ticket));
}

const notAssigned = (ticket) => `${ticket} no está asignado a «${BOT_ACCOUNT.name}»: el bot no lo toca hasta que se lo asignen.`;

async function backToTodo(ticket, jira, spent, reason) {
  await jira.updateState(ticket, { addCosts: spent });
  await jira.comment(ticket, `${reason}\n\nLo devuelvo a «${STATUS.todo}». Cuando esté resuelto, pasalo otra vez a «${STATUS.toPlan}».`);
  await jira.moveTo(ticket, STATUS.todo);
  return { returned: true };
}

// El PR es público: dice si hubo revisión final, pero lo que encontró queda en Jira.
function pullRequestBody(ticket, state) {
  const review = state.finalReview?.ok
    ? ' Antes de abrir el PR, una revisión final miró el cambio entero, back y front juntos.'
    : state.finalReview?.exhausted || state.finalReview?.question ? ' La revisión final dejó algo sin resolver: está en el ticket.' : '';
  return [
    state.summary ?? '',
    `Ticket ${ticket} del tablero AB. Subtareas: ${(state.subtasks ?? []).join(', ')}.`,
    `Lo armó el bot de desarrollo: cada subtarea pasó por programador, revisor y verificador.${review} La suite completa corre aparte y deja su marca acá. Unirlo publica en Azure dev.`,
  ].join('\n\n');
}

function commentsText(issue) {
  if (!issue.comments.length) return '(sin comentarios)';
  return lastPart(issue.comments.map((comment) => `[${comment.created}] ${comment.author}:\n${comment.body}`).join('\n\n'), 15000);
}

function addCost(costs, role, cost = 0) {
  costs[role] = (costs[role] ?? 0) + cost;
  costs.total = (costs.total ?? 0) + cost;
  return costs;
}

function skip(log, reason) {
  log(reason);
  return { skipped: true, reason };
}

function ignore(log, reason) {
  log(reason);
  return { ignored: true, reason };
}

const none = (reason) => ({ action: 'none', reason });
const count = (n, one, many, zero = `0 ${many}`) => (n === 0 ? zero : `${n} ${n === 1 ? one : many}`);
const joinAnd = (parts) => (parts.length < 2 ? parts.join('') : `${parts.slice(0, -1).join(', ')} y ${parts.at(-1)}`);
const indent = (text) => text.split('\n').map((line) => `  ${line}`).join('\n');
const formatError = (error) => `${error.archivo}: ${error.problema} (${error.por_que}). Arreglo: ${error.arreglo}`;
const formatFinalError = (error) => `[${error.repo}] ${formatError(error)}`;
const formatCriterion = (criterion) => `[${criterion.repo}] ${criterion.criterio}: ${criterion.verificado ? 'verificado' : 'sin verificar'} (${criterion.evidencia})`;
const repoOf = (subtask) => (subtask.labels.includes(LABELS.front) ? 'front' : 'back');
