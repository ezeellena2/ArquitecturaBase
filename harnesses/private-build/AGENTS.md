# Armado privado

Arma la aplicación con el código propio de cada empresa en una copia aparte. Qué hace y cómo se usa: [README](README.md). La decisión,
en el [ADR 0048](../../docs/decisions/0048-codigo-propio-de-cada-empresa.md).

- Nunca escribe en los repositorios de donde lee. La prueba compara su estado, su índice y sus referencias.
- `sample` es código de verdad que sólo compila en la copia: si cambia una regla de la plantilla, corré el ensayo entero.
- Nombres inventados y sin rubro. Nada de una empresa real.
