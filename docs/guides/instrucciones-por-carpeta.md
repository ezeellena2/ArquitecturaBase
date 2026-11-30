# Instrucciones por carpeta para agentes

## Convención de la plantilla

Usamos `AGENTS.md`, en plural, como fuente de reglas compartida. Cada carpeta con instrucciones tiene un `CLAUDE.md` que importa el archivo vecino con `@AGENTS.md`. La raíz de Claude puede sumar reglas propias de la herramienta; no copia las reglas generales.

Codex descubre instrucciones desde la raíz hasta su directorio de trabajo y las combina en ese orden, con un límite predeterminado de 32 KiB. No presupongas que un chat iniciado en la raíz ya leyó todos los descendientes: antes de editar, buscá y leé las guías que contienen los archivos afectados. El nombre singular `AGENT.md` no es el nombre predeterminado. [Documentación oficial de descubrimiento de instrucciones](https://developers.openai.com/codex/guides/agents-md).

El [mapa del backend](../architecture/mapa-de-instrucciones.md) y el [mapa del front](../../../ArquitecturaBaseFront/docs/mapa-de-instrucciones.md) enumeran los ámbitos. Las fuentes completas siguen siendo [backend.md](../architecture/backend.md), los documentos de [features](../features/) y la [arquitectura del front](../../../ArquitecturaBaseFront/docs/architecture.md).

## Cuándo crear un ámbito

Creá una guía cuando haya una responsabilidad diferenciada, una frontera de dependencias, un contrato compartido, un riesgo de seguridad o concurrencia, o una forma de prueba específica. Las capas, servicios de un área, adaptadores, persistencia y arneses de tests cumplen este criterio.

Una carpeta pequeña puede quedar cubierta por el padre si sus reglas son las mismas. No crear archivos vacíos ni repetir la raíz en cada nivel. Tampoco agregarlos a outputs, dependencias, laboratorios temporales o cada carpeta de una migración.

## Qué explica cada archivo

Una guía permite responder estas preguntas antes de cambiar código:

1. ¿Para qué sirve la carpeta y qué contienen sus subcarpetas principales?
2. ¿Qué corresponde programar acá y qué va a otra capa o área?
3. ¿Qué invariantes y trampas hay que conservar?
4. ¿Qué código real sirve como referencia y qué test observa el comportamiento?
5. ¿Dónde está la regla canónica que completa el resumen?

Apuntá a unos pocos párrafos y reglas concretas. Las guías de áreas existentes conservan su lectura funcional obligatoria; el detalle completo se enlaza. No listar cada método ni incorporar pendientes personales, status de un chat o secretos.

## Tamaño de las guías

Codex combina las guías desde la raíz hasta la carpeta en la que trabaja, con un límite predeterminado de 32 KiB, y corta lo que sobra sin avisar. Cada cadena, desde la raíz hasta el ámbito más profundo, queda por debajo de 30 KB (30.000 bytes):

- La cadena de una carpeta es lo que lee un agente que trabaja en ella: los `AGENTS.md` y `CLAUDE.md` desde la raíz, con lo que importan con `@`, cada archivo una vez, en bytes con fin de línea LF. En el backend lo comprueba `InstructionChainSizeTests` (ArchitectureTests) para cada carpeta con `AGENTS.md`, y en el front, `instructionChainSize.test.ts` (`src/test/architecture`, dentro de `npm run lint`), con la misma regla.
- La guía de un área o de un módulo es un índice corto, de unos 4 KB: qué hay en cada subcarpeta, las invariantes que cruzan todo y los enlaces. El detalle va en la guía de la subcarpeta donde está el código: `Services`, `Channels` o `Persistence` en el backend; `api`, `hooks`, `components` o `pages` en el front.
- Si la carpeta del código no tiene subcarpetas (los `Services` de un módulo, sus pruebas), el detalle va tal cual a un documento de la feature en `docs/features/` (por ejemplo, `formularios-servicios.md`), que la guía enlaza por tema. La guía queda con el índice y las invariantes que cruzan todo. En el front es igual (`docs/features/formularios-componentes.md`), y el detalle de `shared/ui` y del arnés de pruebas va a `docs/guides/`; su [mapa](../../../ArquitecturaBaseFront/docs/mapa-de-instrucciones.md#documentos-de-detalle) los lista.
- Una guía no es la bitácora de las etapas.
  - Al cerrar una etapa, sus reglas se integran donde corresponden, con nombres funcionales y no con códigos de etapa como K4, G5 o H7. Los ids de tableros de diseño sí sirven como referencia.
  - Las cifras de verificación, los pilotos y los pendientes van a la fuente funcional, a los planes o a Git.
- Al tocar una guía del backend, corré `dotnet test --project tests/ArquitecturaBase.ArchitectureTests/ArquitecturaBase.ArchitectureTests.csproj -- --filter-class "ArquitecturaBase.ArchitectureTests.InstructionChainSizeTests"`, que dice qué cadena se pasa y por cuánto. En el front, `npx vitest run src/test/architecture/instructionChainSize.test.ts` dice lo mismo; a mano no sirve `wc -c` sobre un checkout con CRLF, que cuenta un byte de más por renglón.

## Plantilla

```markdown
# <Carpeta>: <responsabilidad>

<Para qué sirve y qué contiene. Diferencia con carpetas vecinas.>

## Al modificar

- <Frontera de dependencias o ubicación.>
- <Invariante funcional o técnica que se conserva.>
- <Forma correcta de extensión y trampa comprobada.>

## Referencias

- <Enlace relativo a la arquitectura o regla del área.>
- <Enlace relativo a un ejemplo real y a sus tests.>
```

El `CLAUDE.md` de ese ámbito contiene:

```markdown
@AGENTS.md
```

Las reglas generales viven en la raíz; las de una capa, en su proyecto; las funcionales, cerca de la implementación del área. Las interfaces y adaptadores agregan sus propios límites. Un módulo opcional contiene sus guías y no obliga al núcleo a conocer su código.

## Cómo anclarlo a un desarrollo

1. Leé raíz, guías de ancestros y guías locales de todos los archivos afectados. Para una pantalla, leé también las premisas y el contrato visual del front.
2. Implementá en las ubicaciones fijadas por la arquitectura. Una guía local orienta dentro de esa estructura; no autoriza una dependencia prohibida.
3. Al agregar un área, adaptador o regla nueva, creá o actualizá su `AGENTS.md`, mantené la importación de Claude y agregá el ámbito al mapa de su repo.
4. Si cambia una decisión estructural, agregá ADR y actualizá la arquitectura. Si cambia una regla funcional, actualizá `features`; si cambia una receta, `guides`. Las instrucciones solo resumen y enlazan.
5. Verificá que los archivos citados existan, los enlaces resuelvan, el par no forme un ciclo y las instrucciones de ancestros no se contradigan. Revisá el tamaño combinado de las guías hasta el ámbito más profundo (en el backend, `InstructionChainSizeTests`).
6. Corré los checks propios del desarrollo y los de cierre del repo. Un cambio solo documental no necesita pruebas nuevas que repliquen su texto.

Al cerrar un plan, seguí [auditar documentación](auditar-documentacion.md): consolidá premisas
en sus fuentes completas, conservá trabajo pendiente y retirá planes redundantes con procedencia en Git.

El mapa registra carpetas con guía propia y las cubiertas por el padre. Se mantiene con la funcionalidad: una carpeta renombrada mueve también sus instrucciones y corrige los enlaces; un módulo eliminado borra sus pares y sus entradas del mapa.

## Relevamiento aplicado el 2026-09-30

El backend pasó de 18 a 67 ámbitos: se enriquecieron las 17 guías locales existentes y se agregaron 49 para capas, puertos, persistencia, Redis, borde HTTP, tests y operación. El front pasó de una raíz a 22 ámbitos, con 21 guías locales.

El arnés documental agrega `harnesses/AGENTS.md` el 2026-10-02: el backend tiene ahora **68 pares**.

Con el estándar visual se agregaron los ámbitos `src/test/architecture` y `src/test/visual`; después, `src/features/whatsapp` y `design-lab/whatsapp-chat`: el front tiene **26 pares** al 2026-10-02. Los mapas de cada repo reflejan el inventario actual; las cifras del párrafo anterior conservan la procedencia del relevamiento inicial.

El 2026-10-21 se reorganizaron las guías de Formularios y WhatsApp en ambos repos. Habían crecido como bitácora de etapas y pasaban el límite de Codex: la de Application de Formularios llegaba a 42 KB de cadena y la de business-forms del front, a 58 KB. Quedaron como índices, con guías nuevas en sus subcarpetas, y todas las cadenas por debajo de 30 KB.

El 2026-11-07 seis cadenas del backend volvieron a pasarse: la de los servicios de Formularios llegaba a 55 KB. El detalle de las carpetas planas (los servicios de Formularios y WhatsApp y las pruebas unitarias y de integración de Formularios) pasó tal cual a documentos de su feature, y el de la persistencia y el borde HTTP de Formularios, a guías de sus subcarpetas. Desde entonces lo controla `InstructionChainSizeTests`.

El 2026-11-30 trece cadenas del front se pasaban: la de los componentes de Formularios llegaba a 139 KB, 111 de ellos de su propia guía, y también las de `pages`, `hooks` y `api` de Formularios, `src/test/visual`, `src/shared/ui` (con `assistant` y `charts`), cuatro de WhatsApp e IA. El detalle pasó tal cual a documentos del front, uno por guía: los de las features a `docs/features/` y los de `shared/ui` y el arnés a `docs/guides/`. Las guías quedaron como índices, con la cadena más larga del front en 27 KB, y desde entonces lo controla `instructionChainSize.test.ts` en `npm run lint`.

Las reglas generales que estaban en el `CLAUDE.md` del front se conservaron en `docs/architecture.md`. Su `AGENTS.md` exige leer esa fuente y conserva las premisas y el diseño vigentes. Así ambos agentes parten de las mismas reglas y las cadenas de instrucciones quedan breves.
