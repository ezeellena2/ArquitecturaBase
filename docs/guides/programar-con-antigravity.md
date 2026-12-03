# Programar con Antigravity

Antigravity, el IDE de Google con Gemini, programa de a una las subtareas que diseña un chat de Claude. Sólo carga el
`AGENTS.md` de la raíz del espacio de trabajo, así que lo demás de esta guía lo tiene que abrir a mano antes de
programar. Esta guía es el pedido de arranque. Cada subtarea de Jira trae después lo suyo: qué hacer, qué tests escribir
primero y cómo verificar.

## 1. Leé antes de tocar nada

En este orden, y enteros:

1. **Las reglas:** el `AGENTS.md` de la raíz de cada repositorio que vas a tocar, `ArquitecturaBase` y, si la subtarea
   es del front, `ArquitecturaBaseFront`.
2. **Las premisas:**
   - las [premisas de la plantilla](../architecture/premisas-de-la-plantilla.md), fila por fila;
   - las secciones del [backend](../architecture/backend.md) que nombra la subtarea;
   - en el front, además, `docs/architecture.md`, `docs/guides/premisas-de-desarrollo.md` y
     `docs/guides/mensajes-y-estados.md` de ese repositorio.
3. **Todos los `AGENTS.md` del camino** de cada archivo que vas a crear o cambiar, desde la raíz hasta su carpeta,
   aunque la subtarea nombre sólo algunos.
   - Están en el [mapa de instrucciones](../architecture/mapa-de-instrucciones.md); para listarlos,
     `Get-ChildItem -Recurse -Filter AGENTS.md`.
   - Por ejemplo, para un servicio de Soporte: `AGENTS.md`, `src/ArquitecturaBase.Application/AGENTS.md` y
     `src/ArquitecturaBase.Application/Modules/Helpdesk/AGENTS.md`.
   - Para su test: `tests/AGENTS.md`, `tests/ArquitecturaBase.Application.UnitTests/AGENTS.md` y
     `tests/ArquitecturaBase.Application.UnitTests/Modules/Helpdesk/AGENTS.md`.
   - Un `CLAUDE.md` que sólo dice `@AGENTS.md` no agrega nada.
4. **Lo que se decidió:** la regla del área en `docs/features/`, y la sección del plan y el ADR que nombra la subtarea.
   Lo decidido no se discute ni se cambia.
5. **El diseño,** si hay pantalla: el documento de `../ArquitecturaBaseFront/docs/design/` que nombra la subtarea y las
   imágenes de sus tableros.
   - Las imágenes están en `.artifacts/antigravity/<fase>/` de `ArquitecturaBase`, una carpeta que Git ignora (por
     ejemplo, `.artifacts/antigravity/soporte-fase-6/SO61-A.png`).
   - El documento manda; la imagen muestra cómo se ve. Los lienzos de claude.ai son privados: no los abras.
6. **Cómo se valida un cambio:** [validar un cambio](validar-un-cambio.md).

Antes de escribir código, contá en el chat, en pocas líneas, qué `AGENTS.md` leíste, qué reglas de ellos aplican a esta
subtarea y qué vas a hacer. Si algo de la subtarea choca con una regla o con lo decidido, o si falta un diseño, frená y
preguntá: no lo resuelvas a tu manera.

## 2. Las premisas que no se negocian

Están completas en las fuentes de arriba. Éstas son las que más se rompen:

- **Producto genérico.** Nada nombra a un cliente ni a un rubro: un pedido se resuelve con una capacidad general y
  configurable. Los repositorios son públicos: no van datos personales, tokens ni secretos.
- **Las capas.**
  - Domain no tiene dependencias y Application no usa EF ni ASP.NET.
  - EF vive sólo en Infrastructure.
  - El núcleo no nombra a los módulos opcionales (`Modules/<Módulo>`).
  - Lo verifican los tests de arquitectura.
- **Un caso de uso** es controller → interfaz de servicio → servicio → repositorio, lector o integración. Sin handlers,
  `ICommand`, repositorio genérico ni Minimal APIs de negocio. Los mapeos se escriben a mano.
- **Guardar:** `IUnitOfWork.ExecuteInTransactionAsync` una sola vez por método público que escribe.
- **Los errores.** Las reglas devuelven `Result`. Los errores se declaran en `<Entidad>Errors`, con su código y su texto
  en `Errors.resx` y `Errors.en.resx`. Una excepción es un bug.
- **Los efectos fuera del sistema** (Jira, correo, archivos) van fuera de la transacción y sin duplicar. Lo incierto se
  resuelve antes de repetir ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)).
- **Permisos, nunca roles.** Cada ruta está en el inventario y tiene su test.
- **Fechas, logs y textos.**
  - Las fechas salen de `TimeProvider` y van en UTC.
  - Los logs usan `[LoggerMessage]`, sin datos de personas.
  - Los textos que ve el usuario van en español rioplatense con voseo, con su par en inglés.
- **El front** usa las piezas de `shared/ui`, sin inventar otras, y no lleva leyendas. Manda el diseño registrado.
- **TDD donde hay lógica:** el test en rojo primero. **El build va sin advertencias.**

## 3. Cómo trabajar

- Una subtarea por vez, en el orden de su ticket. Hacé sólo lo que pide; si algo de afuera está roto, contalo al
  final.
- No recortes en silencio: si para terminar tendrías que achicar o postergar algo de lo que pide, frená y avisá.
- Antes de crear una pieza nueva, buscá el patrón que ya existe y copiá su forma.
- Otras sesiones trabajan a la vez en el mismo checkout. No cambies de rama, no hagas `stash`, `reset` ni `checkout` de
  archivos y no toques lo que no es tuyo.

## 4. Verificar

- **Back:**
  - `dotnet build ArquitecturaBase.slnx`, sin advertencias;
  - con `dotnet test --project tests/<Proyecto>/<Proyecto>.csproj`, enteros, `ArquitecturaBase.Domain.UnitTests`,
    `ArquitecturaBase.Application.UnitTests` y `ArquitecturaBase.ArchitectureTests`;
  - de `ArquitecturaBase.Api.IntegrationTests`, lo que cambió (necesita Docker).
- **Front:**
  - `npx tsc -b`, `npm run lint` y `npx vitest run` de los archivos que tocaste;
  - si cambia una pantalla, `npx playwright test src/test/visual/<spec>`, con `--update-snapshots` sólo para las
    escenas nuevas o cambiadas a propósito.
- Mostrá en el chat la salida de cada comando. Si algo falla, arreglalo o contalo, y nunca digas que pasó sin haberlo
  corrido.

## 5. Cerrar

- Commits chicos en español, con conventional commits (`feat(soporte): …`) y la clave de la subtarea, en `main`, sin
  ramas ni push.
- Sólo tus archivos: `git add <rutas>` y `git commit -- <rutas>`, nunca `git add -A` ni `git commit -a`. Si el
  `git diff` de un archivo que tocaste muestra cambios que no son tuyos, no lo commitees: avisá.
- Terminá con lo que hiciste, los commits, las pruebas que corriste y lo que quede pendiente. Los tickets los mueve el
  chat que revisa.
