# ADR 0018: Robustez proporcional al efecto y verificación por paso

## Estado

Aceptada, 2026-10-11, por decisión explícita del usuario.

## Contexto

La Etapa 1 de formularios por WhatsApp llevó cuatro días de las cinco etapas previstas. El código escrito no fue la
causa: unas 6.000 líneas de backend y otras tantas de tests; las 15.000 restantes son migraciones generadas. El costo
vino de tres prácticas que ninguna fuente prohibía:

- **Robustez de efecto externo para guardados internos.** El contrato del borrador exigió un comprobante por intento,
  cifrado y recuperable 30 días, con pruebas de respuesta perdida y de dos hosts con el mismo pedido. Eso se justifica
  cuando hay un efecto fuera del sistema que no se puede repetir (publicar en Meta, mandar un mensaje, cobrar una
  llamada facturable); para guardar un borrador alcanza con no pisar lo que otro guardó.
- **La suite completa en cada corte.** «Antes de dar algo por terminado» se leyó como cada corte: 2.605 tests con
  Docker, unos 22 minutos por corrida, más recorridos de navegador con capturas.
- **Contratos y bitácoras en Markdown.** Un contrato de 1.381 líneas antes del código, revisiones escritas por cada
  corte y un arranque que registraba cada commit. Se escriben, se revisan y se coordinan, y después se desactualizan
  frente al código.

## Decisión

1. **La robustez es proporcional al efecto.** Comprobantes recuperables por `requestId`, estado incierto, leases y
   fences, reconciliación y pruebas de varios hosts se usan solo para operaciones con efecto fuera del sistema o que
   cuestan al repetirse: proveedores externos (Meta, correo, almacenamiento de archivos, LLM), mensajes a personas y
   efectos que una regla dispara. Guardar configuración interna usa la forma común: un límite por método
   ([ADR 0001](0001-transaccion-explicita-por-caso-de-uso.md)), control de revisión y 409 si otro guardó antes.
2. **Verificación por paso.** En cada corte: build y los tests del área afectada (`--filter-class`, o los del proyecto
   tocado; en el front, `tsc`, `lint` y los tests de la feature). Al cerrar un paso o un desarrollo: la suite completa
   con Docker, `npm run build`, `lint` y `test` completos y, si hay cambios visuales, el recorrido en el navegador.
   Enmendado el 2026-11-13: la suite completa va una sola vez, al cerrar el desarrollo; y el 2026-11-25: cada tarea
   corre solo los tests que su cambio afecta, y la suite completa va una vez por día; y el 2026-12-24: la suite completa la hace GitHub al subir (ver [Enmiendas](#enmiendas)).
3. **El contrato es el código.** Entre backend y front, el contrato son los DTO, el OpenAPI y los ejemplos de respuesta
   que exporta el backend para el front; no se escriben contratos en Markdown antes del código. Planes, arranques y
   revisiones se actualizan al cerrar cada paso, con un resumen corto: qué quedó, cómo se probó y qué falta.

## Consecuencias

- Lo ya implementado se conserva: la durabilidad del borrador de formularios queda como está; no se retira trabajo
  hecho para cumplir este ADR.
- Un desarrollo que quiera más robustez para algo interno la justifica en el cambio con el riesgo concreto (qué se
  pierde o se duplica y para quién). Sin esa justificación, la revisión la objeta.
- Un corte puede quedar en verde con tests focalizados y romper otra área: lo detecta la suite completa del cierre del
  paso, que sigue siendo obligatoria. Un paso no se da por cerrado sin ella.
- Las decisiones de diseño siguen en sus fuentes canónicas (arquitectura, features, ADR); lo que cambia es cuándo se
  escriben los resúmenes, no si se consolidan.

## Alternativas descartadas

- **Robustez uniforme para toda escritura:** cuesta diseño, tests y correcciones en lugares donde un 409 alcanza.
- **Suite completa en cada corte:** 22 minutos por corrida multiplicados por cada corrección; la seguridad extra frente a
  la suite del cierre del paso no compensa.
- **Contratos en Markdown como fuente:** duplican el código, se desactualizan y no se pueden verificar; los ejemplos
  exportados sí.

## Enmiendas

**Enmienda (2026-11-13, a pedido del usuario):** la corrida completa ya no cierra cada paso o etapa. Va una sola vez,
al cerrar el desarrollo, y si varios chats trabajan a la vez la corre una sola sesión, con la PC quieta, cuando terminan
todos. Al terminar una tarea o etapa alcanza con el build sin advertencias, los proyectos unitarios y `ArchitectureTests`
enteros y los tests de integración de lo que cambió; el detalle está en
[validar un cambio](../guides/validar-un-cambio.md#verificación-y-cierre). El motivo es el de la alternativa descartada:
la suite pasó de 2.605 tests y 22 minutos a unos 10.600 casos y más de una hora por corrida, y con muchos chats a la vez
cada corrida compite por la misma PC. Lo que una tarea rompa en otra área lo detecta la corrida del cierre, que sigue
siendo obligatoria para dar el desarrollo por cerrado.

**Enmienda (2026-11-25, a pedido del usuario):** cada tarea corre solo los tests que su cambio afecta, y la corrida
completa va una vez por día, o antes de publicar, para todo lo que entró. En el front, `vitest related` elige los
tests que importan, directa o indirectamente, los archivos tocados, y las escenas visuales son las de las pantallas
tocadas; tocar la configuración de los tests o una pieza compartida pide la suite entera de eso en la misma tarea. Lo
que va al terminar una tarea en el backend no cambia. Un desarrollo se cierra cuando lo incluye una corrida completa en
verde; el detalle está en [validar un cambio](../guides/validar-un-cambio.md#verificación-y-cierre). El motivo: la
suite del front pasó de 1.542 tests a 6.436 y corre en serie, unos 100 minutos solo en Vitest, más 1.395 capturas;
con una corrida completa por desarrollo, cada cambio esperaba horas en el carril.

**Enmienda (2026-12-24, a pedido del usuario):** la corrida completa la hace GitHub con el push, una sola vez, y ya no se
repite en la PC ni la corre un verificador. Al terminar una tarea, el backend corre el build sin advertencias y las clases
de tests de lo que cambió, sin proyectos enteros; el front no cambia. La revisión aparte va sólo en las tareas que tocan
datos, permisos o efectos fuera del sistema, y la documentación se escribe al cerrar el plan. Un desarrollo se cierra
cuando lo incluye una corrida de GitHub en verde, y sin ella no se publica. El motivo: en una tarea medida el 2026-12-23,
de 2 h 30 min de programación, la última tanda de pruebas llevó 50, y después GitHub repite todo en unos 22. Se acepta que un error
en otra área aparezca recién ahí, antes de llegar a un cliente.
