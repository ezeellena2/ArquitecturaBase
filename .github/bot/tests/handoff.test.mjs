import { test } from 'node:test';
import assert from 'node:assert/strict';
import { seal, unseal } from '../lib/handoff.mjs';

const keys = { secret: 'sk-ant-clave-del-bot', purpose: '123:sobre' };

test('a sealed envelope opens with the same key and purpose', () => {
  const value = { issues: { 'AB-1': { summary: 'Fecha al pie del visor' } }, ops: [{ op: 'comment', key: 'AB-1', text: 'hola' }] };

  const sealed = seal(value, keys);

  assert.deepEqual(unseal(sealed, keys), value);
  assert.doesNotMatch(sealed, /Fecha|hola/);
});

test('an envelope does not open with another key, for another purpose or after a change', () => {
  const sealed = seal({ a: 1 }, keys);
  const tampered = Buffer.from(sealed, 'base64');
  tampered[tampered.length - 1] ^= 1;

  assert.throws(() => unseal(sealed, { ...keys, secret: 'otra' }));
  assert.throws(() => unseal(sealed, { ...keys, purpose: '124:sobre' }));
  assert.throws(() => unseal(tampered.toString('base64'), keys));
  assert.throws(() => unseal('', keys), /empty/);
});

test('sealing needs the key', () => {
  assert.throws(() => seal({}, { secret: '', purpose: 'x' }), /Claude credential/);
  assert.throws(() => seal({}, { secret: ' \n', purpose: 'x' }), /Claude credential/);
});
