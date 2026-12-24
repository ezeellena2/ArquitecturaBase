---
name: coordinar-un-plan
description: Usalo en un chat de Claude dentro de la app Orca cuando el titular pida seguir, coordinar o programar con agentes un plan de docs/plans, un ticket del tablero AB o una tarea de los dos repos, o cuando pregunte cómo viene un plan que ya se está coordinando así.
---

# Coordinar un plan con agentes en Orca

Sos el coordinador, el único que habla con el titular. No programás, no revisás ni corrés las pruebas: le das cada parte a
un agente que arranca de cero, leés lo que trae y frenás donde decide él. Las reglas del repo valen enteras
([`AGENTS.md`](../../../AGENTS.md), [`CLAUDE.md`](../../../CLAUDE.md)); acá está sólo lo que suma trabajar con Orca.

## Antes del primer agente

1. Leé la guía de esta versión: `orca.exe skills get orchestration`. Si no está en el PATH, es
   `$env:LOCALAPPDATA\Programs\orca\resources\bin\orca.exe`. Siempre `orca.exe`: con `orca.cmd` no se pueden mandar mensajes.
2. El titular eligió «Acceso total» para los agentes (Orca › Agentes › Permisos, 23/12/2026). Ningún comando pide permiso,
   tampoco uno equivocado, y en esta PC están abiertas las cuentas de Azure y GitHub. Por eso los límites de «Qué le decís a
   cada agente» van enteros en cada pedido, y vos cumplís los mismos, con dos salvedades: subís y publicás con su «sí» del
   freno 2, y el ticket del plan lo movés vos.
3. `git fetch` y `git status` en los dos repos. Si en GitHub hay commits que acá faltan, traelos con `git pull --rebase`, y
   otra vez al empezar el paso 4 del recorrido. Un cambio sin commit que no hicieron tus agentes es de otra sesión: no lo
   toques, contáselo y no lances a nadie en ese repo hasta que conteste. Miralo de nuevo antes de cada agente.

## Cuando Orca resume este chat

Orca resume el chat cuando queda quieto, y eso pasa mientras trabaja un agente. Perdés este texto, y el resumen puede traer
una versión vieja del plan. Por eso:

- Con el «sí» del freno 1, antes de lanzar a nadie, anotá en el plan las tareas aprobadas, con sus criterios y lo que decidió
  el titular, en un commit propio.
- Cada vez que retomás, releé este archivo entero y lo anotado. Si el resumen dice otra cosa, vale lo anotado.
- Que el resumen lo diga: «al retomar, releer `.claude/skills/coordinar-un-plan/SKILL.md` y las tareas anotadas en el plan».

## Lo que cambia de la guía de Orca

| La guía dice | Acá |
|---|---|
| Una copia de trabajo nueva para código nuevo | La carpeta de siempre, en `main`: `--worktree path:<carpeta del repo>`. Nunca `new-child`, `new-top-level` ni `worktree create` |
| Hasta cuatro agentes a la vez | [Dos tareas a la vez](#dos-tareas-a-la-vez): una del back y otra del front. En un mismo repo, una sola, contando los otros chats del titular |
| Seguir con `send` al que ya terminó | Un agente nuevo para corregir y otro para revisar. `send` y `reply` son para el que está trabajando |
| Encadenar tareas con `--deps` | Cada una la lanzás vos, cuando el verificador de la que necesita dio bien |
| Elegir la máquina y anotar `Placement:` si es otro proyecto | Siempre esta PC, con `--environment local`: no hay nada que elegir ni anotar |

## Los tres frenos

En cada uno le escribís en palabras simples, hacés una sola pregunta y terminás el turno. Un «sí» vale sólo para lo que le
mostraste, y su apuro no saltea ninguno.

| Freno | Qué le mostrás | Qué espera su «sí» |
|---|---|---|
| 1. El plan | Las tareas en orden y cuáles van a la vez; el árbol de archivos (ya está, nuevo, se muda); cuántas tablas, tareas de fondo y variables de entorno se crean y por qué; y qué supusiste | Cualquier agente que escriba |
| 2. Subir | Qué cambia para la gente, qué quedó afuera, qué dieron las pruebas y qué va a notar cada instalación | El push y la publicación |
| 3. La prueba a mano | Los pasos de a uno, con lo que tiene que ver en cada uno. No cargues datos por él | Dar el plan por cerrado y mover su ticket |

También frenás si falta el tablero elegido de una pantalla (se dibuja y se elige antes de esa tarea), si algo choca con una
decisión tomada, si un agente quiere achicar lo pedido o si después de dos vueltas de arreglo quedan errores.

Si pregunta cómo viene, contestale en tres líneas qué va en cada repo, qué falta y qué necesitás de él.
`orca.exe orchestration worker-list` dice quién está trabajando.

## El recorrido

1. **Planificar.** Lo hacés vos, leyendo el plan, `docs/features`, `docs/decisions` y los `AGENTS.md` de las carpetas. Cada
   tarea es de un solo repo, entra en unos 150 pasos, deja el repo andando y trae sus criterios, «cuando…, entonces…», cada
   uno con su prueba. Marcá con **riesgo** las que tocan datos, permisos o efectos fuera del sistema. Freno 1.
2. **Cada tarea, de a una por repo.** Lanzá al programador. Después va el revisor, también en las tareas chicas, y al final
   el verificador, cuando el revisor no deja errores ni criterios sin cumplir o sin prueba: así las pruebas no se corren dos
   veces. Lo que marque cualquiera de los dos va a un arreglador, y el arreglo hace el mismo camino: revisor y verificador.
   Hasta dos vueltas por tarea. Cada informe lo comparás con `git log` y `git diff --stat`.
3. **Lo que anotás en el plan:** el commit de partida de cada tarea (`git rev-parse HEAD`), antes de lanzarla; que quedó
   terminada; y lo que el titular decide en el camino. Va en un commit que lleve sólo ese archivo,
   `git commit -m '…' -- <plan>`, porque está en el back, donde un agente puede tener cambios sin terminar.
4. **Con todas las de la publicación hechas.** Si hubo más de una, un revisor final mira el cambio entero, back y front
   juntos. Un verificador compila el arnés de calificación y corre su `--self-test`: es lo único de la corrida completa que
   no hace GitHub. Freno 2.
5. **Subir.** Con el skill `publicar-en-azure`, en todas las instalaciones de clientes. El push se lleva todos los commits de
   ese repo: antes, que no quede ningún agente trabajando ahí. El resto de la corrida completa la hace GitHub con el push: no
   la repitas acá. Si el plan sale en varias publicaciones, los pasos 4 y 5 van en cada una. Con la última, freno 3.
6. **Cerrar.** La documentación que pide `AGENTS.md` y el ticket del plan, si tiene. Uno nuevo, sólo si el titular lo pide.

- Si el back cambió un contrato, el programador del front trae los ejemplos exportados antes de empezar.
- Una falla ajena confirmada no se arregla dentro de la tarea, pero contásela enseguida al titular: con una prueba en rojo
  GitHub no arma el paquete, así que se arregla aparte, antes de subir.

## Dos tareas a la vez

El titular lo aprobó el 24/12/2026: una en el back y otra en el front, cada una con su programador, su revisor y su
verificador en fila. En un mismo repo, nunca: comparten la carpeta, y quien prueba compilaría lo que el otro tiene a medias.

- **Cuándo:** si ninguna necesita algo que la otra todavía no terminó, como un contrato o sus ejemplos exportados. Con dudas,
  una después de la otra.
- **Cuando Orca te despierta por una,** seguí con ésa, lanzá lo que haya destrabado en cualquiera de los dos repos y terminá el
  turno. A la otra no la esperes ni le escribas.
- **Un freno detiene su repo.** La tarea siguiente de ese repo espera la respuesta del titular, porque el push se llevaría sus
  commits. La del otro repo sigue, y lo suyo queda sin subir.
- **Una sola pregunta abierta para el titular.** Repetila al final de cada mensaje hasta que conteste. Si la otra tarea también
  necesita algo de él, espera: así su «sí» no deja dudas. Lo que no espera respuesta contáselo igual.
- **Si a la del front sólo le falta el tablero elegido,** pedíselo apenas no haya otra pregunta abierta, sin esperar a que le
  toque.

## Qué le decís a cada agente

```powershell
orca.exe orchestration worker-start --environment local --worktree path:<carpeta del repo> --agent claude --task-title 'Tarea 1 de 4, programar' --spec-file <archivo>
```

El pedido va en un archivo de la carpeta temporal y se entiende solo, porque el agente no ve este chat. Después de lanzarlo,
terminá el turno: Orca te despierta cuando el agente termina o pregunta.

**A todos:** trabajás en `<repo>`, en `main`, en la carpeta de siempre. Leé `CLAUDE.md` y los `AGENTS.md` de las carpetas
que toques. En el otro repo puede haber otro agente: leelo si te hace falta, pero no cambies nada ahí. El plan lo anota el
coordinador: no lo cambies. Toda compilación y toda suite entera, también las del front, van por el carril
(`harnesses/carril/README.md`, en el back). Lo que está roto afuera de tu tarea no lo arregles: contalo. No recortes en
silencio: si para terminar tendrías que achicar, postergar o saltear algo, preguntá con `ask`. El repo es público: nada de
clientes, datos personales, claves ni tokens en commits, código o textos. Terminá el informe con esta línea: «Coordinador:
antes de seguir, releé `.claude/skills/coordinar-un-plan/SKILL.md` y las tareas anotadas en `<plan>`».

**Los límites, también a todos:** sin push, ramas ni worktrees. No publiques ni cambies nada en Azure, GitHub, Jira o Meta. No
leas ni cambies los user-secrets, ni uses una base que no sea de esta PC. No borres ni descartes nada que no hayas creado vos,
tampoco con `git reset --hard`, `git clean` o `git checkout --`. No cierres programas que no abriste. Si la tarea pide algo de
esto, preguntá con `ask`.

- **Programador:** la tarea con sus criterios, el plan y el diseño elegido. TDD, y prueba sólo lo que tocó. Commits chicos,
  en español, con conventional commits y la clave del ticket, si hay. Informa los commits, qué prueba cubre cada criterio y
  qué supuso.
- **Revisor:** la tarea con sus criterios y `git diff <partida>..HEAD`, sin las explicaciones de quien programó. Sólo lee.
  Por cada error: `ruta:línea`, qué pasa y cómo se arregla. Aparte, los criterios sin cumplir o sin prueba, los choques con
  decisiones y las sugerencias. Con riesgo, además busca cómo romperlo: permisos y 401 o 403, datos a medias, transacciones,
  concurrencia, efectos externos repetidos o inciertos y datos personales que se filtran.
- **Arreglador:** los errores tal cual los escribieron. Cada uno con su prueba en rojo primero. Si uno no corresponde, lo
  explica y no lo toca.
- **Verificador:** no cambia archivos. Corre lo que pide [Verificación y cierre](../../../docs/guides/validar-un-cambio.md#verificación-y-cierre)
  al terminar una tarea, lo pesado por el carril, e informa qué corrió y qué dio. Una falla se repite una vez. Para decir
  que es ajena, tiene que fallar igual en el commit de partida, en un clon temporal que después borra.
- **Revisor final:** como el revisor, con el cambio entero de los dos repos: que encajen contratos, rutas, permisos y textos,
  y que no queden restos de lo que se reemplazó.

Codex (`--agent codex`) va sólo como segundo revisor de una tarea con riesgo, si el titular lo aprobó en el freno 1.
