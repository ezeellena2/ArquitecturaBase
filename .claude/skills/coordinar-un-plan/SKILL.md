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
   cada agente» van enteros en cada pedido, y vos cumplís los mismos: sólo subís y publicás con su «sí» del freno 2.
3. `git fetch` y `git status` en los dos repos. Un cambio sin commit que no hicieron tus agentes es de otra sesión: no lo
   toques, contáselo y esperá. Si en GitHub hay commits que acá faltan, traelos con `git pull --rebase`, y otra vez antes del
   revisor final.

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
| Hasta cuatro agentes a la vez | Uno solo que escriba, contando los dos repos y los otros chats del titular |
| Seguir con `send` al que ya terminó | Un agente nuevo para corregir y otro para revisar. `send` y `reply` son para el que está trabajando |
| Encadenar tareas con `--deps` | Cada una la lanzás vos, después de leer el informe de la anterior |
| Elegir la máquina y anotar `Placement:` si es otro proyecto | Siempre esta PC, con `--environment local`: no hay nada que elegir ni anotar |

## Los tres frenos

En cada uno le escribís en palabras simples, hacés una sola pregunta y terminás el turno. Un «sí» vale sólo para lo que le
mostraste, y su apuro no saltea ninguno.

| Freno | Qué le mostrás | Qué espera su «sí» |
|---|---|---|
| 1. El plan | Las tareas en orden; el árbol de archivos (ya está, nuevo, se muda); cuántas tablas, tareas de fondo y variables de entorno se crean y por qué; y qué supusiste | Cualquier agente que escriba |
| 2. Subir | Qué cambia para la gente, qué quedó afuera, qué dieron las pruebas y qué va a notar cada instalación | El push y la publicación |
| 3. La prueba a mano | Los pasos de a uno, con lo que tiene que ver en cada uno. No cargues datos por él | Dar el plan por cerrado y mover su ticket |

También frenás si falta el tablero elegido de una pantalla (se dibuja y se elige antes de esa tarea), si algo choca con una
decisión tomada, si un agente quiere achicar lo pedido o si después de dos vueltas de arreglo quedan errores.

Si pregunta cómo viene, contestale en tres líneas qué tarea va, qué falta y qué necesitás de él.
`orca.exe orchestration worker-list` dice quién está trabajando.

## El recorrido

1. **Planificar.** Lo hacés vos, leyendo el plan, `docs/features`, `docs/decisions` y los `AGENTS.md` de las carpetas. Cada
   tarea es de un solo repo, entra en unos 150 pasos, deja el repo andando y trae sus criterios, «cuando…, entonces…», cada
   uno con su prueba. Marcá con **riesgo** las que tocan datos, permisos o efectos fuera del sistema. Freno 1.
2. **Cada tarea, en orden.** Anotá el commit de partida (`git rev-parse HEAD`) y lanzá al programador. Después va el
   revisor, también en las tareas chicas, y al final el verificador, cuando el revisor no deja errores: así las pruebas no se
   corren dos veces. Los errores de cualquiera de los dos van a un arreglador, y el arreglo hace el mismo camino: revisor y
   verificador. Hasta dos vueltas por tarea.
3. **Entre tareas.** Compará el informe con `git log` y `git diff --stat`, y anotá el avance en el plan, en un commit propio.
4. **Con todas hechas.** Si hubo más de una, un revisor final mira el cambio entero, back y front juntos. Un verificador
   compila el arnés de calificación y corre su `--self-test`: es lo único de la corrida completa que no hace GitHub. Freno 2.
5. **Subir.** Con el skill `publicar-en-azure`, en todas las instalaciones de clientes. El resto de la corrida completa la
   hace GitHub con el push: no la repitas acá. Freno 3.
6. **Cerrar.** La documentación que pide `AGENTS.md` y el ticket del plan, si tiene. Uno nuevo, sólo si el titular lo pide.

- Si el back cambió un contrato, el programador del front trae los ejemplos exportados antes de empezar.
- Una falla ajena confirmada no se arregla dentro de la tarea, pero contásela enseguida al titular: con una prueba en rojo
  GitHub no arma el paquete, así que se arregla aparte, antes de subir.

## Qué le decís a cada agente

```powershell
orca.exe orchestration worker-start --environment local --worktree path:<carpeta del repo> --agent claude --task-title 'Tarea 1 de 4, programar' --spec-file <archivo>
```

El pedido va en un archivo de la carpeta temporal y se entiende solo, porque el agente no ve este chat. Después de lanzarlo,
terminá el turno: Orca te despierta cuando el agente termina o pregunta.

**A todos:** trabajás en `<repo>`, en `main`, en la carpeta de siempre. Leé `CLAUDE.md` y los `AGENTS.md` de las carpetas
que toques. Lo que está roto afuera de tu tarea no lo arregles: contalo. No recortes en silencio: si para terminar tendrías
que achicar, postergar o saltear algo, preguntá con `ask`. El repo es público: nada de clientes, datos personales, claves ni
tokens en commits, código o textos. Terminá el informe con esta línea: «Coordinador: antes de seguir, releé
`.claude/skills/coordinar-un-plan/SKILL.md` y las tareas anotadas en `<plan>`».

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
