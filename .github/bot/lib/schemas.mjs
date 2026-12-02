// La forma del resumen que devuelve cada agente (`--json-schema`): Claude Code la valida antes de terminar.

import { LIMITS } from '../config.mjs';

const text = { type: 'string' };
const texts = { type: 'array', items: text };
const repo = { type: 'string', enum: ['back', 'front'] };
const object = (properties) => ({ type: 'object', properties, required: Object.keys(properties), additionalProperties: false });
// Un error dice dónde (`ruta:línea`), qué, por qué y qué hacer (BD12).
const error = { archivo: text, problema: text, por_que: text, arreglo: text };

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
      items: object({ titulo: text, repo, riesgo: { type: 'boolean' }, descripcion: text, criterios: texts }),
    },
  }),
  programmer: object({ hecho: { type: 'boolean' }, resumen: text, tests: texts, motivo: text }),
  reviewer: object({
    errores: { type: 'array', items: object(error) },
    sugerencias: texts,
    choques: { type: 'array', items: object({ decision: text, explicacion: text }) },
  }),
  fixer: object({ hecho: { type: 'boolean' }, resumen: text, corregidos: texts, motivo: text }),
  finalReviewer: object({
    errores: { type: 'array', items: object({ repo, ...error }) },
    sugerencias: texts,
    choques: { type: 'array', items: object({ decision: text, explicacion: text }) },
    // Cada criterio de las subtareas, con dónde se cumple y qué test lo prueba. Uno sin verificar va a arreglo (BD12).
    criterios: { type: 'array', minItems: 1, items: object({ repo, criterio: text, verificado: { type: 'boolean' }, evidencia: text }) },
  }),
  verifier: object({
    ok: { type: 'boolean' },
    corrido: texts,
    fallas: { type: 'array', items: object({ prueba: text, salida: text }) },
    ajenas: { type: 'array', items: object({ prueba: text, evidencia: text }) },
  }),
};
