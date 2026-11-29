// El pedido de cada rol vive en prompts/<rol>.md; el orquestador completa sus campos {{así}}.

import { readFileSync } from 'node:fs';

export function fill(template, data) {
  return template.replace(/\{\{(\w+)\}\}/g, (_, field) => {
    if (!(field in data)) throw new Error(`Missing prompt field: ${field}`);
    return String(data[field]);
  });
}

export function prompt(role, data) {
  return fill(readFileSync(new URL(`../prompts/${role}.md`, import.meta.url), 'utf8'), data);
}
