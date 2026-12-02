# Traspaso 20 · 02 · El bot de desarrollo y Jira

El 29/11 el titular pidió un «bot» que haga cada paso de un desarrollo:
1. tomar el ticket;
2. detallar las tareas y pasarlo a En curso;
3. programar y pasarlo a En revisión;
4. que otro agente revise y se arregle lo necesario;
5. que otro publique y verifique.

Lo quiere fuera de su PC, porque va a ser trabajo en equipo: alguien crea el ticket en Jira y el resto sale solo, con tres
frenos en los que decide una persona. Se diseñó conversando, un tema por vez, y quedó programado y armado en Jira el
mismo día. El piloto se cerró esa noche (sección 8).

**Las fuentes**, que mandan sobre este resumen:
- el plan, con las decisiones BD1 a BD11, los agentes, el costo y las tareas T1 a T9, retirado el 2026-12-02
  ([procedencia](../../history/README.md#bot-de-desarrollo-2026-12-02));
- el [ADR 0035](../../decisions/0035-bot-de-desarrollo-en-github-actions.md);
- la [guía](../../guides/bot-de-desarrollo.md), para pedirle trabajo, seguirlo e intervenir;
- las reglas de su carpeta, [`.github/bot/AGENTS.md`](../../../.github/bot/AGENTS.md);
- los workflows `bot-planificar.yml`, `bot-programar.yml` y `bot-seguimiento.yml`.

**Commits.** Backend:
- `5b80dd7f`, las tareas en el tablero AB;
- `b0aa2882`, el plan;
- `c1a5454f`, el bot;
- `16685de6`, los agentes sin credenciales;
- `56c4604e`, BD9;
- `de49465d`, BD10;
- `dd152075`, `8a3b61b3` y `0e8def2c`, Jira armado y las reglas activas.

Está en GitHub desde el 29/11, con `0e8def2c`.

## 1. Jira como tablero de las tareas (desde el 27/11)

- **Dónde.** El espacio **AB** (ArquitecturaBase, tablero 2, Kanban gestionado por el equipo) está en el sitio de Jira del
  titular, el mismo de tu **KAN** (tablero 1).
- **Cómo se armó.** Tiene nueve épicas por área:
  - AB-1, Producción y despliegue;
  - AB-2, Núcleo e identidad;
  - AB-3, Formularios;
  - AB-4, WhatsApp;
  - AB-5, IA;
  - AB-6, ARCA;
  - AB-7, Front y diseño;
  - AB-8, Privacidad;
  - AB-9, Propuestas por decidir.

  Los primeros tickets salieron del índice de planes y de cada comprobación pendiente de `verificacion-y-produccion.md`,
  con el enlace a su fuente. Las etiquetas son `prueba-a-mano`, `decision`, `desarrollo`, `deuda`, `celular`, `arca-real`,
  `antes-del-despliegue`, `volumen-real`, `meta`, `diseno` y `bug`. Los traspasos al multitenant no tienen ticket.
- **La regla.** Desde el 27/11, el `CLAUDE.md` del repo la fija así:
  - al empezar, terminar o descubrir un trabajo, el chat mueve, cierra o crea su ticket con el conector de Atlassian,
    además de actualizar `docs/plans`;
  - un ticket nuevo lleva su épica, sus etiquetas y el enlace a su fuente en `docs/`.
- **Lo que hay que saber del sitio:**
  - el conector de Atlassian no crea espacios: AB se creó con `POST /rest/api/3/project` desde el navegador del titular,
    con su sesión iniciada;
  - los tipos de ticket son Epic, Tarea, Historia, Feature, Error y Subtask;
  - las transiciones no se llaman como el estado: «Por hacer» (11), «En curso» (21), «In Review» (31, que lleva a «En
    revisión») y «Listo» (41, que lleva a «Finalizada»);
  - Jira traduce los nombres al idioma de cada cuenta, así que el bot usa los ids.

## 2. Cómo trabaja

```text
Ticket principal (AB-123), asignado al bot; lo mueven las personas y el bot
  Tareas por hacer → Para planificar → Plan por aprobar → En curso → En revisión → Finalizada
                     una persona       el bot dejó        una persona   el bot abrió   una persona unió el PR
                     lo pide           el plan            lo aprueba    los PR         y probó a mano en dev

Subtareas (AB-124, AB-125…), las mueve el bot
  Tareas por hacer → En curso → En revisión → Finalizada
                     programa    revisa y       verifica
                                 arregla
```

1. **Planificar.** Alguien crea el ticket en AB (una Tarea o un Error) contando el problema con sus palabras, se lo asigna
   a la cuenta del bot y lo pasa a «Para planificar». Jira avisa a GitHub, y el planificador lee el ticket, el código
   y las reglas. Después:
   - comenta el plan en el ticket y crea una subtarea por corte, en orden;
   - cada subtarea es del back o del front, y lleva `riesgo` si toca datos, permisos o efectos fuera del sistema;
   - si hace falta un ADR o tocar `docs/`, esa es la primera subtarea;
   - al terminar, deja el ticket en «Plan por aprobar».
2. **Freno 1: aprobar el plan.** Una persona lo pasa a «En curso». Si quiere cambiarlo, lo devuelve a «Para planificar» con un
   comentario, y un planificador nuevo lo rehace con esos comentarios.
3. **Programar.** Las subtareas van en orden. Por cada una:
   - el programador trabaja con TDD;
   - el revisor la mira, a fondo si tiene `riesgo`;
   - el arreglador hace hasta dos vueltas, si hace falta;
   - el verificador corre lo que pide `AGENTS.md` al terminar una tarea.

   Todo queda en la rama `bot/AB-<n>`. Al terminar abre un PR por repo y pide la suite completa del back y del front.
4. **Freno 2: unir el PR.** Con la marca `bot/suite-completa` en verde, una persona lo revisa, lo aprueba y lo une. Unirlo
   publica en Azure dev. Cuando dev ya tiene lo unido, el bot lo comenta y le pone `bot-en-dev`.
5. **Freno 3: la prueba a mano en dev.** Si anda, la persona pasa el ticket a «Finalizada». Si algo falla, lo devuelve a
   «Para planificar» con el motivo.

El bot frena también si una revisión choca con una decisión confirmada (`bot-pregunta`), si aparece una pantalla sin
tablero (devuelve el ticket pidiéndolo) o si una subtarea agota sus dos vueltas (`bot-trabado`, con un resumen). Un
ticket frenado lo retoma una persona.

## 3. Las decisiones del titular (BD1 a BD11)

| # | Decisión | Por qué |
| --- | --- | --- |
| BD1 | Tres frenos: aprobar el plan (y su ADR, si lo pide), unir el PR y la prueba a mano en dev. No frena entre subtareas | Cada subtarea ya pasa por revisión y tests; frenar en cada una tendría a alguien esperando para decir «seguí» |
| BD2 | Seis agentes, cada uno de cero: planificador, programador, revisor, arreglador, verificador y verificador de dev. Hay revisor en todas las subtareas | Un agente que arrastra su historial cuesta más; un revisor que no ve las explicaciones del programador busca de verdad |
| BD3 | Corre en GitHub Actions y lo dispara Jira | Tiene que andar sin una PC prendida ni un chat abierto |
| BD4 | Sólo el bot trabaja en ramas: una por ticket, con su PR. Los chats del titular siguen en `main` | Es el cambio más chico; si otras personas programan a mano, se pasa a que todos trabajen con PR |
| BD5 | Se maneja moviendo tarjetas, con dos columnas nuevas: «Para el bot» y «Plan por aprobar» | Una columna muestra la cola y pide un gesto claro; una etiqueta se dispara sin querer |
| BD6 | Dos vueltas de arreglo por subtarea, sumando las de la revisión y las de los tests; después, `bot-trabado` | Con una frena por lo que un segundo intento resuelve; con más da vueltas en círculo |
| BD7 | Opus 5.5 en todos los agentes, con menos esfuerzo en los dos verificadores | El programador es casi todo el gasto, y uno menos capaz necesita más vueltas |
| BD8 | El piloto es la fecha al pie del visor de fotos (O21), y el bot frena también después de la primera subtarea. Después, un piloto del back con datos o permisos, y recién entonces la fase 1 de Soporte | Prueba la cadena con algo chico, ya dibujado y visible en dev |
| BD9 | Los agentes usan la suscripción del titular (`claude setup-token`), no una clave de la API. Las reglas de Jira disparan sólo si la tarjeta la movió el titular | Pagar por consumo en cada desarrollo era caro. Anthropic piensa la suscripción para el uso individual: si otras personas le piden trabajo, se pasa a la API |
| BD10 | El bot usa un token de Jira de la cuenta del titular, y cada comentario empieza con «[Bot de desarrollo]» | Una cuenta aparte suma una licencia del plan Standard |
| BD11 | Con más de una subtarea, antes de abrir los PR, una revisión final mira el cambio entero, back y front juntos. Lo que encuentra va a una subtarea de arreglo por repo, hasta dos vueltas; si quedan errores, frena el ticket (29/11, después del piloto) | Nadie miraba si el back y el front encajan ni si el ticket quedó cumplido entero, y CodeRabbit no revisa los PR del bot en una cuenta personal |

Después se sumaron BD12, cuatro reglas de OpenSpec para los pedidos de los agentes, y BD13: las columnas son de todos y
disparan el bot sólo con el ticket asignado a su cuenta de servicio, sin credenciales; «Para el bot» pasó a llamarse «Para
planificar» (2026-12-01). El detalle está en el [ADR 0035](../../decisions/0035-bot-de-desarrollo-en-github-actions.md#las-decisiones-del-titular).

**Un cambio al armarlo.** El plan queda en un comentario de Jira, no en un archivo de la rama. El planificador sólo lee,
que es más barato y no puede romper nada.

## 4. Cómo quedó armado

| Pieza | Dónde | Qué hace |
| --- | --- | --- |
| Orquestador | `.github/bot/` (`bot.mjs`, `config.mjs`, `lib/`, `prompts/`) | Lee y mueve Jira por REST, prepara la rama, llama a cada agente con su pedido y guarda el estado del bot en la propiedad `ab-bot` del ticket. Tiene 84 tests, con dobles de Jira, GitHub y los agentes, y git real en carpetas temporales |
| Planificar | `bot-planificar.yml` | En Ubuntu, una hora como mucho |
| Programar | `bot-programar.yml` | Una corrida por subtarea, encadenadas. Tiene tres trabajos (abajo). La subtarea corre en Windows si es del front, como las capturas de referencia, y en Ubuntu si es del back, que tiene Docker. Cuando no quedan subtareas, abre los PR |
| Seguimiento | `bot-seguimiento.yml` | Cuando termina `deploy.yml`, marca los PR con el resultado de la suite o avisa que dev ya tiene lo unido. No llama a agentes |
| Suite completa | `deploy.yml` con `ticket` y `frontend_ref` | Prueba la rama del front del ticket desde la rama `bot/AB-<n>` del back, en su propio grupo (`suite-<ticket>`), sin guardar el paquete ni publicar: nunca deja una corrida que se pueda promover a un cliente. Se llama «Suite completa AB-n» |

- **Cada agente es la CLI de Claude Code** (`claude -p`, con versión fija), no `claude-code-action`. Así todos los pasos de
  un ticket comparten la rama, y el orquestador decide qué se imprime. La llamada:
  - `--model claude-opus-5-5`;
  - `--effort` alto, y bajo en los verificadores;
  - `--max-turns` de 40 a 150;
  - `--permission-mode dontAsk`, con sólo las herramientas de su rol;
  - `--json-schema`, para el resumen que le devuelve al orquestador;
  - el pedido, por la entrada estándar.

  Cada agente arranca con las reglas del repo (`CLAUDE.md` y `AGENTS.md`) y su pedido, y no ve lo que pensaron los demás:
  lo que pasa de uno a otro queda en la rama, el plan y los comentarios.
- **Los comentarios y las movidas de Jira las hace el orquestador**, con el resumen de cada agente: no gastan tokens y no se
  olvidan. Uno corto por agente en su subtarea:
  - el commit y los tests del programador;
  - los hallazgos del revisor, con el nivel;
  - lo que corrigió el arreglador;
  - lo que corrió el verificador.

  En el ticket principal quedan el plan, los PR y el estado de dev.
- **Jira dispara con `workflow_dispatch`.** Las reglas de automatización del espacio, «Bot · Planificar» y «Bot · Programar»,
  usan «Enviar una solicitud web» (POST) contra
  `https://api.github.com/repos/ezeellena2/ArquitecturaBase/actions/workflows/<workflow>/dispatches`, con
  `{"ref":"main","inputs":{"ticket":"{{issue.key}}"}}` y un token fino del titular marcado «Oculto». Ese token sirve sólo
  para este repo y sólo con Actions en escritura. Con `repository_dispatch` habría hecho falta uno que además puede empujar
  código. El bot vive en el back y escribe en los dos repos con su App de GitHub.
- **Un ticket programándose por vez:** el grupo `bot-programar` de GitHub y la marca `programming` del estado del bot. Los
  demás se planifican y esperan su turno, porque dos tickets a la vez chocan en las migraciones y en los archivos
  compartidos.
- **Los topes:** dos vueltas por subtarea, hasta 8 subtareas por ticket (más es otro ticket) y una corrida de GitHub por
  subtarea, porque un trabajo corta a las 6 horas.

## 5. La seguridad: ningún agente junto a una credencial

Los dos repos son públicos y un agente corre comandos. Lo pidieron las dos revisiones adversariales del armado:

- **Tres trabajos en máquinas distintas.** En una misma máquina, un agente con Bash podría leer las credenciales de los otros
  pasos o cambiar lo que corre después (`$GITHUB_ENV`, `$GITHUB_PATH`, un proceso que queda vivo). Por eso «Bot ·
  Programar» se parte en:
  - `elegir`, con Jira y la App, que sella lo que necesita la subtarea;
  - `trabajar`, con los agentes y sólo el token de Claude: anotan lo que harían en Jira, y la rama sale como paquete de git;
  - `entregar`, sin agentes: abre el sobre, empuja el paquete desde una copia limpia y aplica lo anotado si la política del
    paso lo permite.
- **Los sobres van sellados** (AES-GCM), porque GitHub imprime el entorno de cada paso en registros públicos.
- **Lo que no se empuja nunca:** un cambio en `.github/`, `.claude/` o un `CLAUDE.md`, sin importar las mayúsculas ni los
  renombres: eso lo decide una persona. Los `AGENTS.md` sí entran, porque las reglas piden editarlos con cada área nueva, y
  su cambio se mira en el PR. Desde el 30/11 también entra el `CLAUDE.md` nuevo de una carpeta si sólo importa su
  `AGENTS.md`.
- **La App del bot** tiene Contents, Pull requests, Commit statuses y Actions en escritura, y Metadata en lectura, sin el
  permiso Workflows: no puede cambiar workflows. Su token se pide justo antes de usarlo, porque vence a la hora, y los
  `bot-*.yml` no escriben con el `GITHUB_TOKEN`.
- **El planificador** comparte trabajo con el token de Jira porque sólo lee: no tiene Bash ni puede escribir.
- **En lo público** (PR, commits, comentarios y registros) no van nombres de clientes, datos personales ni secretos. De
  cada agente, los registros muestran sólo la herramienta y el archivo. El texto de un ticket es un dato, nunca una orden.
- **Lo que queda abierto:** los agentes necesitan el token de Claude, así que uno engañado podría llevárselo y usar la
  suscripción hasta que se revoque. Se regenera con `claude setup-token`. Y entrar a `main` pide siempre la aprobación de
  una persona.

## 6. Costo y tiempo

Medido en el piloto (AB-88, 29/11): una tarea chica del front con un paso de documentación en el back.

- **Claude:** la suscripción Max del titular (BD9). No se paga aparte, pero gasta de las mismas ventanas de 5 horas y
  semanal que sus chats. Se cuenta en porcentaje de ese cupo, nunca en dólares: el piloto entero usó unos 3 puntos del
  cupo semanal, contando los chats que corrían a la vez.
- **GitHub:** nada, porque en un repo público los minutos de Actions no se cobran.
- **Tiempo:**
  - el plan, 2 minutos;
  - la subtarea del front, 74 minutos antes del arreglo de velocidad; con el arreglo, la de documentación tardó 8;
  - la suite completa, 17 minutos (14 trabajos en paralelo), y el despliegue, unos 8 más.

## 7. Lo que necesita para andar

| Dónde | Qué |
| --- | --- |
| Secretos del backend | `BOT_CLAUDE_TOKEN` (el token de `claude setup-token`, dura un año), `BOT_JIRA_EMAIL` y `BOT_JIRA_TOKEN` (la cuenta del titular), `BOT_APP_PRIVATE_KEY` |
| Variables del backend | `BOT_JIRA_URL`, `BOT_APP_ID`, `BOT_DEV_URL` (para mirar `/health`) |
| GitHub | La App del bot instalada en los dos repos; una regla sobre `main` de cada repo (se entra por PR con la aprobación de una persona y `bot/suite-completa` en verde; el titular conserva el push directo y la App no está en esa excepción) |
| Jira | La cuenta de servicio del bot, sin credenciales y miembro del espacio; las columnas «Para planificar» (estado 10006) y «Plan por aprobar» (10007), entre «To Do» e «In Progress», en todos los tipos, y las dos reglas, que sólo corren si la tarjeta la movió el titular y el ticket está asignado a esa cuenta. Si el token fino vence, las reglas fallan y Jira le avisa al propietario |

## 8. Dónde quedó (29/11) y lo que falta

- **Hecho:**
  - el bot en el repo (T4), con sus reglas, la guía y el ADR (T5);
  - Jira armado (T2), con las columnas y las dos reglas activas, validadas desde Jira: GitHub respondía 404 porque los
    workflows todavía no estaban subidos, lo que confirma que el token autentica;
  - las credenciales (T1): la App, `BOT_CLAUDE_TOKEN`, `BOT_JIRA_TOKEN`, el token fino de las reglas y, desde la tarde
    del 29/11, `BOT_JIRA_EMAIL`.

  El push de `0e8def2c` subió todo a GitHub y publicó en dev, en verde (corrida 46298675060).
- **El piloto 1 con O21 (T6), cerrado el 29/11:** el plan de AB-88 con dos subtareas (AB-122 en el front y AB-123 en la
  documentación del back), un comentario por agente, los dos PR con la suite completa en verde, unidos con merge commit, y
  la prueba en dev. En el camino arregló cinco cosas,
  cada una con su test; están en el plan.
- **El revisor final del ticket entero (BD11, T9):** lo pidió el titular después del piloto y quedó programado esa noche,
  sin subir. Lo prueba el primer ticket con más de una subtarea.
- **Falta:**
  - la regla de `main` de cada repo (T3): al 29/11 ninguno de los dos tiene protección;
  - el piloto 2, del back con datos o permisos (T7);
  - la fase 1 de Soporte (T8), que antes registra su diseño en `docs/design` del front.
- **Lo que confirmó el piloto:** «Enviar una solicitud web» llama a GitHub con el token oculto. Quién mueve una tarjeta
  no se limitó: las reglas disparan sólo si la movió el titular. Los registros públicos muestran de cada agente
  sólo la herramienta y el archivo, y una corrida de `main` sigue llamándose por su commit.
- **Para después del piloto:**
  - que una suite roja vuelva sola al arreglador;
  - volver a revisar lo que cambió el arreglador en una subtarea con `riesgo`;
  - programar el back y el front en paralelo cuando no dependen entre sí;
  - los cinco ajustes chicos que dejó el piloto, en el plan.

**Lo que se descartó:**
- **Un workflow de Claude Code en la PC del titular:** corre en su PC y desde un chat.
- **`claude-code-action` como agente:** crea su propia rama y no deja decidir qué se imprime.
- **Las tareas programadas en la nube de Claude:** dejan el código en una rama `claude/…`, actúan con la identidad de quien
  las creó y están en prueba.
- **Claude Agent for Jira, de Atlassian:** pide Rovo y una clave de la API, y sólo hace la parte del programador. Se puede
  volver a evaluar como pieza del programador.

## Para el multitenant

Cae en la tanda 1, en «Forma de trabajo y reglas del usuario» (tu `AGENTS.md`, tus reglas de trabajo y tus skills): es una
herramienta de desarrollo, no una funcionalidad del producto.

- **El tablero.** El tuyo es KAN, en el mismo sitio de Jira. Las dos columnas van en KAN, con sus ids (los estados no se
  comparten entre espacios: `STATUS_IDS` cambia), y las dos reglas en la automatización de KAN. El bot escucha sólo al
  espacio de su repo.
- **Tu forma de trabajo es por etapas,** con el contrato primero en los dos repos, Back y Front en paralelo, la integración
  y la `/puerta`. El bot de acá programa un ticket por vez, con subtareas en fila. Para una etapa entera conviene un
  ticket por corte, o esperar a que el bot programe back y front en paralelo (queda para después del piloto).
- **Tus reglas ya coinciden** en lo central:
  - primero el tablero (el bot devuelve el ticket que cambia una pantalla sin tablero elegido);
  - la revisión adversarial según el riesgo;
  - sólo Diseño cambia el lienzo, y ningún agente del bot lo toca.
- **La misma suscripción:** si el bot corre en los dos repos, los dos gastan de las ventanas del titular. Pesa en cuándo
  conviene armarlo allá (la pregunta 95, en [06](06-preguntas.md)).
- **Tus repos son privados (P7).** Lo que acá es gratis o está disponible porque los repos son públicos allá cambia:
  - los minutos de Actions se cobran, y las subtareas del front corren en Windows;
  - la regla de `main` con aprobación y una marca obligatoria, y los environments con revisor, dependen del plan de GitHub
    para un repo privado: verificalo en la documentación de GitHub;
  - lo que acá se cuida porque los registros son públicos (los sobres sellados, nada sensible en los registros) sigue
    valiendo.

  Es la pregunta 96.
- **No es código para copiar** (tu decisión 18), pero es una herramienta, no tu producto. Que se reuse el orquestador o se
  arme uno propio lo decide el usuario con la pregunta 95.
