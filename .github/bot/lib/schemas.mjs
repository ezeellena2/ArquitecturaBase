// La forma del resumen que devuelve cada agente (`--json-schema`): Claude Code la valida antes de terminar.

import { LIMITS } from '../config.mjs';

const text = { type: 'string' };
const texts = { type: 'array', items: text };
const object = (properties) => ({ type: 'object', properties, required: Object.keys(properties), additionalProperties: false });

export const SCHEMAS = {
  planner: object({
    estado: { type: 'string', enum: ['plan', 'falta-informacion', 'falta-tablero'] },
    explicacion: text,
    plan: text,
    titulo_publico: text,
    resumen_publico: text,
    subtareas: {
      type: 'array',
      maxItems: LIMITS.subtasks,
      items: object({ titulo: text, repo: { type: 'string', enum: ['back', 'front'] }, riesgo: { type: 'boolean' }, descripcion: text, criterios: texts }),
    },
  }),
  programmer: object({ hecho: { type: 'boolean' }, resumen: text, tests: texts, motivo: text }),
  reviewer: object({
    errores: { type: 'array', items: object({ archivo: text, problema: text, por_que: text }) },
    sugerencias: texts,
    choques: { type: 'array', items: object({ decision: text, explicacion: text }) },
  }),
  fixer: object({ hecho: { type: 'boolean' }, resumen: text, corregidos: texts, motivo: text }),
  finalReviewer: object({
    errores: { type: 'array', items: object({ repo: { type: 'string', enum: ['back', 'front'] }, archivo: text, problema: text, por_que: text }) },
    sugerencias: texts,
    choques: { type: 'array', items: object({ decision: text, explicacion: text }) },
  }),
  verifier: object({
    ok: { type: 'boolean' },
    corrido: texts,
    fallas: { type: 'array', items: object({ prueba: text, salida: text }) },
    ajenas: { type: 'array', items: object({ prueba: text, evidencia: text }) },
  }),
};
