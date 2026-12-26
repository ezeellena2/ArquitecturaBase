# ADR 0057: los servicios oficiales de ARCA de un sector van en la base, apagados

## Estado

**Aceptada**, 2026-12-26, por el titular (AB-428). Decidió que lo oficial de ARCA va en la base, apagado, y que el cálculo propio de cada
empresa va en su carpeta privada. Los demás puntos aplican a ese caso reglas que ya regían. Acota AB-145 y complementa el
[ADR 0025](0025-familias-de-servicios-arca.md). Sin programar: rige desde la primera familia de un sector.

## Contexto

Desde el 2026-11-30 el producto no es de ningún rubro (AB-145). ARCA tiene servicios que usa una sola actividad, como las liquidaciones y
las cartas de porte del campo, y la [hoja de ruta](../plans/2026-10-31-arca-formularios-estandar.md) los incluye. Había que resolver dónde
van antes de programar el primero.

El trámite lo define ARCA y es el mismo para todas las empresas que lo hacen. Lo que cambia de una empresa a otra es cómo calcula lo que
declara.

## Decisión

1. **Lo oficial de ARCA va en la base pública,** aunque lo use un solo sector: el trámite, sus datos, sus controles y sus tablas, tal como
   los publica ARCA. Es una capacidad reutilizable, así que el [ADR 0048](0048-codigo-propio-de-cada-empresa.md) no cambia.
2. **El cálculo propio de una empresa va en su carpeta privada:** cómo llega a un precio, sus premios y descuentos o el formato de sus
   planillas. La base no conoce esa cuenta. Cómo se conectan las dos partes se define con el primer caso.
3. **Cada trámite entra por separado, como una familia del ADR 0025,** con su propio diseño. Usa sólo `Connection`, y sus tablas y catálogos
   son suyos. Si dos familias necesitan la misma tabla con los mismos códigos, se resuelve con ese caso, sin armar antes una común.
4. **Apagado quiere decir sin elegir.** No hay un interruptor nuevo: cada empresa ya elige qué servicios usa, y sólo los elegidos se
   autorizan, se prueban y muestran sus pantallas. Una conexión que ya existe no suma nada sola. El alta de una conexión, en cambio, hoy
   marca todos los servicios instalados: la primera familia de un sector agrega a su definición (`ArcaInstalledService`) que arranca sin
   marcar, y el alta la respeta, con su prueba.
5. **Se puede quitar sola,** con la sección «Una familia sola» de [quitar ARCA](../guides/quitar-arca.md). `ArcaFamilyBoundaryTests` exige
   declararla y controla que ni `Connection` ni otra familia la nombren.
6. **El sector queda adentro de su familia.** El núcleo, las demás familias, los ejemplos y los datos de prueba generales siguen sin nombrar
   una actividad, y nada nombra a una empresa.
7. **Sólo ARCA.** SENASA y los organismos de las provincias quedan afuera: tienen otra identidad y otro acceso, y cada uno necesita su
   propia decisión antes de programarse.

## Consecuencias

- Las empresas de un mismo sector comparten el trámite, y un cambio de ARCA se corrige una sola vez.
- La base suma código, pruebas y manuales que la mayoría no usa. Una empresa de otra actividad ve el servicio en la lista de ARCA, sin
  elegir.
- AB-145 sigue igual para todo lo demás.
- El orden lo sigue dando la hoja de ruta. Esta decisión no adelanta ninguna familia.

## Alternativas descartadas

- **Todo lo de un sector en la carpeta privada.** Cada empresa del mismo sector repetiría el mismo trámite oficial, y cada cambio de ARCA
  habría que hacerlo en todas.
- **Un módulo opcional por sector.** Un módulo no puede usar a otro, así que la conexión con ARCA tendría que duplicarse o ir al núcleo.
- **Dejar esos trámites afuera de la app.** Quien los necesita los seguiría haciendo aparte.
