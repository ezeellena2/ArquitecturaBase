# Pedido para Antigravity

Copiá desde la línea siguiente hasta el final. Está pensado para obtener una segunda opinión independiente.

---

Hacé una auditoría completa de calidad y limpieza de los dos repositorios hermanos `ArquitecturaBase` (backend) y `ArquitecturaBaseFront` (frontend). Trabajá módulo por módulo, incluyendo núcleo, código compartido, contratos y pruebas. Entregá un informe en español y un plan de limpieza por etapas. **Sólo diagnóstico y planificación. No modifiques el código, los tests del proyecto, la configuración ni los datos.**

## Independencia y preparación

1. No leas informes recientes de otros revisores ni planes de limpieza derivados de esas auditorías hasta haber cerrado tu propio diagnóstico. Registrá tus hallazgos antes de comparar. Leé las reglas vigentes de los repositorios, sus `AGENTS.md`, arquitectura, ADR, guías de validación y documentación funcional. Para Formularios respetá el alcance de `docs/plans/formularios/README.md`.
2. Informá el SHA de cada repo, la rama, el estado local resumido y las herramientas disponibles. Si hay cambios locales, preservalos. Trabajá sobre copias aisladas de los commits, con un índice Git funcional cuando los tests lo necesiten. Registrá finales de línea y separá la evaluación del trabajo en curso. No hagas checkout sobre los originales, ni stash, reset, ramas, commits, push o despliegues. Excluí los repositorios multitenant y privados.
3. No accedas a proveedores reales ni datos de producción. No envíes mensajes, no publiques resultados fuera del espacio local, no abras tickets y no reveles secretos. Usá dobles y datos sintéticos. Guardá sondas y archivos temporales fuera de los repositorios. Dejá solamente dos documentos nuevos, sin sobrescribir los de otras personas, uno en `docs/reviews/AAAA-MM-DD-antigravity-calidad.md` y el otro en `docs/plans/AAAA-MM-DD-antigravity-limpieza.md` del backend.

## Revisión

- Descubrí el inventario real antes de opinar. Cubrí dominio, aplicación, API, infraestructura, persistencia, identidad, usuarios, roles, configuración, trabajos, correo, archivos, caché, mensajería, avisos, AppHost y ServiceDefaults. Revisá todos los módulos opcionales, incluidos ARCA, IA, Formularios, Bases externas, Soporte, MCP y WhatsApp. En el front cubrí todas las carpetas de `src/features`, además de `app`, `auth`, `layouts`, `shared`, traducciones, estilos y arneses de prueba. Anotá cualquier módulo adicional que encuentres.
- Por área trazá al menos un caso real de punta a punta, desde la pantalla o el disparador hasta el guardado o efecto externo, y de vuelta al usuario. Revisá también rutas de error, permisos, cancelación, concurrencia y reintento. Identificá qué garantía comprueban los tests leyendo su cuerpo.
- Buscá código sin consumidor, duplicaciones reales y semánticas, dependencias innecesarias, nombres engañosos, complejidad accidental, responsabilidades mezcladas, contratos obsoletos, excepciones a reglas, configuración dispersa y sobreingeniería. Contrastá usos indirectos por framework, reflexión, DI, exportaciones, escenarios visuales, tests y consumidores externos. Nunca propongas borrar algo sólo por su tamaño o por una coincidencia de texto ausente.
- Revisá consultas por fila, proyecciones, índices y orden estable, límites, uso de memoria, caché e invalidación, transacciones, locks, idempotencia, recuperación de trabajos, costos y caídas de terceros. Considerá los 30 criterios de `docs/guides/revisar-arquitectura.md` y distinguí lo observado hoy de las reservas con varias instancias o gran volumen. Indicá las mediciones que faltan.
- En el front analizá el grafo de imports y exports, estado y efectos de React, suscripciones, temporizadores, consultas en reposo, duplicación de UI, estados vacíos, conflictos 409, esperas 429, red y 5xx, borradores, foco, accesibilidad, idiomas, fechas y números. Contrastá DTO, OpenAPI, ejemplos exportados y validadores reales. Revisá la correspondencia entre lo que ofrece la interfaz y lo que permite el servidor.
- Medí archivos y líneas por módulo separando producto, tests, migraciones, generados y herramientas. Explicá cómo calculaste cada métrica y qué no prueba. Buscá fallas de integración entre áreas aunque cada pieza pase sus pruebas.
- Intentá refutar cada hallazgo. Seguí al llamador y al consumidor, buscá topes previos, índices, validaciones, transacciones, permisos y decisiones deliberadas. Para los de mayor impacto, verificá el escenario con una prueba aislada y un control positivo cuando sea viable. Separá defecto demostrado, riesgo condicional, deuda de mantenimiento y falso positivo. No inventes problemas para llenar la tabla.

## Comprobaciones y entrega

Usá controles existentes y de sólo verificación. Respetá el carril de la máquina y la rutina de `docs/guides/validar-un-cambio.md`. Verificá build sin advertencias, unitarios de Domain y Application y ArchitectureTests. En el front, TypeScript sin emitir, lint y tests focalizados. Si se justifica, probá la integración afectada con dobles o entorno local aislado. No dupliques la corrida completa diaria. No actualices snapshots, instales herramientas en el repo ni silencies avisos. Si una comprobación no se puede ejecutar, explicá exactamente qué queda sin comprobar.

El informe debe incluir resumen ejecutivo, inventario y cobertura por módulo en ambos repositorios, hallazgos ordenados por impacto, evidencia de lo que funciona, descartes, comandos y resultados con cantidades y limitaciones. Cada hallazgo tendrá identificador, área, gravedad, confianza, archivo y línea, escenario reproducible, efecto, contraprueba, solución mínima, esfuerzo y prueba de aceptación. Agrupá los síntomas de una misma causa.

El plan debe mapear todos los identificadores a etapas concretas con dependencias, riesgos, pruebas antes y después, criterios de cierre y estrategia de reversión. Separá arreglos de comportamiento de refactors. Reutilizá trabajo pendiente existente y evitá abstracciones preventivas. No ejecutes el plan.

Al terminar el análisis independiente, si encontrás la auditoría de Codex, agregá una sección de contraste al informe. Indicá coincidencias, discrepancias con evidencia, hallazgos nuevos y diferencias de commits. No tomes sus conclusiones como autoridad. Cerrá con los tres primeros cambios que priorizarías, los enlaces a tus dos documentos y una comprobación de que no alteraste código ni trabajo ajeno.
