import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fill, prompt } from '../lib/prompts.mjs';
import { ROLES } from '../config.mjs';

test('fill replaces each field and fails on a missing one', () => {
  assert.equal(fill('Hola {{nombre}}, ticket {{ticket}}.', { nombre: 'bot', ticket: 'AB-1' }), 'Hola bot, ticket AB-1.');
  assert.throws(() => fill('{{falta}}', {}), /Missing prompt field: falta/);
});

test('a value is inserted as is, without filling fields inside it', () => {
  assert.equal(fill('{{descripcion}}', { descripcion: 'usa {{ticket}} literal' }), 'usa {{ticket}} literal');
});

test('every role has a prompt that fills with the data the orchestrator gives it', () => {
  const data = {
    ticket: 'AB-1', titulo: 't', descripcion: 'd', comentarios: 'c', subtareas: 's', subtarea: 'AB-2', repo: 'ArquitecturaBaseFront',
    rama: 'bot/AB-1', base: 'abc', plan: 'p', nivel: 'liviano', vuelta: 1, pendientes: '- x',
  };

  for (const role of Object.keys(ROLES)) {
    const text = prompt(role, data);
    assert.doesNotMatch(text, /\{\{/, role);
    assert.match(text, /esquema pedido/, role);
    assert.match(text, /GitHub Actions/, role);
  }
});

// Las reglas que se tomaron de OpenSpec (BD12, AB-170).
test('each prompt carries its rules of BD12', () => {
  const read = (role) => prompt(role, new Proxy({}, { has: () => true, get: () => 'x' }));
  for (const role of ['programmer', 'fixer']) assert.match(read(role), /No recortes en silencio/, role);
  for (const role of ['reviewer', 'finalReviewer']) {
    assert.match(read(role), /`ruta:línea`/, role);
    assert.match(read(role), /`arreglo`/, role);
    assert.match(read(role), /español rioplatense con voseo/, role);
  }
  assert.match(read('reviewer'), /Cada criterio de la subtarea/);
  assert.match(read('finalReviewer'), /sin verificar/);
  assert.match(read('finalReviewer'), /Lo que se quita, buscalo al revés/);
  assert.match(read('planner'), /«Cuando…, entonces…»/);
  assert.match(read('planner'), /Lo que supuse/);
});
