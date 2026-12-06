# 0001. Transacción explícita por caso de uso

**Estado:** Aceptada, 2026-09-26; implementada el 2026-09-27.

**Origen:** decisión D1 del plan de estandarización revisado el 2026-09-26, que sale del code review del 2026-09-26. Se aplicó en la Etapa 1, cerrada el 2026-09-27 (commits `40d7669` a `4681d2e`), y el mismo día `0513c8a` sumó las escrituras de cuentas: `IUnitOfWork` quedó con un solo método, `ExecuteInTransactionAsync`, y lo hacen cumplir `TransactionBoundaryTests` (quién recibe la unidad de trabajo, quién abre el límite y quién guarda) y las escrituras que lanzan fuera de un límite (los locks, `IUserRepository`, `IRoleRepository` y la integración de Identity; hoy `ISignInService`). El contexto que sigue describe el estado anterior.

## Contexto

El code review encontró **dos formas de guardar**:

- los servicios de Application guardan con `IUnitOfWork.SaveChangesAsync`;
- `UserManager` y `RoleManager` guardan solos en cada llamada, porque los stores de Identity autoguardan (`AutoSaveChanges`).

Además, el límite transaccional de un caso de uso no se ve en el servicio:

- cuando un repositorio toma un lock (`pg_advisory_xact_lock`), abre una transacción, y `UnitOfWork.SaveChangesAsync` la confirma después;
- `RoleRepository` abre y confirma su propia transacción;
- sin un lock previo, un caso de uso que hace dos escrituras de Identity puede quedar a medias: la primera ya está guardada cuando falla la segunda.

## Decisión

Cada caso de uso que escribe tiene **una sola transacción, explícita y abierta desde el servicio**, con `IUnitOfWork.ExecuteInTransactionAsync`. Identity sigue autoguardando, pero adentro de esa transacción.

El diseño concreto (la firma con `CommitPolicy`, por qué una transacción ajena o anidada lanza en lugar de reutilizarse, y cómo un caso de uso pide con `CommitPolicy.OnAnyResult` que un `Result` fallido igual persista un intento) está en [backend.md, Una sola forma de guardar](../architecture/backend.md#una-sola-forma-de-guardar).

## Consecuencias

- El límite transaccional se lee en el servicio y hay uno solo por caso de uso. Si falla la segunda escritura de Identity, se deshace también la primera.
- La transacción explícita formaliza lo que ya hacían los locks: los repositorios dejan de abrir su propia transacción y exigen la del caso de uso. El orden de los locks no cambia (primero los contactos, después la cuenta), porque de él dependen los tests de concurrencia de WhatsApp.
- `SignInManager` (bloqueo e intentos fallidos), el `SecurityStamp` y el `ConcurrencyStamp` se comportan igual que antes, porque Identity sigue guardando como hasta ahora.
- Sigue vigente la regla de `AGENTS.md`: cada servicio define expresamente cuándo guarda, incluidos los errores que tienen que persistir intentos o el consumo de un código.
- La migración es de riesgo alto: se pasa un servicio por vez y se corre la suite de integración completa después de cada uno.

## Alternativas descartadas

- **Apagar `AutoSaveChanges` en los stores de Identity** y guardar todo con `IUnitOfWork.SaveChangesAsync`. Cambia el comportamiento de `SignInManager` (bloqueo, intentos fallidos), del `SecurityStamp` y del `ConcurrencyStamp`: el riesgo de regresión es alto.
- **Dejar las dos formas de guardar.** Es el problema que encontró el code review: que un caso de uso sea atómico depende de que algún repositorio haya tomado un lock antes.

## Enmiendas

**Enmienda (2026-09-28, decisión P3 = B del usuario en la Etapa 7):** el seed de arranque también guarda en un límite, y es la única excepción con nombre a "solo un punto de entrada de un caso de uso abre el límite". `DatabaseSeeder` (`Infrastructure/Persistence/Seed`) recibe `IUnitOfWork` y corre `ExecuteInTransactionAsync` con `OnSuccess`: adentro toma el advisory lock `seed:database` y siembra los roles, los ajustes y OpenIddict. El motivo: el seed corre al arrancar en cada réplica (ADR 0006), así que tiene que ser atómico (un fallo no deja roles sin el cliente `web` ni una fila de ajustes suelta) y ponerse en fila entre réplicas, y eso es justo lo que da el límite. No es un caso de uso: no tiene contrato en `Interfaces/Services` ni un `Result` de negocio, sus errores son excepciones y el trabajo devuelve `Result.Success()` solo porque el límite pide un `Result`. Darle un contrato en Application para que entrara en la regla general habría inventado un caso de uso que ningún controller llama. `TransactionBoundaryTests` lo permite por nombre en `Only_use_case_entry_points_receive_the_unit_of_work` y `Only_use_case_entry_points_run_a_unit_of_work`, y afirma que lo ve, así la excepción no queda vieja; el seed ya no tiene excepción en `Only_the_unit_of_work_saves_the_context`, porque ningún seeder guarda por su cuenta.

**Enmienda (2026-12-06, decisión del titular en AB-266): el coordinador de pasos.** Es un tipo de Application que no abre
un límite propio y corre en orden los de otro punto de entrada (sus pasos), con lo de afuera entre uno y otro: reservar,
llamar a Jira, a la IA, a Meta o a ARCA, y guardar lo que volvió. Así se reserva, se hace el efecto y se confirma, como
pide el [ADR 0018](0018-robustez-proporcional-al-efecto.md), cuando quien lo corre no es un host en segundo plano.
«Actualizar» de Soporte necesita la respuesta en el mismo pedido, y la clasificación y el robot de ARCA tienen su lógica en
Application. Condiciones:

1. **El que ordena no guarda:** no recibe `IUnitOfWork` ni corre `ExecuteInTransactionAsync`. Así lo que llama entre un paso
   y otro nunca queda dentro de una transacción, y un paso nunca se anida en otro.
2. **Cada paso abre un solo límite:** es el método público de un punto de entrada, o un contrato que lo corre, como el
   reintento del webhook de WhatsApp en otro scope.
3. **Cada paso deja un estado del que se puede seguir:** el siguiente vuelve a tomar la fila y comprueba que la reserva siga
   siendo suya, y lo incierto se consulta antes de repetir (ADR 0018).
4. **Se declara:** su módulo lo suma, con el motivo, a `StepCoordinators` de su aporte de arquitectura
   (`IModuleArchitectureContribution`).

`TransactionBoundaryTests` sigue los contratos: un límite ajeno es el método de un contrato cuya implementación abre uno en
su recorrido, propio o, a su vez, ajeno. La regla falla en tres casos:

- un tipo de Application sin límite propio corre más de uno en un método público y no está declarado;
- un tipo declarado ya no existe;
- un tipo declarado recibe o corre la unidad de trabajo.

Cuenta lugares de llamada, no ejecuciones, así que también se declara, con su motivo, quien reintenta la misma unidad (sólo
guarda un intento) y quien elige una por rama.

Un declarado puede no aparecer, porque sus pasos pueden ser de un módulo que no está instalado (la emisión sin ARCA), así que
de él se exige sólo que exista. La condición 3 queda para la revisión.

El test tampoco mira:

- lo que se llama desde otro tipo;
- los contratos genéricos y las implementaciones explícitas o anidadas, de las que hoy no hay ninguna;
- un tipo que abre su propio límite y además corre uno ajeno, antes o después del suyo. Anidarlo lanza al ejecutarse, y lo
  demás queda para la revisión. Hoy son ocho, casi todos escrituras en otro dueño por un puerto neutral (una captura, una
  propuesta, el motor de IA), que siguen la regla de su módulo.

Al escribir el test aparecieron trece, y la regla escrita decía que el webhook era la única excepción, sin un test que la
verificara:

- los dos de Soporte que lo hicieron visible;
- el webhook de WhatsApp;
- diez que ya estaban en ARCA, Formularios y WhatsApp: el robot y la constancia; la emisión, el efecto de las acciones de
  una regla, la biblioteca y la autoría; las respuestas de Flow, el documento, la planilla y la preparación de un documento
  recibido.

Se descartó pasar «Actualizar» y la clasificación a un host de Infrastructure, como los demás envíos: suma piezas y le suma
espera a «Actualizar», sin ganar nada para quien lo usa.
