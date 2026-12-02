import { test } from 'node:test';
import assert from 'node:assert/strict';
import { bullets, redact, truncate, validTicket, wikiHeadings } from '../lib/text.mjs';

test('redact hides API keys, tokens and private keys', () => {
  const text = [
    'clave sk-ant-api03-abcdefghijklmnop',
    'token ghs_abcdefghijklmnopqrstuvwxyz012345',
    'pat github_pat_11AAAAAAAAAAAAAAAAAAAAAA',
    'jira ATATT3xFfGF0abcdefghijklmnop',
    'remoto https://x-access-token:secreto@github.com/o/r.git',
    '-----BEGIN RSA PRIVATE KEY-----\nabc\n-----END RSA PRIVATE KEY-----',
  ].join('\n');

  const result = redact(text);

  assert.doesNotMatch(result, /sk-ant-api03|ghs_abc|github_pat_11|ATATT3x|secreto|BEGIN RSA/);
  assert.equal(result.match(/\[oculto\]/g).length, 6);
});

test('truncate keeps short texts and cuts long ones', () => {
  assert.equal(truncate('corto', 10), 'corto');
  assert.equal(truncate('abcdefghij', 5), 'abcd…');
});

test('a ticket key must be an AB key and nothing else', () => {
  assert.equal(validTicket('AB-123'), 'AB-123');
  for (const value of ['KAN-1', 'AB-0', 'AB-12; rm -rf /', '', undefined]) {
    assert.throws(() => validTicket(value), /Invalid ticket key/);
  }
});

test('Markdown headings become wiki headings, because Jira reads a «#» at the start of a line as a numbered list', () => {
  const markdown = ['### Lo que vi', '- el visor', '## Lo que propongo', 'Un #1 en el medio', '#sin-espacio', '####### siete'].join('\n');

  assert.equal(wikiHeadings(markdown), ['h3. Lo que vi', '- el visor', 'h2. Lo que propongo', 'Un #1 en el medio', '#sin-espacio', '####### siete'].join('\n'));
});

test('bullets format the lists the comments show', () => {
  assert.equal(bullets(['uno', 'dos']), '- uno\n- dos');
  assert.equal(bullets([]), '- (nada)');
});
