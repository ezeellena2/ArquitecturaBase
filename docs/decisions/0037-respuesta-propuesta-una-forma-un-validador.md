# ADR 0037: la respuesta propuesta tiene una forma, un validador y un manejador por tipo de pregunta

## Estado

**Aceptada**, 2026-12-01: el usuario eligió lo recomendado en C1-A1 a C1-A10. Sale de
[C1, varios ítems de un solo mensaje](../plans/2026-11-19-procesos-cargados-a-mano.md#c1-varios-ítems-de-un-solo-mensaje) y
rige desde su etapa 1.

## Contexto

- El asistente propone una respuesta a partir de un texto, un audio o un documento, pero sólo para preguntas sueltas de seis
  tipos. Quedan afuera los ítems de un bloque, «elegir primero», las preguntas con condición, «elegir varias», la ubicación y
  los archivos. Quien trabaja en la calle avisa por audio o con una foto, y lo que cuenta suele ser una lista: los ítems llegan
  vacíos.
- Qué se puede proponer se decide en unos 20 lugares, cada uno con su lista: el asistente, las sugerencias, los documentos, el
  Flow de WhatsApp y el origen de la captura. El valor canónico de cada tipo sale de un `switch`
  (`FormScalarPrefillPolicy`) que usan seis consumidores. En total, 95 lugares del backend y 367 líneas del front deciden por
  tipo de pregunta.
- Lo propuesto es plano (campo y valor, sin ítem) y vive en siete modelos, varios sellados en el contenido del asistente y en el
  origen de la captura.
- El validador de la captura (`FormRecordAnswerPolicy`) sólo sirve para una respuesta completa. Sólo `FindInvalid` dice qué
  falló, con su campo y su ítem.
- Un id de opción sólo vale si salió de la última lectura que vio el modelo. Por eso un catálogo largo, o uno que no se puede
  mandar al proveedor, no se puede proponer.
- Así, sumar un tipo, un canal o una capacidad (C1, C14, las respuestas de las [acciones](0034-acciones-del-asistente.md))
  significa tocar todos esos lugares, y cada vez cuesta más.

## Decisión

Lo propuesto se trata como una respuesta a medias: una sola forma, un solo validador y la lógica de cada tipo en un solo lugar,
dentro de Formularios.

1. **Una forma.** El modelo propone con la forma cerrada de las acciones del [ADR 0034](0034-acciones-del-asistente.md): una
   lista de campo y valor. El campo es el `fieldId` de la lectura; uno de un bloque lleva su número de ítem. Adentro, la
   propuesta es un árbol en la forma canónica de la respuesta (`FormRecordAnswer` con sus `Rows`), con la marca de cada valor:
   una propuesta completa ya es una respuesta.
2. **Un manejador por tipo de pregunta** (Strategy con un registro). Cada `FormQuestionType` tiene el suyo, que normaliza un
   valor, lo valida contra la configuración de la pregunta, lo muestra y dice si se puede proponer y por qué no. Una prueba de
   arquitectura exige uno por tipo.
3. **Una regla de qué se propone** (Specification): reglas chicas y combinables, con el motivo de cada exclusión. Formularios la
   manda en el DTO neutral de cada pregunta. Cada canal le suma lo que su perfil sabe precargar, sin nombrar los tipos de
   Formularios. Fuera de los canales, nadie más tiene una lista propia.
4. **Una secuencia fija de pasos** (Pipeline): ubicar, normalizar, resolver las opciones y validar. Son clases chicas, sin IA y
   sin escritura, que se llaman en orden. Una forma imposible vuelve al modelo con su ruta; un valor dudoso o inválido queda vacío
   y marcado para la persona. La usan el asistente, los documentos y las sugerencias.
5. **Un validador con dos modos** sobre el mismo código. En modo captura todo lo obligatorio tiene que estar y lo inválido se
   rechaza; en modo propuesta se acepta lo parcial y se informa. Los dos devuelven cada problema con su campo, su ítem y su
   código.
6. **El servidor resuelve las opciones que el modelo no puede ver.** Las listas cortas, que no son de personas, van en la
   lectura y el modelo elige el id. Para el resto, el modelo devuelve lo que oyó o leyó, y el servidor lo compara palabra por
   palabra (`FormNameWords`) con lo que esa pregunta le ofrece a esa persona en ese ítem. Elige si hay una sola coincidencia; si
   no, la deja vacía con sus candidatas. Comparar palabras no es interpretar texto (punto 5 del
   [ADR 0033](0033-motores-configurables-para-procesos.md)): el parecido y los sinónimos los resuelve el modelo, sólo con lo
   que vio. Esto enmienda la regla de los ids observados: también vale un id que el resolvedor encontró en la oferta que el
   modelo vio, sellado con la revisión del catálogo.
7. **Los esquemas siguen escritos a mano** en el codec, como los demás, y las versiones siguen la regla I4: lo nuevo se lee en
   un despliegue y se ofrece en el siguiente. Generar los esquemas de los records es un cambio aparte, para todos los codecs.

## Consecuencias

- Una pregunta, un canal o un tipo de entrada nuevos se suman en su manejador, en el perfil del canal o en un paso. Una prueba
  de arquitectura impide sumar listas de tipos en los archivos del prellenado, las sugerencias, los documentos y la captura, y la
  lista de excepciones sólo baja.
- La acción de responder un formulario de las [acciones del asistente](0034-acciones-del-asistente.md) reusa la forma, la
  secuencia y el validador. Cuando exista, `forms.propose-registration` se retira.
- Cuesta una etapa sin cambio de comportamiento, con pruebas de oro (valores, códigos de error y Flows byte a byte), antes de
  sumar nada.
- El resto del código que decide por tipo (planilla, PDF, Excel, la compilación del Flow y el front) se ordena cuando se toque.
  Mientras tanto convive.
- Las capacidades pasan a tener una versión cada una. El Flow suma un perfil que se lee un despliegue antes de compilarse, y un
  formulario ya publicado lo gana recién al volver a publicarse.
- Los catálogos de personas, y los que filtran por un dato de la persona, nunca van al proveedor, aunque sean cortos.

## Alternativas descartadas

- **Sumar los ítems en cada lugar que hoy los excluye:** resuelve C1, pero deja veinte listas para la capacidad siguiente.
- **Un `switch` central por tipo:** junta el código, pero cada tipo nuevo lo vuelve a tocar.
- **Adaptadores por tipo de Formularios dentro de WhatsApp:** WhatsApp no puede nombrar los tipos de Formularios, y lo que
  precarga depende de su propio perfil.
- **Una tubería enchufable de pasos registrados:** suma un mecanismo sin un segundo uso; una secuencia fija alcanza.
- **Una búsqueda difusa en el servidor («se parece a»):** interpreta texto en el backend, lo que contradice el ADR 0033.
- **Un esquema generado por formulario para el modelo:** valida más estricto, pero cambia con cada formulario, pierde la caché
  del proveedor y multiplica las versiones.
- **Que el modelo elija siempre de la lista entera:** no entra con listas largas y manda al proveedor datos que no tienen que
  salir.
- **Esperar al motor de acciones:** demora C1 sin ganar nada, porque la forma ya es la misma.
