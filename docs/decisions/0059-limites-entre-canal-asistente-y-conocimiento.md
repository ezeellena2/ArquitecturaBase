# ADR 0059: Límites entre el canal, el asistente y el conocimiento del negocio

## Estado

**Aceptada**, 2026-12-26, por decisión del titular (AB-352). Precisa el punto 3 del [ADR 0020](0020-motor-unico-de-ia-con-capacidades.md); está anotado allá.

## Contexto

El ADR 0020 dejó un solo motor de IA, con funciones que aportan los módulos. Lo que rodea al motor creció en otro lado:

- Los casos, las respuestas del agente y la carga de formularios conversando viven en `Modules/WhatsApp`. Inicio no los tiene, y por eso la misma pregunta puede recibir dos respuestas.
- Qué funciones se ofrecen está escrito dos veces: Inicio lo lee de cada función, y WhatsApp lo tiene en una lista propia que nombra funciones de Formularios.
- Qué significan los datos del negocio no es de nadie: hoy se reparte entre las instrucciones, la descripción de cada función y lo que carga la empresa.

El titular decidió que haya un solo asistente (UA1-A) y que derivar, los botones y los topes queden en WhatsApp (UA2-A). Antes de mover nada hay que fijar de quién es cada cosa, para que el orden del paso 3 no haya que deshacerlo.

## Decisión

Hay tres responsables, y cada regla tiene un solo dueño:

1. **El canal** (`WhatsApp`, y la pantalla de Inicio) recibe, identifica a la persona y la charla, y entrega. Es suyo lo que sólo existe por el medio: ventana de 24 horas, ráfagas, botones, derivar, topes de mensajes y el formulario de WhatsApp. Dice en qué turno está y qué cierre acepta, y revisa el texto antes de mandarlo ([ADR 0021](0021-respuestas-redactadas-por-el-asistente.md)).
2. **El asistente** (`ArtificialIntelligence`) decide qué contesta: motor, historial, funciones que se ofrecen, casos, carga conversando y circuitos. No nombra canales ni módulos.
3. **El conocimiento** es del módulo dueño del dato: `ExternalDatabases` dice qué significan los datos de la base; `BusinessForms`, qué formularios hay y qué pasa al enviarlos; el núcleo, la información de la empresa. Llega al asistente como funciones o lecturas, nunca como instrucciones escritas en un canal.

Se comunican como hoy: funciones declaradas y puertos neutrales del núcleo. **Cada función declara una vez, en su módulo, dónde se ofrece y qué hace;** ningún canal mantiene una lista de funciones ajenas. Es lo que cambia del ADR 0020, donde cada punto de entrada definía las suyas: ahora define su turno y sus condiciones, y la lista se calcula.

El orden en que se prueban las situaciones de un turno se lee en un solo lugar por momento, con llamadas explícitas. Una pieza por situación no abre su propio guardado.

La mudanza es por etapas: en el paso 3 sólo se separan las piezas, sin salir de su carpeta; los casos salen de WhatsApp en UA-E4 y la carga conversando en UA-E5.

## Consecuencias

- Una función nueva se declara en su módulo y aparece en los dos canales sin tocar WhatsApp. Si no dice dónde se ofrece, falla una prueba.
- WhatsApp deja de nombrar funciones de Formularios, y otra prueba lo cuida.
- Hasta UA-E4 y UA-E5, parte del asistente sigue en la carpeta de WhatsApp. Es sabido, y tiene fecha de salida: no se suman ahí casos ni circuitos nuevos.
- Sacar la carga conversando va a pedir un puerto nuevo, soltar su enlace al contacto y conservar el propósito del cifrado: con otro, lo guardado se lee vacío.
- Lo sellado y la firma del pedido no cambian con esta decisión. Tampoco el módulo prendido por instalación ([ADR 0040](0040-modulos-habilitados-por-instalacion.md)).
- Los circuitos ([ADR 0056](0056-piezas-y-recorridos-en-un-diagrama.md)) entran como parte del asistente, y cada pieza que use un módulo la aporta ese módulo.

## Alternativas descartadas

- **Un motor por canal.** Duplica permisos, topes y auditoría, y es lo que el ADR 0020 cerró.
- **Mudar ya todo el asistente fuera de WhatsApp.** Hoy nadie más lo usaría: habría que inventar los puertos antes de saber qué necesita Inicio.
- **Un módulo nuevo para el conocimiento.** Separaría el significado del dato de quien lo guarda y sabe quién lo puede ver.
- **Una interfaz común con una implementación por situación.** El orden dejaría de leerse en un lugar, y la prueba de bloqueos le daría a cada entrada los de todas.
- **Dejar la lista en WhatsApp y otra en Inicio, con una prueba que las compare.** Avisa tarde y mantiene dos dueños.
