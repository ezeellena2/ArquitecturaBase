# Revisar y validar un cambio

Esta rutina vale para la plantilla, sus proyectos derivados y ambos repositorios. Complementa
la [arquitectura del backend](../architecture/backend.md), la
[del front](../../../ArquitecturaBaseFront/docs/architecture.md) y las reglas del área afectada.
Una suite verde respalda las garantías que comprueba; la coherencia y la necesidad del diseño
también requieren revisar el código. Para revisar un desarrollo entero contra los 30 criterios de
calidad (que no se mezclen los pedidos, varias copias, volumen, terceros, seguridad, datos, lo que ve
el usuario y operación), seguí [revisar la arquitectura de un desarrollo](revisar-arquitectura.md).

## Antes de programar

1. Leé los `AGENTS.md` de todos los ámbitos afectados y sus fuentes canónicas. Revisá el estado
   de Git y delimitá el pedido sin sobrescribir cambios anteriores o de otras sesiones.
2. Buscá el recorrido y las piezas existentes que resuelven una necesidad equivalente. Roles
   es la referencia del backend; `shared`, los layouts y los tokens lo son para las piezas comunes
   del front. Identificá qué se reutiliza y dónde pertenece cada responsabilidad nueva.
3. Una abstracción, dependencia o mecanismo nuevo se justifica por una necesidad actual y un
   consumidor real. No crear infraestructura futura, capas por simetría, copias locales de una
   pieza común ni contratos, permisos o estados del producto por suposición. Las decisiones
   nuevas se explicitan; un cambio de arquitectura requiere ADR y fuentes actualizadas.
4. **El producto es genérico** (decisiones del usuario del 2026-10-31 y del 2026-11-19): la plantilla es una
   plataforma para muchas empresas. Si el pedido puede resolverse con una capacidad reutilizable, se agrega desde
   el primer caso y se configura por instalación. Cuando la regla, integración o pantalla es exclusiva, va a la carpeta
   de la empresa en el repositorio privado ([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md), 2026-12-15).
   Para distinguir ambos casos, identificá qué cambia entre instalaciones y qué puede expresarse con datos.
   Un ejemplo genérico del pedido («el alta de usuario», «cargar transportistas») es un caso de
   una regla: se diseña la regla para los casos parecidos (crear, editar, eliminar) y el tablero muestra varios, como
   las acciones del [ADR 0034](../decisions/0034-acciones-del-asistente.md); los motores para armar procesos son la
   propuesta del [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md). Lo genérico no es
   infraestructura por las dudas: la capacidad resuelve el pedido real, con los nombres del negocio en general. Ni el
   código, ni los textos, ni los datos de ejemplo, ni los tests, ni las capturas nombran a un cliente o a sus sistemas;
   como los repositorios son públicos, tampoco los commits ni la documentación. Tampoco es de un rubro (decisión del
   usuario del 2026-11-30): el sistema es el mismo para todas las empresas, y ni el código, ni los ejemplos, ni los datos
   de prueba se escriben para una actividad. La excepción son los servicios oficiales de ARCA de un sector, cada uno
   dentro de su familia y apagado ([ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md), 2026-12-26). De los
   clientes se habla sólo para desplegar: cada empresa tiene su instalación y su base, que en Azure y en GitHub
   llevan el nombre corto del cliente (aclarado el 2026-11-30).
5. **Una regla de negocio ajustable va a Configuración** (2026-11-21): un tope, un plazo, un cupo o una espera que un
   administrador querría cambiar va a la configuración de su dueño, con su valor por defecto, y no a una constante. Lo
   que fija un proveedor o una norma y lo técnico quedan en el código
   ([detalle](../architecture/backend.md#reglas-de-negocio-en-configuración-2026-11-22)).
6. **Entre opciones técnicas, la más correcta** (2026-11-11): la atómica, con la integridad en la base y sin estados a
   medias, aunque cueste una migración o más pruebas. Si exige apartarse de una regla, la excepción queda acotada a ese
   caso y escrita en la regla, nunca en silencio. La robustez de los efectos fuera del sistema sigue el
   [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md).

## Durante el desarrollo

- Aplicá TDD donde hay lógica: primero un test que falle por el comportamiento faltante,
  después la implementación. Elegí el nivel que observe la garantía, sin reproducir el algoritmo.
- Conservá contratos reales, límites de capas y reglas de permisos, transacciones, concurrencia,
  errores, caché y datos sensibles que correspondan al cambio.
- Cuando una regla común pueda comprobarse automáticamente, agregá o ampliá su control con
  casos permitidos, infracciones deliberadas y revisión de los consumidores productivos. No
  relajar una regla ni agregar una exclusión amplia para hacer pasar una implementación.
- Una pantalla compone las piezas aprobadas y conserva sus estados, idioma y accesibilidad.
  Las pantallas nuevas mantienen su tablero y elección previos; esta rutina no los reemplaza.

## Revisión del cambio

Revisá el diff contra el pedido y las fuentes vigentes. Cada pieza debe tener una responsabilidad
clara en su ubicación y depender sólo de lo permitido. Buscá duplicación, caminos alternativos de
guardado o transporte, complejidad sin consumidor y código que sólo oculta una falla. Conservá los
cambios ajenos al desarrollo. Las decisiones implementadas se consolidan en su fuente y las
instrucciones y el mapa se actualizan cuando cambia una responsabilidad.

La revisión también cubre lo que los tests no demuestran. Por ejemplo, `TransactionBoundaryTests`
cuenta a lo sumo un límite por método público, pero no comprueba que cada método que escribe abra
uno ni ve uno repetido en un bucle. Los tests visuales con HTTP simulado no acreditan persistencia
ni proveedores reales.

### Antes de cerrar: lo que más se repite en las revisiones

Estos errores aparecen una y otra vez en [`docs/reviews/`](../reviews/). Contestá las preguntas que
apliquen al cambio:

1. **Tablero:** ¿comparé la pantalla con su tablero elemento por elemento (textos, estados, vacíos,
   320 px) y anoté cada diferencia aceptada?
2. **Textos:** ¿cada texto que toqué sigue siendo cierto sin datos, con un filtro sin resultados, sin
   permiso y después de un error, y nombra la causa y la salida reales?
3. **Errores en pantalla:** ¿400, 403, 409, red o 5xx y 429 tienen un solo dueño y un solo aviso,
   conservan lo escrito y sólo ofrecen reintentar lo que se puede reintentar? ¿El foco queda en un
   control visible al cerrar, apagar o sacar uno?
4. **Datos al día:** después de cada escritura, ¿se invalidan todas las consultas que muestran el dato,
   también en otras páginas?
5. **Ofertas:** ¿cada botón, ítem u oferta usa la misma condición con la que el servidor la acepta
   (permiso, elegibilidad, tipo)?
6. **Fallas:** ¿cada falla nueva tiene su clase y su test? Una permanente no se reintenta para siempre,
   una transitoria espera, una anterior al envío no queda incierta y una esperable es 4xx, no 500.
7. **Topes y costo:** ¿cada tope sale de un solo lugar que respetan todas las capas (una constante si es técnico,
   la configuración de su dueño si es una regla de negocio) y se mide antes de cargar o de pagarle al proveedor? Con
   el máximo permitido, ¿cada lectura está acotada en SQL, sin una consulta por fila?
8. **Uno malo no frena al resto:** si un elemento es inválido, enorme o falla siempre, ¿se excluye
   sólo ese, con su motivo?
9. **Lo que ya existe:** ¿anda con los datos que ya hay (sellados, dados de baja, eliminados, de otro
   tipo)? ¿Un blanco viaja como ausente o null sin borrar lo guardado, y guardar sin cambios no
   escribe ni sube la revisión?
10. **Tests que ven la falla:** ¿cada test falla si saco el arreglo? ¿Cubre 403, 409, red y el
    máximo, con datos de forma real (y PostgreSQL si hay SQL), y crea y limpia sus propios datos?
11. **El mismo error en otro camino:** ¿lo busqué en los demás caminos y llamadores, y corrí los tests
    de todos los consumidores de lo que cambié?
12. **Contrato y documentos:** ¿cada cuerpo nuevo, también los 4xx, está exportado y el guard estricto
    del front lo acepta tal cual? ¿Cada guía o regla que toqué dice lo que hace el código final? Si
    hay migración, ¿el `Down` no pierde datos y el snapshot quedó sin `\r`?
13. **Lo que se quita:** si el cambio reemplaza o saca un comportamiento, ¿busqué que ya no quede, por su
    texto (mensajes, textos del front, tests, documentos y comentarios) y no sólo por el nombre del
    símbolo?

## Verificación y cierre

Mientras se programa se prueba sólo lo que se tocó, y todo junto se comprueba una vez, en GitHub, al subir (decisión del
usuario del 2026-12-24, [ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md#enmiendas)).

- **Backend, en cada corte y al terminar una tarea:** el build sin advertencias y las clases de tests de lo que cambió,
  con `--filter-class`: unitarias, de arquitectura y, si cambió una ruta, una consulta o el guardado, de integración. Si
  tocaste una guía, también `InstructionChainSizeTests`. No se corren proyectos de tests enteros.
- **Front:** `tsc`, `lint` y los tests que el cambio afecta: `npx vitest related --run <archivos tocados>` elige los que
  importan esos archivos, directa o indirectamente. Si cambió una pantalla, sus escenas visuales
  (`npx playwright test <spec>`), con revisión de capturas y recorrido en el navegador. Dos casos piden la suite entera en
  la misma tarea: si se tocó la configuración o el arnés de los tests (`vite.config.ts`, `src/test/setup.ts`,
  `src/test/mocks`, `package.json`), `npm run test`; si se tocó una pieza compartida (`src/shared/ui`, `src/index.css`),
  `npm run test:visual`, porque cambia capturas de muchas pantallas. Lo que toca `src/shared` hace que `related` elija
  buena parte de la suite: eso va por el carril.
- **Arnés de calificación:** está fuera de la solución y GitHub no lo compila. Si el cambio toca el asistente o el
  [arnés](../../harnesses/assistant-qualification/README.md), la tarea lo compila y corre su `--self-test`.

**Con varias sesiones a la vez, lo pesado va por el [carril](../../harnesses/carril/README.md)**, de a una
corrida por vez en toda la PC y en segundo plano: compilar la solución, `dotnet test` de un proyecto entero,
la integración, `vitest` y Playwright completos, los arneses y las bisecciones, con
`pwsh -NoProfile -File harnesses/carril/carril.ps1 -- <comando>`. Lo liviano va libre: una clase, un archivo,
`tsc`, `oxlint`.

**La corrida completa la hace GitHub** con el push a `main`
([`deploy.yml`](../../.github/workflows/deploy.yml)): compila todo y corre los unitarios, arquitectura, la integración, el
lint y los tests del front y las capturas, repartidos en varias máquinas. No se repite en esta PC, ni antes ni después de
subir. Un desarrollo se cierra cuando lo incluye una corrida de GitHub en verde, y sin ella no se publica. Lo que se usa
desde el celular (cámara, toque, fotos sobre una red lenta) se prueba además una vez en un teléfono real, con
[probar en el celular](probar-en-el-celular.md). Si levantaste Aspire, terminá con `aspire stop`; los servidores de pruebas
también deben cerrarse.

**Si GitHub falla:** se corrige antes de publicar, se repite acá sólo lo que falló, con `--filter-class` o el test del
front, y lo confirma la corrida del push siguiente. Vale la última en verde; las intermedias no se registran ni se
discuten entre chats. Un test que falla solo junto con los demás es un problema de aislamiento de datos del test, no de
la app.

**La documentación va una vez, al cerrar el plan,** y no en cada tarea. La excepción es un `AGENTS.md` que el cambio deja
falso: se corrige en el mismo commit. Una tarea se revisa aparte sólo si toca datos, permisos o efectos fuera del sistema.

Un aviso inesperado del arnés se investiga. No silenciar consolas, quitar handlers estrictos,
aumentar tolerancias ni actualizar capturas solo para obtener verde. Si no se resuelve en el momento,
queda una línea en la deuda del plan.

**Un commit por ticket.** Cada commit lleva la clave de su ticket en el mensaje (`(AB-123)`) y sólo los
archivos de ese ticket; un desarrollo largo se parte en cortes, un commit por corte. Un commit que junta
varios tickets o archivos ajenos («avances») deja a Jira sin evidencia y a la revisión sin cómo atribuir
el arreglo. Al cerrar, el comentario del ticket nombra sus commits.

La entrega explica, en proporción al cambio:

- **Cambio y encaje:** comportamiento resultante, responsabilidad y patrón existente utilizado;
  motivo de cualquier pieza o dependencia nueva.
- **Pruebas:** qué se corrió y su resultado final, y qué se probó a mano o con servicios reales.
- **Pendientes:** alcance sin verificar y hallazgos conocidos, con fuente y criterio de cierre.

## Clasificar un hallazgo

| Tipo | Cómo reconocerlo | Cómo cerrarlo |
| --- | --- | --- |
| Bug funcional | Un comportamiento o efecto contradice el contrato del producto. | Reproducirlo, agregar la regresión y comprobar la corrección. |
| Desvío de arquitectura | El código viola una frontera o ubicación vigente, aunque funcione. | Corregir su responsabilidad/dependencia y agregar un control cuando sea verificable. |
| Problema del arnés o entorno | Avisos, simulaciones incompletas o cierre de procesos de prueba; la causa debe confirmarse. | Diagnosticar sin alterar producto para compensar el entorno; repetir el escenario y verificar limpieza. |
| Organización del desarrollo | Cambios acumulados o alcance difícil de atribuir. | Revisar por funcionalidad y consolidar en cambios/commits chicos, conservando trabajo previo. |

La clase del hallazgo no indica por sí sola su gravedad ni el esfuerzo. Un aviso de tests no prueba
un bug del producto, y un desvío estructural puede afectar mantenimiento o seguridad según su caso.
Los pendientes se registran en `docs/plans`, separados de las reglas permanentes.
