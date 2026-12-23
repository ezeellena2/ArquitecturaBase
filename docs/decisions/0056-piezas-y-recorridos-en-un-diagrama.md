# ADR 0056: circuitos y recorridos se arman con piezas de un catálogo cerrado

## Estado

**Propuesta**, 2026-12-22. Baja las decisiones CI1 y CI3-B del
[plan de circuitos](../plans/2026-10-21-casos-del-asistente.md#circuitos-armados-por-el-negocio-ci-2026-12-22). El usuario confirmó los
tableros CI4 a CI9; falta que confirme la lista de piezas (CI10). No hay nada programado.

## Contexto

- El negocio quiere armar en un diagrama la conversación del asistente y lo que pasa con una respuesta de formulario, a mano o con la IA.
- Hoy un caso del asistente tiene una sola acción. Un formulario tiene hasta 20 reglas, cada una con su evento (recibida, aprobada o
  rechazada), hasta diez condiciones que se cumplen todas y hasta diez acciones en orden.
- Las reglas de un formulario son independientes: si dos se cumplen, corren las dos. No existe «si no».
- Qué acción puede ir después de cuál está escrito dos veces, en `FormRulePolicy` y en `rules.ts`.

## Decisión

1. **Las piezas son un catálogo cerrado, en código.** El negocio las combina; una pieza nueva se programa una vez. No hay piezas con código,
   fórmulas ni direcciones libres.
2. **Cada pieza declara un contrato:** clave estable, dónde se usa (conversación, formulario o los dos), datos que pide, salidas con nombre,
   datos que deja para los pasos siguientes, si espera a alguien, si tiene un efecto externo, qué necesita antes en su camino y cómo se
   cuenta en palabras, en los dos idiomas.
3. **Una sola lista para todos.** El servidor la publica con las opciones del editor. La usan el diagrama, el validador, el motor y la IA.
   El front no repite las reglas; el servidor valida siempre.
4. **Las uniones salen del contrato.** Una salida va a un solo destino y un paso puede recibir varias. Al unir, el editor sólo ofrece destinos
   válidos y dice por qué los demás no. Publicar exige además lo que se ve sólo con el recorrido completo: que se llegue a todos los pasos,
   que cada salida tenga destino, que ninguna vuelta avance sola sin esperar a una persona y que lo que un paso usa exista antes
   en **todos** los caminos que llegan a él.
5. **Un módulo aporta sus piezas** por un puerto del núcleo, como las capacidades de la IA. Con el módulo apagado no se ofrecen, y lo ya
   publicado que las usa avisa.
6. **Un editor y dos motores.** La conversación sigue un solo camino por vez. El recorrido de un formulario puede abrir varios a la vez y
   esperar días; lo ejecuta el motor de acciones actual, con su recuperación y sus estados inciertos.
7. **Las reglas existentes se dibujan como caminos paralelos,** cada uno con sus condiciones. No se convierten en «según un dato», porque
   dejarían de poder cumplirse juntas. Las de «Aprobada» y «Rechazada» salen de esas dos salidas y valen para cualquier aprobación de la
   respuesta. Si no hay un pedido de aprobación, se muestran sueltas, con aviso.
8. **«Según un dato» es excluyente:** toma la primera condición que se cumple, en orden, y siempre tiene «Si no». Es nuevo en los dos motores.
9. **La IA lee el circuito guardado; no se la programa para cada uno.** El servidor arma su texto con las palabras de cada pieza, en cada
   pregunta: el índice siempre y el detalle a pedido, con los permisos de quien pregunta. Así entiende y explica un circuito recién creado o
   cambiado. Una pieza sin sus palabras no compila. Alcanzan tres capacidades para todos los circuitos: ver, explicar y empezar. Empezar es
   una propuesta: el servidor la valida, guarda el paso y avanza ([ADR 0020](0020-motor-unico-de-ia-con-capacidades.md), punto 2).

### Piezas de la primera entrega

| Dónde | Pieza | Salidas | Límite |
|---|---|---|---|
| Conversación | Preguntar | Una por opción | Hasta tres botones de WhatsApp; con más, una lista |
| Conversación | Pedir datos | Lo envió · No lo completó | Formulario publicado y permitido para quien escribe |
| Conversación | Responder | Una | Texto en el idioma original |
| Conversación | Información del negocio | Contestó · No tiene ese dato | Sólo lo cargado; no inventa |
| Conversación | Consultar | Lo encontró · Sin datos · Falló | Consulta ya definida, con los permisos de quien escribe |
| Conversación | Avisar al equipo | Una | Rol con personas activas |
| Conversación | Pasar a una persona | Ninguna | Cierra el circuito |
| Conversación | Ir a otro circuito | Ninguna | Publicado y sin formar una vuelta entre circuitos |
| Formulario | Pedir aprobación | Aprobada · Rechazada | Una pendiente por respuesta |
| Formulario | Armar el PDF | Una | Después de «Aprobada» |
| Formulario | Avisar a quien cargó | Una | El PDF adjunto se armó o se emitió antes |
| Formulario | Avisar a un rol | Una | Rol vigente |
| Formulario | Emitir comprobante | Una | La aporta su módulo; una por camino y antes de los avisos |
| Formulario | Mandar la copia | Una | Después de emitir |
| Los dos | Según un dato | Una por condición · Si no | Dato disponible antes en el camino |
| Los dos | Termina | Ninguna | |

Derivar sólo por pedido explícito de la persona sigue valiendo en cualquier paso; «Pasar a una persona» es la pieza que el negocio pone a
propósito.

## Consecuencias

- Agregar una pieza es declarar su contrato con sus palabras, su ejecución y sus pruebas; el diagrama y la IA la toman de la lista.
- Las reglas actuales se siguen guardando igual hasta que un recorrido use algo nuevo, como «Si no».
- «Totalmente dinámico» tiene un límite: lo que ninguna pieza expresa no se puede armar hasta programarla.
- React Flow (MIT) es candidata para dibujar y Dagre (MIT) para acomodar. Se confirman con una prueba de peso, teclado y celular.
