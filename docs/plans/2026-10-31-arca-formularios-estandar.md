# ARCA y trámites relacionados desde la app, el asistente y WhatsApp

Plan del 31/10/2026 ampliado el 18/12/2026. El objetivo es que una persona pueda pedir un trámite en sus palabras, completar los datos que faltan y obtener el documento o saber exactamente qué paso queda a cargo de ella. Cada operación se habilita para las empresas, ambientes y canales donde se haya verificado.

**Para empezar hoy**, seguí la [primera prueba con CUIT personal](2026-12-18-arca-homologacion.md). El primer resultado buscado es una factura de prueba recuperable con su PDF y una nota de crédito asociada. Después repetí con un cliente representado y otro certificado en un laboratorio independiente.

## Qué servicios de ARCA entran

| Si querés saber… | Dónde está el detalle | Resultado a obtener |
| --- | --- | --- |
| Cómo empezar con tu cuenta | [Homologación, paso por paso](2026-12-18-arca-homologacion.md) | Certificado personal, dos autorizaciones, prueba propia y representada, diagnóstico |
| Qué se puede automatizar | [Catálogo, facturación y pagos](2026-12-18-arca-catalogo.md) | Mapa de servicios, método, requisitos, faltantes y restricciones de acceso |
| Cómo completar una venta, un traslado o una liquidación | [Agro y SENASA](2026-12-18-arca-agro.md) | Flujos diferenciados por especie, operación y organismo, con prueba positiva y rechazo |
| Cómo pedirlo por texto, audio, foto o PDF | [Asistente y WhatsApp](2026-12-18-arca-asistente.md) | Repreguntas, revisión, continuidad entre canales, confirmación, archivo y recuperación |
| Qué construir primero y cómo demostrarlo | [Entregas y pruebas](2026-12-18-arca-entregas.md) | Dependencias, tareas, responsables por función, casos de aceptación y salida |

### Punto de partida

Las seis etapas originales están programadas. La [regla de ARCA](../features/arca.md), los [formularios](../features/formularios.md) y la [guía de configuración](../guides/configurar-arca.md) describen lo existente. Quedan abiertas las [pruebas con cuentas reales](verificacion-y-produccion.md#arca-homologación-y-cuentas-reales). El [estudio anterior](integraciones/estudio-2026-10-22.md) y la [procedencia](../history/README.md#cierre-del-2026-11-26) explican las decisiones previas.

- **Conexión.** Certificado nuevo por pedido de la app, delegación guiada y robot opcional. Una conexión por instalación, un ambiente por vez. La CUIT que firma puede diferir de la del emisor. Importar P12 queda como evaluación independiente, sin dependencia con la primera prueba.
- **Padrón y facturación.** Constancia, datos de la empresa, puntos de venta, facturas A, B y C, nota de crédito total, numeración, conciliación y PDF con QR. El formulario puede circular por WhatsApp. WSFEv1 recibe importes e IVA agrupado. El detalle se conserva para el PDF.
- **Conversación.** Los recorridos existentes de carga y asistencia tienen límites en la selección por inicial y los renglones de Factura. Hay que resolverlos antes de prometer que un audio termina en una factura. Un PDF adjunto puede ser una consulta, un original a guardar o una fuente para un borrador.
- **Cobertura nueva.** Exportación, turismo, ampliación de comprobantes internos, ciclos de crédito, registros recibidos, pagos, familias sectoriales y trámites externos se describen como propuestas. La existencia de un manual o de un servicio web no prueba que el contribuyente tenga acceso.

### Qué significa cubrir un trámite

1. **Identificar.** Separar venta, recepción, consulta, emisión, traslado, liquidación, declaración y pago. Si se piden varios efectos, mostrar la lista y sus dependencias.
2. **Resolver acceso.** Identificar instalación, usuario, empresa, representado, servicio, permiso, canal y ambiente. Declarar si el recorrido es directo, asistido en portal, sujeto a convenio o pendiente de investigación. Nunca pasar a producción por falta de datos de prueba.
3. **Preparar.** Recuperar sólo opciones autorizadas. Leer adjuntos con permiso, conservar procedencia y pedir lo mínimo pendiente. Recalcular con reglas de la aplicación y tablas vigentes. Una corrección debe invalidar los campos que dependían del valor anterior.
4. **Revisar.** Mostrar organismo, empresa, ambiente, contraparte, importes, documentos vinculados y consecuencias. Pedir confirmación inequívoca por cada acto externo y volver a verificar permisos y versión al ejecutarlo.
5. **Resolver el resultado.** Distinguir rechazo, resultado incierto, aceptación con observaciones, documento autorizado pendiente de PDF y entrega pendiente. Un reenvío del mensaje o del PDF no vuelve a emitir. Si el paso es externo, solicitar la constancia y marcar qué se pudo validar.
6. **Seguir.** Consultar, corregir, ajustar, anular, recibir o cerrar según el organismo. Registrar el vínculo con la operación previa. Un paso posterior fallido no deshace uno ya autorizado.

Por ejemplo, «guardá esta factura y prepará el pago» implica archivar el original, identificar el documento, validar si corresponde y preparar otra tarea. No se genera una venta ni se informa «pagado» por haber leído un importe. «Traslado y venta» puede requerir documentación sanitaria, transporte y liquidación por separado. Cada resultado conserva su organismo y su identificador.

## Lo que sigue

El orden recomendado permite probar un caso completo temprano y avanzar con las altas externas que demoren.

| Orden | Trabajo | Condición para pasar |
| --- | --- | --- |
| 1 | Prueba personal H01–H03 y representación H04, con los [arreglos verificados](2026-12-18-arca-entregas.md#arreglos-de-la-verificación-del-2012) V1 a V5, en paralelo con inventario de accesos | Diferenciar certificado válido, servicio autorizado y operación comprobada |
| 2 | Archivo de comprobantes recibidos, constatación WSCDC y primera venta conversacional | Un original recuperable sin duplicado y una única factura por pedido confirmado |
| 3 | Factura E y T en recorridos distintos. En paralelo, iniciar prueba de liquidaciones y estudio de acceso a SENASA | Un caso propio de cada servicio, su recuperación y el rechazo esperado, aislados por perfil |
| 4 | Notas y otros comprobantes, crédito MiPyME, remitos, granos, otros regímenes y trámites asistidos de pago | Matriz completa del servicio elegido y comprobación de los pasos posteriores |
| 5 | Servicios condicionados, aduana, organismos y demás catálogo, por habilitación acreditada | Cada operación con evidencia de acceso, derivación oficial o bloqueo documentado |
| 6 | Piloto por empresa y operación, ampliación progresiva | Revisión funcional, fiscal y técnica, observabilidad, asistencia y prueba de recuperación |

### Alcance y ubicación de cada cambio

La ampliación solicitada incluye investigar y planificar todos los sectores. Desde el 26/12/2026 el [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md) acota la restricción de AB-145: los servicios oficiales de ARCA de un sector van en la base, apagados, y cada uno se puede quitar solo. Una regla exclusiva va al repositorio privado según el [ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md). Evitar nombres de empresas en ejemplos, pruebas, código, archivos y capturas.

Cada familia de ARCA se incorpora por separado según el [ADR 0025](../decisions/0025-familias-de-servicios-arca.md). SENASA y las entidades de pago conservan sus propias identidades y autorizaciones. El asistente utiliza [acciones declaradas](../decisions/0034-acciones-del-asistente.md) y los mismos casos de uso que las pantallas. Un procedimiento sin acceso automático conserva preparación, guía, seguimiento y archivo siempre que tenga sentido.

El plan se aplica por instalación. No depende del traspaso multitenant ni supone una CUIT comercial común. La alternativa compartida necesita antes el aislamiento de credenciales descrito en el [ADR 0027](../decisions/0027-delegacion-guiada-arca.md).

### Cómo mantener el plan

Al cerrar una entrega, registrar versión del manual y del contrato, método ejercitado, ambiente, perfil anónimo, canal, resultado y referencia privada de prueba. Separar evidencia simulada, homologación externa y producción. Consolidar lo implementado en su área y lo pendiente en [verificación](verificacion-y-produccion.md). Retirar porciones terminadas según la [auditoría documental](../guides/auditar-documentacion.md).
