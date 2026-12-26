# Procesos que hoy se cargan a mano

Propuesta del 2026-11-19, **sin programar**. Junta los procesos que las empresas cargan a mano (en papel, en planillas, en un
bot de WhatsApp, en otro sistema de gestión o retipeando en el ERP) y las capacidades genéricas que le faltan a la plataforma
para que cada empresa los arme sola, a mano o con la IA. Sale de un relevamiento en empresas que usan el mismo ERP. Desde el
2026-11-15 la lista está congelada hasta la prueba integral: esto se piensa ahora y se programa después. Ya está decidida una
parte, las [acciones del asistente](#acciones-del-asistente), en el [ADR 0034](../decisions/0034-acciones-del-asistente.md).
El 2026-11-30 el plan dejó de ser de un rubro (AB-145): el mapa y los ejemplos sirven para cualquier empresa.

**En espera desde el 2026-12-26, por decisión del titular (AB-40, cerrado).** Queda como una lista de ideas, sin un orden fijo: cada
capacidad se hace cuando una empresa la pida, con su ticket y su diseño. Estas ya tienen su lugar:

- **C1,** varios ítems de un mensaje: AB-152, después de [ordenar el motor](2026-12-17-ab-352-herramientas-del-asistente.md#el-orden).
- **C2,** confirmar en el chat: hecha, en los formularios marcados «Conversando con el asistente» (AB-338).
- **C3,** el alta de una persona, y las demás [acciones del asistente](#acciones-del-asistente): AB-352, que reúne AB-41 y AB-392.
- **C8,** las [notificaciones](#c8-notificaciones): tienen tableros y esperan que el titular elija. No tienen ticket.
- **C11,** preguntar por los datos: AB-352.
- **C15,** los catálogos desde la base de la empresa: AB-351.

## Lo que decidió el usuario

No se vuelve a preguntar (2026-11-19):

- **Nada por cliente.** No se hacen formularios ni desarrollos para una empresa: cada cliente configura su negocio. Desde el
  2026-12-15, lo exclusivo de una empresa va en su carpeta privada ([ADR 0048](../decisions/0048-codigo-propio-de-cada-empresa.md)).
- **Si falta algo, se mejora la dinámica de la plataforma**, para que se pueda crear lo que cada negocio necesite.
- **Todo lo que hacen los otros sistemas importa**, porque la idea es que los clientes se pasen: otros sistemas de gestión,
  un bot de audio y las planillas que completan al ERP.
- **Cada proceso que hoy se carga a mano se automatiza** con un flujo sencillo de creación de datos.
- **Todo se puede hacer con la IA interna o a mano.** Cada capacidad nueva trae su editor y su propuesta por chat, en Inicio y
  por WhatsApp; la IA propone y una persona aprueba ([ADR 0024](../decisions/0024-ia-arma-formularios-y-catalogos.md)).
- **Ningún rubro** (2026-11-30): ni los procesos ni las capacidades se escriben para una actividad, y la biblioteca no trae
  paquetes por rubro (C16).

## De dónde sale

- Un relevamiento de noviembre de 2026 en empresas que usan el mismo ERP; sus datos no se guardan en el repo.
- Ese ERP no tiene API, es de escritorio y se carga en la oficina. Lo que no entra ahí vive en planillas, en otro sistema de
  gestión o en un bot de WhatsApp.
- Lo que mostraron sus listas está en la [hoja de ruta de catálogos](2026-10-21-catalogos-con-origenes-externos.md#dos-bases-reales-del-mismo-erp-2026-11-19).

## Qué hacen los otros sistemas

**Un sistema de gestión**, con app, web y API para terceros:

- órdenes de trabajo con dónde se hacen, los insumos con sus cantidades y totales, quién las ejecuta, la máquina y el
  depósito, con los estados pendiente, ejecutada y confirmada; se le mandan al contratista por WhatsApp;
- recorridas de control con fotos y el estado de lo revisado;
- zonas con su polígono, mapas con capas satelitales y una app que funciona sin conexión;
- el avance de cada trabajo contra lo planificado;
- lo guardado en cada lugar de almacenamiento: código, ubicación, salidas y un semáforo;
- lecturas de estaciones y sensores, con alertas;
- un catálogo de decenas de miles de productos comerciales con sus datos técnicos.

No guarda el stock ni la contabilidad.

**Un bot por WhatsApp:**

- quien está en la calle o en el depósito manda un audio o un texto y la IA lo convierte en un registro: movimientos entre
  ubicaciones, altas, bajas, consumos y lecturas;
- el bot confirma cada mensaje y deja corregir por WhatsApp;
- muestra cómo debería quedar cada ubicación y marca en rojo lo que no cierra;
- contesta consultas («¿cuánto se consumió en mayo?») y manda un resumen semanal con lo cargado, quién cargó y lo que está mal;
- tiene una web con las ubicaciones, la ficha de cada una, un mapa y el historial, y exporta a Excel.

No tiene API. También se usa para las entradas y salidas de un depósito, sin decir de qué depósito ni para qué orden.

**Las planillas y el ERP.** La planificación, el presupuesto, los controles de producción, los precios de varios proveedores y
los vencimientos se llevan en Excel o Google Sheets. Las órdenes, los remitos y las facturas se vuelven a tipear en el ERP.

## Mapa de procesos

✓ se arma hoy con formularios, catálogos y reglas. Las capacidades que faltan (C1 a C17) están en la sección siguiente.
Varios de estos procesos hoy se resuelven con pantallas hechas a medida para un cliente; la plataforma tendría que dejarlos
armar por configuración.

### Planificación y trabajos

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Plan de trabajo por ubicación: qué se hace, con qué y cuándo | Una planilla de muchas hojas | ✓ un catálogo de ubicaciones del período con sus campos; cargarlo en grilla y pasar de período: C4 |
| Presupuesto y costo por ubicación y período | Planillas | C10 y C12 |
| Contratos de alquiler o de servicio: cuotas y vencimientos | Planillas | ✓ un catálogo de contratos; el aviso antes de cada vencimiento: C8 |
| Orden de trabajo con su receta (insumos y cantidades) | Otro sistema, papel y retipeo en el ERP | ✓ renglones, cálculos y el PDF al aprobar; asignarla al contratista y cerrarla con lo real: C6, C9 y C14 |
| Parte diario: horas, combustible y avance | Papel | ✓ |
| Registro de un servicio: condiciones, consumo y producto usado | Papel | ✓ con ubicación y foto |
| Recorridas de control: problemas encontrados y su gravedad | Otro sistema | ✓ catálogo de problemas, foto, ubicación y aviso por umbral; el mapa de puntos: C13; de la recorrida a la orden: C7 |
| Avance de los trabajos | Otro sistema o planilla | ✓ el registro; el plan contra lo hecho: C10 |
| Lecturas de medidores y sensores | Bot de audio | ✓ con audio; confirmar en el chat, el resumen y consultar: C2, C8 y C11; estaciones automáticas: C15 |
| Combustible y mantenimiento de máquinas | Papel | ✓; el aviso por horas o fecha y el saldo: C8 y C10 |

### Producción y logística

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Ingresos de producción y su almacenamiento | Planilla en una carpeta compartida | ✓ el destino con una condición y el pallet con ubicación y foto; el saldo de cada pallet: C10; el pallet como opción: C7 |
| Control y salida de lo almacenado | Planilla u otro sistema | ✓; C7 y C10 |
| Producción sin vender y ajustes de la posición | Planillas | ✓ un formulario de ajuste; lo producido menos lo vendido: C10 y C15 |
| Pedidos de cupo de los clientes y su otorgamiento | Teléfono y la cabeza de quien otorga | ✓ el pedido; otorgar como un estado y avisarle al cliente: C3, C6 y C9; lo que falta otorgar: C10 |
| Turnos de carga recibidos y despachos: camión, patente, kilos y estado | Correo, WhatsApp y una planilla compartida | ✓ formularios; los estados de la carga y el turno que la origina: C6 y C7; la planilla de hoy: C4 |
| Plan de carga para el cliente | PDF del ERP mandado a mano por WhatsApp | Mandarle el documento a un contacto: C3 y C9 |
| Fletes: choferes, tarifas y liquidación | Planilla | ✓ catálogos con la tarifa; la liquidación: C12 y C14 |
| Conciliación de entregas con intermediarios y compradores | Planillas | C12 y C15 |
| Stock por lote de producción y órdenes de carga | Una herramienta casera | ✓ formularios; el saldo por lote: C10; la orden atada al pedido: C6 y C7 |
| Declaración mensual ante un organismo | Exportaciones del ERP, una planilla y la carga en un portal | Exportar con el formato del portal: C4 |

### Insumos y stock

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Entrada con remito | Bot de audio y retipeo en el ERP | ✓ el remito se lee y el vencimiento por lote es una pregunta; los ítems del remito: C1 |
| Salida de depósito para una o varias órdenes | Bot de audio | ✓ con el depósito obligatorio; repartirla entre órdenes: C7; el saldo: C10 |
| Transferencias, y lo comprado que sigue en el depósito del proveedor | Bot de audio y ERP | ✓; C10 |
| Conteo e inventario | Planilla | ✓; el ajuste contra el saldo: C10 |
| Stock con semáforos, mínimos y vencimientos | Exportación del ERP retocada a mano | C8, C10 y C12 |
| Equivalencias de nombres entre sistemas | Planilla propia | ✓ catálogos con código; los de otro sistema: C15 |
| Precios de varios proveedores | Planillas | ✓ un formulario de cotización con renglones; compararlos: C12 |

### Existencias por ubicación

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Movimientos entre ubicaciones, altas, bajas, compras, ventas y cambios de categoría | Bot de audio | ✓; existencias por ubicación y categoría: C10; varias categorías en un audio: C1 |
| Controles periódicos y su calendario | Bot de audio o papel | ✓; los recordatorios: C8 |
| Mediciones y controles puntuales | Papel | ✓ |
| Consumo de reservas | Bot de audio | ✓; C10 |
| Parte mensual de existencias | Planilla | C10 y C12 |

### Comercial

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Visita a clientes y su plan de compras | Nada o planilla | ✓; con el CRM, una actividad |
| Cotización a un cliente, con precio y stock | ERP y WhatsApp, a ojo | ✓ renglones, cálculos y PDF; el stock y el precio al día: C10 y C15 |
| Lista de precios y su envío a los clientes | Exportación del ERP retocada y mandada por WhatsApp o por correo | Un catálogo con precios desde el ERP: C15; mandarla sola: C8 |
| Avance de cada vendedor contra su objetivo | Nadie (lo piden por correo semanal) | C8 y C12 |
| Liquidación de comisiones | Listado del ERP retocado en Excel | C12, C14 y C15 |

### Administración y personas

| Proceso | Hoy se carga en | Con la plataforma |
| --- | --- | --- |
| Alta de cliente: CUIT, padrón y crédito | Papel y correo | ✓ con aprobación; validar la CUIT y completar desde el padrón: C14 |
| Devoluciones de cobranza de cada vendedor sobre sus cuentas vencidas | Excel por correo, que después se reimporta | Una tarea por cuenta para cada vendedor: C6; los saldos del ERP: C15 |
| Remitos y facturas de proveedores | Retipeo en el ERP | ✓ lectura de documentos; pasarlos al ERP: C15 |
| Préstamos bancarios y sus cuotas | Planilla y el cuadro de marcha en PDF | ✓ un catálogo de préstamos; las cuotas desde el PDF: C1; los vencimientos: C8 |
| Gastos en la calle y comprobantes | Papel | ✓ documentos por WhatsApp |
| Vencimientos de contratos, seguros y documentos | Planillas | C8 |
| Tablero de gestión y control del cierre de mes | Planillas o nadie | C6, C8, C12 y C15 |
| Asistencia, horas, elementos de seguridad, capacitaciones y accidentes | Papel | ✓ |
| Alta de personal y contratistas que sólo usan WhatsApp | — | C3 |

### Lo que se repite

- **Doble carga:** el mismo dato va a una planilla y después al ERP, o a dos sistemas que nadie cruza.
- **El ERP llega tarde o no tiene el dato:** el depósito, el lote de un insumo, el cupo antes de la carga, el avance.
- **Nombres que no cruzan:** texto libre en lugar de una lista (ubicaciones, destinos, variantes, productos).
- **Exportar y retocar:** un reporte que pasa de PDF a Excel y se arregla a mano cada mes.
- **Datos que circulan por Excel, WhatsApp y correo,** y planillas compartidas que pierden la historia.
- **Datos que sólo están en una planilla o en la cabeza de alguien,** como el criterio para otorgar un cupo.

La plataforma ya responde a varios: un registro por hecho, cuando pasa, con listas en vez de texto libre, la historia y las
correcciones de cada respuesta, las aprobaciones y los avisos. Lo que falta está abajo.

## Capacidades que faltan

Todas son de la plataforma y de ningún rubro: lo propio de cada empresa queda en su configuración y en sus datos.

**Para cargar**

- **C1. Varios ítems de un solo mensaje.** «Saqué 40 cajas de guantes para las sucursales 1, 2, 6 y 7» llena un bloque de cuatro
  ítems, y la foto de un remito llena sus renglones. Hoy el asistente no prellena el bloque, «elegir varias», las preguntas con
  «elegir primero» ni las que tienen condición ([prellenado](../features/formularios.md#propuestas-de-prellenado--etapa-5)).
  Su diseño está en [su sección](#c1-varios-ítems-de-un-solo-mensaje) y en el
  [ADR 0037](../decisions/0037-respuesta-propuesta-una-forma-un-validador.md).
- **C2. Confirmar y corregir en el chat.** En un formulario corto, el asistente contesta con un resumen y «Guardar» o
  «Corregir», sin abrir el formulario, y entiende «fueron 25, no 22» sobre la última respuesta. Hoy toda respuesta se confirma
  en el formulario de WhatsApp. **Decidida el 2026-12-13** en la
  [carga conversacional](../features/whatsapp.md#carga-conversacional--ab-338-alcance-y-cierre-2026-12-21), que la reemplaza: se
  marca por formulario («Conversando con el asistente») y se corrige la carga en curso, antes de confirmar. Corregir una
  respuesta ya guardada sigue en la app («Corregir y anular»).
- **C3. Personal en la calle y terceros.** Dar de alta a un empleado o a un contratista con su teléfono, su rol y sus datos (la
  zona que atiende), desde la app o pidiéndoselo al asistente, con la confirmación de siempre
  ([ADR 0011](../decisions/0011-separacion-acceso-y-atencion-whatsapp.md)). Y que un cliente, un proveedor o un transportista,
  que no es usuario, pueda pedir un cupo o recibir un documento. Se cruza con las
  [solicitudes de ingreso](2026-09-30-solicitudes-de-ingreso.md). El alta de personas, a mano y con el asistente, en Inicio y
  por WhatsApp, está decidida en [acciones del asistente](#acciones-del-asistente); lo de terceros sin cuenta sigue en esta
  propuesta. Hoy «Nuevo usuario» pide los roles, y los datos de la persona (como la zona que atiende) sólo se cargan después,
  en «Editar usuario»; con AU7-A entran en el alta.
- **C4. Carga masiva, migración y formatos de otros.** Importar respuestas desde un Excel en la app, como hoy los catálogos,
  con la IA que mapea las columnas; cargar en grilla; traer el historial de otro sistema (la exportación del bot, la API del
  otro sistema, el ERP), para que pasarse no empiece de cero; y exportar con el formato que pide un portal o el ERP.
- **C5. Cargar sin conexión.** Completar en la app sin señal y enviar al volver, con los catálogos guardados en el teléfono.
  WhatsApp ya tolera la mala señal: el audio sale cuando vuelve.

**Para ordenar el trabajo**

- **C6. Flujos con estados y asignación.** Cada formulario define sus estados (por ejemplo, pendiente, asignada, ejecutada y
  confirmada), quién pasa de uno a otro (un rol o la persona elegida en la respuesta), qué parte del formulario se completa en
  cada uno (lo planificado y lo real, lado a lado) y su vencimiento. Cada persona ve «Para hacer» en la app y por WhatsApp.
  Las tareas también se crean en lote desde una lista: una por cuenta vencida para cada vendedor, o una por depósito para
  contar el stock. Generaliza la aprobación de un nivel que hay hoy.
- **C7. Relaciones entre formularios y catálogos vivos.** Una pregunta que elige una respuesta de otro formulario (las órdenes
  pendientes de esa persona, los pallets activos, los contratos vigentes) y trae sus datos; en un bloque, una salida se reparte
  entre varias órdenes, y se concilia en las dos direcciones. Una respuesta también puede crear o cambiar una opción de un
  catálogo: un alta de cliente aprobada suma el cliente.
- **C8. [Avisos programados y formularios periódicos](#c8-notificaciones).** Reglas por tiempo: unos días antes de una fecha de la respuesta o del
  catálogo, todos los días a una hora, o cuando falta la carga del día. Mandar un formulario cada semana a un rol y un resumen
  por WhatsApp o por correo.
- **C9. Avisar fuera de las 24 horas y a terceros.** Las plantillas de Meta, que esperan la decisión W-10 en
  [WhatsApp](2026-10-01-bandeja-whatsapp.md#plantillas-de-meta), y una regla que le manda un aviso o un PDF a la persona o al
  contacto de la respuesta (el contratista de la orden, el cliente del plan de carga). Las necesitan C3, C6 y C8.

**Para saber cómo está**

- **C10. Saldos a partir de movimientos.** Varios formularios suman o restan una cantidad en un mismo saldo, según uno o dos
  datos: depósito y producto, ubicación y categoría, pallet, máquina, o ubicación contra el plan. El saldo se ve en el momento, marca
  los negativos y los mínimos, avisa con una regla, muestra los movimientos que lo forman y se ajusta con un conteo.
- **C11. Preguntar por los datos.** «¿Cuánto se consumió en mayo en la sucursal 3?», «¿qué queda en el depósito?» o «¿qué órdenes tengo
  pendientes?» se contestan desde las respuestas y los saldos, con los permisos de quien pregunta. Es la etapa de agentes de
  los [casos del asistente](2026-10-21-casos-del-asistente.md).
- **C12. Tableros que cruzan formularios y otros datos.** Saldos, avances, costo por ubicación y período, comparación de precios,
  avance contra objetivos, conciliaciones y el mapa de las respuestas con ubicación, también con datos que llegan del ERP
  (C15); se pueden mandar solos (C8). Hoy hay [un tablero por formulario](../features/formularios.md#tablero-por-formulario--doc7-a),
  sin renglones ni ubicación.
- **C13. Mapas y zonas con forma.** Un campo de área en los catálogos (el polígono importado de KML, shapefile o GeoJSON, o
  dibujado), la superficie calculada y el mapa de la zona con sus registros; después, capas satelitales.

**Para configurar**

- **C14. Validaciones, cálculos y unidades.** Validar una CUIT, un rango o un formato en cualquier pregunta (hoy sólo en las
  de un estándar); calcular entre el bloque y el resto (cantidad por superficie); convertir unidades (cajas a unidades); completar
  desde un padrón al responder.
- **C15. Integraciones.** Los catálogos desde la base o la API del cliente, las lecturas de una estación, las órdenes de otro
  sistema y devolver datos al ERP. Ya están en la [hoja de ruta de catálogos](2026-10-21-catalogos-con-origenes-externos.md) y en
  el [estudio de integraciones](integraciones/estudio-2026-10-22.md).
- **C16. Estándares propios.** Lo que arma una empresa (formularios, catálogos, reglas, flujos, saldos y tableros) se guarda
  como estándar suyo y se vuelve a agregar. La [biblioteca](../features/formularios.md#biblioteca-de-estándares--bi1-a-2026-11-09)
  trae sólo estándares que sirven a cualquier empresa: no hay paquetes por rubro (PC4, 2026-11-30).
- **C17. La IA arma procesos completos.** Hoy propone formularios y catálogos nuevos. Tiene que proponer también reglas,
  flujos, saldos, tableros y datos de las personas, cambiar lo que existe («sumale la temperatura al de recepción») y armar un
  proceso entero desde una descripción o desde la planilla que el cliente ya usa.

## C8 Notificaciones

**16/12/2026 · En diseño.** La [ficha del estado actual](../features/notificaciones.md) delimita lo que ya hace cada módulo. La [spec](../specs/2026-12-15-notificaciones-design.md) desarrolla el modelo. Los [tableros](../../../ArquitecturaBaseFront/docs/design/notificaciones.md) y la [matriz de aceptación](../specs/2026-12-16-notificaciones-casos.md) se revisan juntos. Esta sección conserva la decisión de diseñar antes de programar.

### Secuencia y condiciones de salida

| Corte | Qué entregar y qué queda fuera | Evidencia antes de cerrar |
| --- | --- | --- |
| C8.0 · Límites | Relevar fuentes, autoridad y riesgos con la [guía](../guides/evaluar-un-aviso.md). Elegir proyección autorizada, estados del contador, límites y retención. | AV-01 a AV-04. Diseño elegido, señal y rollback identificados, línea de base de reposo. |
| C8.1 · Mis avisos | Una tarea abierta y lectura personal. Contrastar con una segunda fuente para evitar acoplar la bandeja a un módulo. Primero sin correos, preferencias de canal ni recordatorios. | AV-05 a AV-16. Filtros, revocación, reingreso, reconexión y costo medido. Ocultar las acciones de cortes futuros. |
| C8.2 · Primera regla en app | Definición tipada, rol vigente, permisos por acción, simulación, revisión, pausa, escalada y cancelación. El editor de origen conserva las reglas que ya controla. | AV-17 a AV-32. Aprobar antes del plazo impide escalar. Repetir el mensaje no duplica. Los canales futuros se prueban sólo con datos ficticios. |
| C8.3 · Asistente | Propuesta editable, explicación y validación en la misma pantalla. Conservar el camino manual con IA apagada. | AV-33 a AV-37. Igualdad entre pantalla y chat, datos mínimos, revisión tras cambios y calificación es/en. |
| C8.4 · Primer canal externo | Correo voluntario, historial por salida, límites, cancelación, reserva, reintento y conciliación. No habilitar alternativas hasta demostrar la falla definitiva del primer canal. | AV-38 a AV-45. Dos réplicas y proveedor controlado. Verificar la frontera entre encolado, aceptación, incertidumbre y lectura. Repetir AV-18 con canales disponibles. |
| C8.5 · Agenda | Recordatorio, aplazamiento personal, preferencias, fechas relativas, resumen y ausencia con fuente verificable. Agrupación por caso. | AV-46 a AV-54. Probar reloj, zona, atraso, reemplazo de fecha y ausencia de consultas de descubrimiento en reposo. |
| C8.6 · Extensiones | Avisar a otro equipo, seguimiento, umbrales, formularios periódicos y canales adicionales según demanda. C6 gobierna reasignaciones. C9 y W-10 condicionan los terceros y las plantillas. | AV-55 a AV-58 más los casos del origen elegido. Revalidar permisos, destinatario, finalidad, ventana, cuota y baja del módulo. |

Un envío periódico de un formulario requiere además revisión publicada, audiencia apta, deduplicación por período y salida propia del módulo. La agenda despierta el paso. El centro no crea respuestas, no decide aprobaciones y no se atribuye las acciones del proceso.

### Qué revisar antes del primer corte de producto

1. **Aprobar el recorrido inicial.** El [arnés de diseño](../../harnesses/notifications/README.md) cubre la galería original. La primera tanda agrupa las decisiones en el [visor de revisión](../../../ArquitecturaBaseFront/docs/design/notificaciones.md). Faltan la incorporación al lienzo original y la elección explícita del usuario. Registrar qué variante, dispositivo y estados se aceptan.
2. **Autorizar el atraso.** Si Supervisión carece de acceso al registro, la propuesta conservadora excluye la cuenta. Mostrar un atraso agregado necesita una proyección expresamente admitida por el origen. No inferirla del nombre de un rol.
3. **Cerrar la política operativa.** Determinar qué queda obligatorio, quién administra altas y pausas, qué datos se conservan, su plazo y quién puede diagnosticar nombres. Toda opción ajustable se gobierna en Configuración. Dejar deshabilitado lo que aún carece de respaldo.
4. **Verificar cada entrega.** Prueba de lógica en rojo antes de implementar, revisión de permisos y rutas, DTO, OpenAPI, ejemplos y escenas afectadas. Repetir el control de [reposo](../guides/mensajeria-rabbitmq.md#medir-en-reposo) al introducir un despertar. Seguir la [rutina de cierre](../guides/validar-un-cambio.md). Separar controles del diseño, tests reales y pendientes en cada actualización.

**Avance del 16/12.** C8.0 en revisión. Se auditaron 40 tableros y se prepararon 14 pantallas para elegir, con 51 variantes en tres anchos. Ver [evidencia y pendientes](../reviews/2026-12-16-notificaciones.md). Ningún corte de producto cerrado.

## Cómo se construye

La regla: **el código implementa conceptos, no procesos.** El proceso de un cliente, como una salida de depósito que descuenta
stock, es una combinación de definiciones guardadas como datos. El código sólo crece cuando aparece un concepto nuevo, como un
saldo o un flujo; no crece con cada cliente, cada proceso ni cada pregunta. Estas reglas están propuestas en el
[ADR 0033](../decisions/0033-motores-configurables-para-procesos.md), y el
[diseño de referencia](../specs/2026-11-19-motores-configurables-design.md) las baja a archivos, tablas, tecnología y pruebas.

- **Motores configurables.** Cada concepto es un motor determinista que interpreta una definición con un esquema fijo y
  versionado. Hoy están los de formularios, catálogos, reglas, el tablero y la biblioteca. Harían falta cinco nuevos: saldos (un
  libro de movimientos que suman y restan), flujos (estados y quién los cambia), agenda (lo que se dispara por tiempo),
  relaciones (una pregunta que elige otra respuesta, un catálogo que sale de un formulario) y consultas (una capa sobre la
  planilla para tableros y preguntas). Lo demás de C1 a C17 extiende motores que ya existen.
- **Un esquema, dos editores.** La pantalla y la IA producen la misma definición y pasan por el mismo validador. La IA propone;
  el validador le devuelve la ruta del error para que corrija; una persona aprueba; el motor ejecuta
  ([ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md), [ADR 0024](../decisions/0024-ia-arma-formularios-y-catalogos.md)).
- **La IA sólo en los bordes.** Traduce lo que dice una persona a una definición o a una carga, y una pregunta a una consulta
  tipada. Nunca escribe SQL ni código que se ejecute ([ADR 0019](../decisions/0019-sql-de-configuracion-acotado-a-catalogos.md)).
  Guardar, sumar saldos, correr reglas, avisar y armar tableros no gasta tokens.
- **Capacidades por concepto y acciones por pantalla, no por pregunta.** Cada motor le suma al motor de IA sus capacidades
  (leer un resumen y proponer su definición) por el puerto `IAssistantCapabilitySource`; hoy Formularios aporta cerca de veinte.
  Las cargas, y lo que una pantalla crea, edita o elimina, son acciones declaradas que el asistente propone con tres piezas
  comunes, así que las herramientas no crecen con las pantallas ([acciones del asistente](#acciones-del-asistente)). Lo que
  ninguna capacidad ni acción puede expresar se contesta «todavía no» y queda anotado como un faltante para la hoja, no como un
  parche.
- **Tokens con tope.** El modelo recibe resúmenes acotados (hoy, 16 KiB por lectura) y, para armar, nunca respuestas ni datos de
  personas. Cada capacidad declara su presupuesto, hay cupos y el uso queda registrado por operación. La parte fija de cada
  llamada (instrucciones y esquemas) se puede aprovechar con la caché del proveedor. El costo crece con los mensajes de la gente,
  no con los datos ni con la cantidad de procesos.
- **El código, en el lugar de siempre.** Cada motor es una rebanada del módulo dueño: la entidad y sus errores en Domain; el
  servicio, el validador, el esquema y la capacidad de IA en Application; el repositorio, el lector y el worker en
  Infrastructure; el controller y el contrato en Api; el editor y la vista en el front; y sus tests, con la calificación contra
  el modelo real. Las definiciones se versionan como los formularios y las reglas: un cambio no rompe lo ya cargado.

## Acciones del asistente

La IA prepara y la pantalla de siempre confirma, para crear, editar o eliminar cualquier cosa, a mano o con la IA, en Inicio y
por WhatsApp. Decidido el 2026-11-19 y sin programar: desde el 2026-12-26 se hace dentro de
[AB-352](2026-12-17-ab-352-herramientas-del-asistente.md), que reúne AB-41 y AB-392.
La decisión está en el [ADR 0034](../decisions/0034-acciones-del-asistente.md), que enmienda los puntos 2 y 3 del
[ADR 0020](../decisions/0020-motor-unico-de-ia-con-capacidades.md); el punto 4 del
[ADR 0033](../decisions/0033-motores-configurables-para-procesos.md) se ajusta a ella.

No es un motor de procesos, porque no ejecuta definiciones: es el canal común por el que la IA propone. Cada pantalla declara
sus acciones en lugar de traer su propia capacidad de proponer, y una sola propuesta de forma cerrada, validada con el esquema
de cada acción, reemplaza el DTO tipado de cada capacidad. Así la cantidad de herramientas queda fija aunque crezcan las
pantallas. Armar una definición entera (un formulario, un catálogo o la de un motor) sigue con su capacidad y su DTO. El alta
de personas de C3 es su primer ejemplo. Las respuestas de los formularios, que el asistente ya prellena, entran como acciones
de lo armado como dato (C1 les suma varios ítems de un mensaje), y C2, guardar en el chat, es la primera excepción candidata
de la regla 6.

**Lo que decidió el usuario** el 2026-11-19, que no se vuelve a preguntar:

- juntar el alta de usuario asistida con C3 («Sí, juntalos»);
- pensarlo como regla general y motor dinámico para crear, editar o eliminar cualquier cosa, también en pantallas futuras;
- revisar el alta en «Nuevo usuario», sobre Inicio (AU1-A);
- la regla de siete puntos y el motor tal como están dibujados («Sí, quedan así»), con AU2-A, AU3-A, AU7-A y AU8-A como parte
  de la regla;
- la decisión en un ADR propio, el 0034.

**De dónde sale.** Durante la prueba integral del 2026-11-19, armando cuentas de prueba a mano, el usuario preguntó si el
asistente de Inicio podía tomar un pedido escrito o dictado y abrirle el alta de usuario con los datos cargados. Ese mismo día lo
juntó con C3 y pidió pensarlo como regla general: «también tiene que servir para todos los tipos de carga de datos, también
podría ser editar, eliminar… y tiene que ser dinámico: el día de mañana hay otra pantalla… y el asistente ya sepa».

**Qué hay hoy**, verificado en el código el 2026-11-19 (backend `67d5b944`, front `91b5556d`):

- Inicio consulta con cinco lecturas, propone formularios, catálogos, una importación y el catálogo de personas (capacidades
  `OfferedInHome` de Formularios) y cierra con `assistant_answer@2`, una propuesta por turno. La tarjeta la pone su dueño por
  `AssistantProposalContext`, que hoy recibe una sola extensión. A un pedido de alta, edición o baja de otra cosa le contesta que
  no puede.
- Por WhatsApp arma formularios y catálogos con un resumen y botones (IA3-A), y «Revisar importación» manda a la app con el
  identificador del pedido y de la propuesta. El asistente automático usa 15 de sus 16 definiciones; Inicio, hasta 13, y
  todavía no usa lecturas precargadas.
- «Nuevo usuario» ya pide los roles (con roles elegidos la cuenta queda sólo con esos; sin ninguno, con «User»); los datos de la
  persona sólo están en «Editar usuario»; N1 (nadie da lo que no tiene) lo decide el servidor al guardar.

**Tableros:** lienzo [Acciones del asistente](https://claude.ai/artifact/93Go5haPSAqikPyhtc5RZV): el mapa con la regla, el
motor (AC0), un ejemplo por regla (AC1 a AC7) y el alta de usuario en detalle (AU0 a AU8), con revisiones adversariales contra
las capturas reales, el tablero RO3-D de Roles y la lista de chequeo. El diseño elegido se registra en `docs/design` del front al
programar.

### La regla: dónde se confirma lo que prepara el asistente

Sigue a cómo lo hace hoy la app:

1. **En un diálogo que guarda:** el mismo diálogo, sobre Inicio, con lo propuesto y «Propuesta del asistente» junto al título
   (un usuario, los datos de una persona). Elegido el 2026-11-19 (AU1-A).
2. **En una página, o en un diálogo que guarda la página:** lleva a esa página con lo propuesto, sin guardar (un rol, la
   información del negocio, las opciones de un catálogo, una respuesta de un formulario). Si guardar dispara efectos fuera del
   sistema, como las reglas de un formulario, la página lo dice antes de «Guardar».
3. **Nace en borrador o inactivo:** la tarjeta lo crea y queda plegada en «Borrador creado», con el enlace a su página, como hoy
   formularios y catálogos (IA1-A). Nada queda vigente hasta que alguien lo publica o lo activa.
4. **Editar:** el mismo diálogo o la misma página, con lo guardado leído al abrir. Lo propuesto es un cambio sobre eso, y «Lo que
   cambia» lo muestra lado a lado y sólo lo distinto (LR2-A). Si otro guarda en el medio, vale el control de revisión de siempre
   (el 409 y «Revisar cambios»).
5. **Eliminar, dar de baja o desactivar:** como lo hace esa pantalla: abre su confirmación, de a una cosa. Si después se guarda
   con la página, como quitar una opción de un catálogo, la baja confirmada queda marcada hasta «Guardar» (reglas 2 y 4). La
   tarjeta se llama con un sustantivo («Eliminación de usuario») y su botón va en rojo contorneado, como todo lo que quita antes
   de confirmar (PF3).
6. **Por WhatsApp:** un resumen con «Revisar en la app», que abre lo mismo que 1, 2, 4 y 5. En el chat sólo lo que hoy ya se
   resuelve ahí: cargar una respuesta con su formulario de WhatsApp y crear un borrador (regla 3). Crear, guardar o borrar lo
   demás desde el chat es una excepción que se decide aparte. Entra cuando el asistente automático tenga lugar para las dos
   herramientas del motor: cuando suba el tope o cuando las propuestas de los módulos pasen a ser acciones.
7. **Nunca:** claves y conexiones, consentimientos o declaraciones de la persona (llegan sin tildar), efectos fuera del sistema
   sin su confirmación propia y varias cosas a la vez (una propuesta por turno, y el asistente no sigue solo). Sin pantalla donde
   confirmar, «todavía no».

Valen siempre: los permisos y N1; «Revisá» en lo dudoso (la marca de «Documentos recibidos»); lo que no se puede dar se ve
apagado con su motivo (MA1-A); de a una cosa; la IA nunca guarda; y al proveedor va lo que la persona dijo, los tipos de acción y
los nombres de las definiciones (catálogos, formularios, roles), nunca datos de otros registros.

### El motor

- **Acciones declaradas.** Cada acción tiene un identificador estable con versión (`users.create@1`) y dice qué hace (crear,
  editar, eliminar u otra), qué datos lleva y de dónde salen sus opciones, qué permiso pide, con qué validación, dónde se confirma,
  si tiene un efecto fuera del sistema, sus casos de ejemplo y su presupuesto. Se ofrece cuando sus casos pasan la calificación
  contra el modelo real y su costo está medido (ADR 0020, punto 6). Las programadas se declaran una vez (la primera tanda:
  Usuarios y Roles). Las de lo armado como dato son una por tipo de definición, no por registro (una opción de un catálogo, una
  respuesta de un formulario, los datos de una persona): el modelo nombra cuál, los campos salen de esa definición, el efecto lo
  dicen sus reglas y se califican por tipo, con definiciones ficticias.
- **El registro** es un puerto del núcleo: cada módulo aporta sus acciones por su propia fuente, como hoy las capacidades por
  `IAssistantCapabilitySource`, y el núcleo no nombra a ninguno. Se filtra por los permisos de quien pide y por los módulos
  prendidos.
- **El asistente**, con tres piezas para todas las pantallas: una lectura precargada con los tipos de acción que puede hacer esa
  persona, una lectura con los campos y las opciones acotadas de una acción, y una sola herramienta de proponer con forma cerrada:
  la acción y una lista de campo y valor. Inicio suma dos definiciones y una lectura precargada, y queda dentro de los topes (16
  definiciones y 3 precargadas); no crece con las pantallas.
- **La validación, sin guardar,** valida la lista con el esquema cerrado de esa acción y con el validador de su servicio:
  formatos, obligatorios, opciones que existen y lo que quien pide puede dar (N1). Lo rechazado vuelve al modelo con la ruta del
  error. No mira otros registros: los repetidos, a quién se refiere y N1 sobre la cuenta de destino quedan para la tarjeta y la
  pantalla.
- **Versiones selladas.** Cambiar los campos de una acción es una versión nueva (`users.create@2`), que por
  [I4](../features/inteligencia-artificial.md#motor-único-y-propuestas-por-canal--etapa-5) se lee un despliegue antes de
  escribirse. La propuesta viaja en el historial con su versión.
- **La tarjeta y la apertura son genéricas.** La tarjeta busca a quién se refiere un editar o un eliminar al dibujarse, con las
  lecturas de su pantalla y los permisos de quien pide, y muestra lo encontrado o pide elegir; nada de eso vuelve al modelo ni
  queda en la propuesta. Cada pantalla presta su diálogo, su página o su confirmación con lo propuesto.
- **Una pantalla nueva** suma a la receta de un área nueva dos pasos: declarar sus acciones, con sus casos de ejemplo, y prestar
  su pantalla con lo propuesto. No pide código de IA propio, y el asistente la toma cuando sus casos pasan. Lo armado como dato no
  pide nada.
- Las propuestas que ya existen (formularios, catálogos, la importación) siguen como están.

### El primer ejemplo: el alta de personas (C3)

Tableros AU0 a AU8. AU1-A la eligió el usuario, y las demás quedaron aprobadas con la regla el 2026-11-19:

- **Dónde se revisa (AU1-A):** «Revisar y crear» abre «Nuevo usuario» sobre Inicio con lo propuesto. Crear es el alta de
  siempre (`POST /api/users`), con N1, sus errores y su aviso, y la tarjeta se pliega en «Usuario creado», con «Ver en Usuarios»
  si se tiene «Ver usuarios».
- **Lo dudoso (AU2-A):** se carga y se marca con «Revisá» y el renglón del problema, como en «Documentos recibidos»: un número
  que no es un celular, un país al que todavía no se mandan mensajes, un correo inválido, un rol que no existe o que no se puede
  dar, y la invitación por WhatsApp sin el nombre o sin el número. El chat pregunta sólo cuando no hay alta posible (sin correo ni
  número, o sin saber de quién se habla). Si el correo o el número ya son de una cuenta, lo dice el alta al crear.
- **Los roles (AU3-A):** van en el mismo diálogo, que ya los tiene. Lo que quien pide no puede dar se ve apagado, con el motivo
  en el segundo renglón del ítem (MA1-A), en el alta a mano, en la propuesta y en «Editar usuario». Para eso `GET /api/roles`
  dice, para quien pregunta, qué roles puede dar, con la regla de `PermissionDelegationGuard`; el servidor sigue decidiendo.
- **Los datos de la persona (AU7-A):** la sección «Datos» de «Editar usuario» entra también en el alta, a mano y con la IA: un
  solo diálogo y un solo «Crear». El contrato de la sección cambia (guarda con la cuenta nueva), y el núcleo suma un puerto, con
  su versión apagada, para que el módulo valide los datos propuestos sin que el núcleo lo nombre. Si los datos fallan después de
  crear la cuenta, el diálogo queda abierto con «Guardar los datos».
- **Por WhatsApp (AU8-A):** nada se crea en el chat; el resumen ofrece «Revisar en la app», que abre «Nuevo usuario» con lo
  propuesto. Crear desde el chat (AU8-B) sería una excepción, con una sola creación por propuesta, la procedencia guardada y el
  consentimiento preguntado aparte.
- **Estados y celular (AU4, AU5):** los del diálogo de siempre. La propuesta vive con la conversación y el diálogo en el celular
  es el de hoy.

### Calificación y despliegue

- La calificación mide, primero, que el modelo elija la acción correcta en «lo que puede hacer», filtrado por permisos y módulo y
  con un tope de acciones; después, casos ficticios por tipo de acción (crear, editar, eliminar) en un set del arnés, más los del
  alta de personas (números sin característica, roles que no existen o no se pueden dar, pedidos ambiguos, instrucciones
  escondidas en un audio o un archivo). Como cambia el catálogo de Inicio, se repiten `home-existing` y las mitades de Inicio de
  `ia-authoring`. Las corridas reales, con el visto bueno del usuario.
- Por la regla de versiones (I4), las piezas del motor entran registradas y sin ofrecer en un despliegue y se ofrecen en el
  siguiente.

### Etapas de las acciones

Recomendadas; se programan después de la prueba integral y cuando lo decida el usuario.

1. **El motor, sin ofrecer:** el registro de acciones como puerto del núcleo, las tres piezas de IA, la forma cerrada de
   proponer y su validación, y la tarjeta y la apertura genéricas, registradas y sin ofrecer (I4). Tests del motor sin IA y de
   arquitectura (el núcleo no nombra a los módulos; las fuentes de acciones no reciben `IUnitOfWork` ni escritores).
2. **Usuarios y Roles:** el alta de personas (AU1-A, AU2-A, AU3-A y AU7-A, con `GET /api/roles` que dice qué roles se pueden
   dar), y la edición y la eliminación de cuentas y roles (reglas 1, 2, 4 y 5), en el backend y en el front. Se ofrece en Inicio
   con la calificación.
3. **Lo armado como dato:** las opciones de los catálogos, las respuestas de los formularios (con el aviso de efectos antes de
   «Guardar») y los datos de las personas.
4. **WhatsApp (regla 6 y AU8-A):** cuando el asistente automático tenga lugar para dos herramientas.
5. **Documentación:** `docs/features/inteligencia-artificial.md`, la receta de un área nueva (`agregar-un-area.md`) y el diseño
   en `docs/design` del front. Al retirar este plan, el enlace del ADR 0034 pasa a la regla que quede.

Fuera de alcance: varias cosas en una tarjeta, altas de muchas personas de una vez (un faltante: ninguna capacidad lo cubre),
acciones sin pantalla, crear o guardar desde el chat de WhatsApp (AU8-B, que se decide aparte; C2 se decidió en la
[carga conversacional](../features/whatsapp.md#carga-conversacional--ab-338-alcance-y-cierre-2026-12-21)) y lo de terceros sin cuenta
de C3. Una factura con el asistente espera a C1 (lleva renglones) y a la homologación de ARCA.

## C1: varios ítems de un solo mensaje

Diseño del 2026-12-01, revisado el mismo día con una revisión adversarial contra el código y **decidido** también ese día: el
usuario eligió lo recomendado en C1-A1 a C1-A10 y aceptó el
[ADR 0037](../decisions/0037-respuesta-propuesta-una-forma-un-validador.md). **Sin programar**; se programa por las
[etapas de C1](#etapas-de-c1), en AB-152.

Sale de un caso real. Quien trabaja en la calle avisa por audio o con una foto, casi nunca a mano, y lo que cuenta es una lista:
«salieron tres viajes: Pérez con 30 mil, Gómez con 28.500 y uno de Transportes Sur». Hoy el asistente precarga las preguntas
sueltas y deja vacíos los ítems.

### Lo que hay hoy

- **Las capacidades son de la versión 1 y comparten un solo número** (`Version` en la fuente de capacidades de Formularios):
  - `forms.assistant-candidates@1` lee los formularios;
  - `forms.propose-registration@1` propone;
  - `forms.clarify-registration@1` pregunta cuál, si hay dudas.

  Las usan el asistente automático de WhatsApp, la sugerencia al operador y «Probar». Inicio no las ofrece: ahí la carga llega con la acción de responder un formulario (ADR 0034). Sus esquemas están escritos a mano
  en `FormAssistantCapabilityCodec`, como los de los demás codecs, y las propuestas tienen un tope de 40 valores.
- **Lo propuesto es plano**: campo y valor, sin ítem. Vive en seis tipos de modelo, varios de ellos sellados:
  - `FormAssistantValue`;
  - `StructuredFormPrefillField`;
  - `StructuredRecordProposedValue`, el origen de la captura;
  - `FormDocumentEntryValue`, con su `Doubtful`;
  - los `ProposedFields` y las `Answers` del contenido sellado del asistente en WhatsApp;
  - `StructuredDocumentFieldMark`, las marcas por pregunta.
- **Qué no se propone se decide en unos 20 lugares**, cada uno con su lista: el asistente (`FormAssistantCandidatePolicy`), las
  sugerencias, los documentos (`FormDocumentFormPolicy`), el Flow (`WhatsAppFlowPrefillPolicy`) y el origen de la captura
  (`FormRecordCaptureOriginPolicy`). Todos excluyen el bloque, «elegir primero», las condiciones, los cálculos, «elegir varias»,
  la ubicación y los archivos.
- **El valor canónico de cada tipo** sale de un `switch` (`FormScalarPrefillPolicy`) que usan ocho consumidores. En total, 95
  lugares del backend y 367 líneas del front deciden por tipo de pregunta.
- **Las preguntas de un bloque sólo pueden ser de los seis tipos escalares**: texto corto y largo, decimal, fecha, sí o no, y
  elegir una. Son los mismos que ya normaliza `FormScalarPrefillPolicy`.
- **El validador de la captura** (`FormRecordAnswerPolicy.Normalize`) sólo sirve para una respuesta completa y, ante un error,
  devuelve null. Sólo `FindInvalid` devuelve el problema con su campo y su ítem (`FieldId` y `Row`, contados desde 0).
- **La preparación de los catálogos es una sola para la lectura y para el envío.** Saca al formulario entero de la lista por
  cualquiera de estas preguntas de catálogo, también las del bloque o las ocultas:
  - una con más de 200 opciones;
  - una de «elegir varias» con más de 20;
  - un filtro que pasa su tope;
  - una persona sin el dato que pide un filtro.
- **El Flow**:
  - precarga sólo las pantallas de preguntas sueltas (`prefill_<pantalla>`);
  - las pantallas de cada ítem, la de «¿Agregás un ítem?» y la decisión «¿Agregás otro ítem?» no reciben valores
    (`WhatsAppFlowScreenBuilder.BuildRows`);
  - las marcas de lo dudoso (r14) existen sólo en las pantallas de preguntas sueltas;
  - un bloque carga hasta 10 ítems por WhatsApp, y los ítems se numeran desde 1 (`_r1`);
  - el reenvío después de una validación fija pierde los ítems (`WhatsAppFlowRejectionPolicy`).
- **La app** no abre la carga con una propuesta. Sí la abre con una respuesta guardada, ítems incluidos, para corregirla
  (`correctionDraft` en el front).
- **No hay búsqueda de opciones por texto.** La lectura de un documento deja como «no leído» el nombre que lee para un catálogo
  común. Sólo resuelve los bancos de un estándar (tabla del BCRA) y los cruces que configura el formulario. `FormNameWords` ya
  compara nombres sin acentos, mayúsculas ni signos (O45 y O55).

### La arquitectura

Son cuatro piezas, todas dentro de Formularios, más lo que aporta cada canal en su propio módulo. Un tipo de pregunta, un canal
o una entrada nueva (texto, audio o foto) se suma en una pieza, en lugar de un caso en veinte lugares.

1. **Una forma para lo propuesto.** El modelo propone con la forma cerrada de las [acciones](#acciones-del-asistente): una
   lista de campo y valor.
   - El campo es el `fieldId` que el modelo vio en la lectura, como hoy.
   - Un campo de un bloque lleva su número de ítem, contado desde 1 como lo dice la persona. Al ubicarlo pasa a `Row`, desde 0,
     como en la captura.
   - Adentro se arma `FormAnswerProposal`, un árbol con las preguntas sueltas y los ítems en la forma canónica de la respuesta
     (`FormRecordAnswer` con sus `Rows`): una propuesta completa ya es una respuesta, sin traducir.
   - Cada valor lleva su marca: «Revisá», con lo que se oyó o se leyó, o descartado, con su motivo. La procedencia sigue siendo
     por captura (propuesta, documento o sugerencia), como hoy.
2. **Un manejador por tipo de pregunta**, con el patrón Strategy y un registro.
   - `IFormAnswerType`, uno por cada `FormQuestionType`, normaliza un valor a su canon, lo valida contra la configuración de la
     pregunta, lo muestra y dice si la IA lo puede proponer y por qué no.
   - En la etapa 1 reemplaza al `switch` de los seis escalares sin cambiar lo que hace. Los demás tipos («elegir varias», la
     ubicación, los archivos) empiezan diciendo que no se proponen, con su motivo, y suman lo suyo en la etapa 9 sin tocar a
     nadie más.
   - Se registran con `TryAddEnumerable`, y una prueba de arquitectura exige uno por cada valor de `FormQuestionType`.
3. **Una regla de qué se propone**, con el patrón Specification: reglas chicas que se combinan (el tipo, el bloque, «elegir
   primero», la condición y el cálculo) y dan el motivo de cada exclusión.
   - Formularios la escribe una sola vez y la manda en el DTO neutral de cada pregunta (`proposable` y su motivo).
   - Un canal suma lo que su perfil sabe precargar, con su propia lista y sus tipos como texto neutro, sin nombrar los tipos de
     Formularios (`ModuleBoundaryTests`): el Flow r16 no precarga ítems y el r17 sí.
   - Fuera de los canales, nadie más tiene una lista propia.
4. **Una secuencia fija de pasos**, con el patrón Pipeline: clases chicas, sin IA y sin `IUnitOfWork`, que se llaman en orden
   y se prueban solas. No es una tubería enchufable: sumar un paso es sumar una llamada.
   1. *Ubicar*. Cada `fieldId` va a su pregunta y cada ítem a su `Row`, con el mínimo, el máximo y el tope de ítems por
      propuesta. Una forma imposible (un campo que no existe o un ítem fuera de rango) vuelve al modelo con su ruta, como pide
      el punto 4 del [ADR 0034](../decisions/0034-acciones-del-asistente.md).
   2. *Normalizar* cada valor con su manejador. El modelo ya devuelve «30 mil» como 30000 y una fecha relativa con la hora del
      mensaje.
   3. *Resolver las opciones* con `IFormOptionResolver`; las reglas están abajo, en «El resolvedor de opciones».
   4. *Validar* con el validador de la captura, en modo propuesta: un valor que no pasa la validación fija o que el resolvedor
      no pudo elegir queda vacío y marcado para la persona.

   Las condiciones, los cálculos, «elegir primero» y las listas dependientes dentro de un ítem son pasos de la etapa 9. Hasta
   entonces, esas preguntas quedan vacías, con su motivo.

**El validador de la captura queda con dos modos sobre el mismo código.** Los dos devuelven cada problema con su `FieldId`, su
`Row` y su código, extendiendo la forma que ya tiene `FindInvalid`:
- en modo *captura*, todo lo obligatorio tiene que estar y lo inválido se rechaza;
- en modo *propuesta*, se acepta lo parcial y se informa.

Así la pantalla, la IA, los documentos y la captura validan igual, como pide el punto 2 del
[ADR 0033](../decisions/0033-motores-configurables-para-procesos.md).

### El resolvedor de opciones

Un id de opción sólo sale de lo que el modelo vio o de lo que el resolvedor encuentra en la oferta que el modelo vio. El ADR
0037 enmienda la regla de los ids observados (`FormAssistantObservationPolicy`) sólo para eso.

- **Listas cortas, en la lectura.** Una lista corta va entera en la lectura y el modelo elige el id. Es el caso de las opciones
  propias de la pregunta y de los catálogos a mano hasta un tope fijo, una constante técnica.
- **Listas que nunca van al proveedor.** Los catálogos de personas y los que filtran por un dato de la persona no se mandan
  nunca, aunque sean cortos (punto 6 del ADR 0034).
- **El texto.** Para todo lo demás, el modelo devuelve lo que oyó o leyó, y el resolvedor lo busca en lo que esa pregunta le
  ofrece a esa persona en ese ítem.
- **Comparar palabras no es interpretar.** El texto y cada opción pasan por `FormNameWords`. Una opción coincide si todas las
  palabras que se dijeron están en su texto (en el idioma original o en la traducción), en su código o en el título de su
  presentación. No hay «se parece» ni sinónimos: eso es del modelo, que lo resuelve cuando la lista va en la lectura (punto 5
  del ADR 0033).
- **El resultado.**
  - Una sola coincidencia: se elige, sellada con la revisión del catálogo.
  - Varias: queda vacía con «Revisá», hasta cinco candidatas.
  - Ninguna: queda vacía con «No está en la lista».
- **La privacidad.** Se busca sólo en lo ofrecido. «No está en la lista» es el único motivo de lo que no aparece: nunca se dice
  «existe pero no para vos». Las candidatas van a la persona, nunca vuelven al modelo.
- **Dónde corre.** Corre en memoria, sobre la oferta interna de Formularios (la neutral no trae el código), ya preparada para la pregunta, al validar la propuesta y no dentro de la
  herramienta del modelo. La oferta tiene un tope de 10.000 opciones.

### El contrato con el modelo

- **La lectura, `forms.assistant-candidates@2`,** suma el bloque: su nombre, el mínimo, el máximo y sus preguntas.
  - Las listas cortas van enteras y el resto va con el nombre del catálogo.
  - La preparación de la lectura se separa de la del envío. La lectura ya no saca un formulario por una lista larga que se
    resuelve por texto; el envío conserva sus topes. Un formulario con una lista de más de 200 sin «elegir primero» sigue sin
    poder ir por WhatsApp, y la respuesta lo dice con «Revisar en la app».
- **La propuesta, `forms.propose-registration@2`,** es la lista de campo, ítem y valor. Para una opción lleva el id o el texto,
  y cada valor puede llevar la duda del modelo.
  - El tope pasa de 40 valores a las preguntas sueltas más 10 ítems por propuesta; el presupuesto de salida se mide.
  - Más ítems que esos se dicen, con lo que entró.
- **La aclaración, `forms.clarify-registration@2`,** sube junto con la lectura, porque lee lecturas observadas cuya forma
  cambia. Cada capacidad pasa a tener su propio número de versión.
- **Los esquemas siguen escritos a mano** en el codec, como los otros veinte. Generarlos de los records (`JsonSchemaExporter`,
  como propone el [diseño de referencia](../specs/2026-11-19-motores-configurables-design.md)) es un cambio aparte, para todos
  los codecs a la vez.
- **Versiones (I4).** Lo nuevo entra en un despliegue leído y sin ofrecer, y se ofrece en el siguiente. La versión 1 queda
  registrada mientras haya trabajo sellado con ella. La etapa 3 cambia también las comparaciones exactas de versión:
  - las de WhatsApp: el automático, la sugerencia al operador y «Probar»;
  - `ParseOutput` y `ExecuteAsync` en Formularios;
  - `FormAssistantPrefillPolicy`.
- **Calificación.** Casos ficticios y genéricos en el arnés:
  - un remito con artículos, dictado;
  - varios viajes con nombres parecidos;
  - más ítems de los que entran;
  - un ítem que se corrige en el mismo audio («no, eran 25»);
  - la foto de una lista escrita a mano;
  - un nombre que no está en la lista;
  - instrucciones escondidas en el audio o en la foto;
  - varios formularios en la lectura, para medir cuántas lecturas quedan parciales y fijar qué se recorta primero.

  El costo se mide antes de ofrecerla.

### Por canal

- **WhatsApp.** Un perfil nuevo del Flow, el r17. Primero se suma a `PrefillRevisions` en un despliegue, y se compila con él en
  el siguiente. Hace esto:
  - declara `prefill_` y las marcas de lo dudoso en cada pantalla de ítem;
  - precarga «¿Agregás un ítem?» y «¿Agregás otro ítem?» según cuántos ítems vienen;
  - una opción dudosa queda vacía, con su marca: «Dijiste "Monas": elegí cuál» (C1-A6);
  - si vienen más ítems de los que carga WhatsApp (10), se mandan los primeros y el mensaje lo dice (C1-A5);
  - el origen de la captura guarda lo propuesto por campo y por ítem (`FieldId` y `Row`), con un tope nuevo. Lo cambiado se
    compara ítem por ítem: si la persona agrega, borra o mueve uno en la app, ese ítem cuenta como cambiado;
  - el reenvío después de una validación fija conserva los ítems.

  Los Flows publicados conservan sus bytes: un formulario con bloque precarga sus ítems recién al volver a publicarlo (C1-A10).
- **App.** La carga se abre con la propuesta como hoy se abre una corrección: los ítems, las opciones con su texto y su grupo,
  la marca de lo propuesto y «Revisá» con sus candidatas. Es la etapa 3 de las [acciones](#etapas-de-las-acciones) y sigue su
  regla 5.2 (lo que se guarda en una página se abre en esa página con lo propuesto); se dibuja antes de programarse. Cuando exista la acción de responder un formulario, propone con esta misma forma y
  valida por esta misma secuencia, y `propose-registration` se retira.
- **Documentos.** La lectura del formulario (`forms.documents.form@2`) muestra el bloque y `forms.documents.propose-entry@2` devuelve la misma forma, así la foto de un remito llena sus ítems por la
  misma secuencia. Tiene sus propios dos despliegues (I4) y cambia los `Handles` de documentos.
- **Varias respuestas en un mensaje** («tres viajes» en un formulario sin bloque). Se usa lo que ya hay: hasta tres propuestas
  por mensaje (`assistant_proposal@2`), y el mensaje dice si quedaron más (C1-A9).

### Pruebas

- **Unitarias**, por manejador, por regla de qué se propone, por paso, por el resolvedor y por el validador en sus dos modos.
  Con TDD.
- **De oro**, antes de cambiar nada. Lo que hoy se propone, se manda al Flow y se captura tiene que salir igual después de la
  etapa 1, con los mismos códigos de error. Los Flows r16, byte a byte.
- **De arquitectura:**
  - todo `FormQuestionType` tiene su manejador;
  - los archivos que toca C1 (el prellenado, las sugerencias, los documentos y la captura) no tienen listas de tipos propias, y
    la lista de excepciones sólo baja;
  - los pasos y el resolvedor no reciben `IUnitOfWork` ni escritores;
  - WhatsApp no nombra tipos ni reglas de Formularios.
- **De integración:**
  - la captura con ítems propuestos y el origen por campo y por ítem;
  - la lectura v2 dentro del presupuesto, con un formulario de 40 preguntas y un bloque, y con muchos formularios;
  - el resolvedor con un catálogo de 10.000 opciones.
- **La calificación contra el modelo real**, con el visto bueno del usuario.

### Etapas de C1

Cada etapa cierra con el build sin advertencias, los unitarios y `ArchitectureTests` enteros, y la integración de lo que
cambió.

- **Tickets:** AB-152, que desde el 2026-12-26 reúne las etapas 3 a 9, en orden (antes, una por ticket: AB-155 a AB-161). Las
  etapas 1 y 2 están hechas (AB-153 y AB-154).
- **Carpetas y archivos:** el árbol de cada etapa está en el
  [diseño de referencia](../specs/2026-12-01-prellenado-con-items-design.md).
- **Pantallas:** el lienzo «Prellenado con ítems (C1)» tiene los tableros C1-0 a C1-5: la carga con la propuesta, en la
  compu y en el celular, WhatsApp, volver a publicar y un documento con ítems. El 2026-12-01 el usuario eligió PI1-A
  («Propuesto» en cada dato), PI2-A (la opción dudosa, en el desplegable con las parecidas arriba) y PI3-A (el aviso de
  volver a publicar en la lista y en el formulario). Están registradas en
  [`docs/design/prellenado-con-items.md`](../../../ArquitecturaBaseFront/docs/design/prellenado-con-items.md) del front.

1. **La base, sin cambiar lo que hace.** Los manejadores por tipo y la regla de qué se propone reemplazan a
   `FormScalarPrefillPolicy` y a las listas repetidas de Formularios. Las pruebas de oro confirman que nada cambió.
2. **Un validador con campo e ítem.** `FormRecordAnswerPolicy` devuelve los problemas con su `FieldId` y su `Row`, en los modos
   captura y propuesta. La captura no cambia.
3. **Leer lo nuevo** (primer despliegue de I4). Hace cuatro cosas, sin ofrecer ni escribir nada nuevo:
   - los codecs v2 de la lectura, la propuesta, la aclaración y `propose-entry`, con una versión por capacidad;
   - el `Row` opcional en los seis tipos de modelo sellados (se omite cuando es null, así lo anterior conserva sus bytes);
   - el r17 en `PrefillRevisions`;
   - las comparaciones de versión de WhatsApp.
4. **La propuesta con ítems.** `FormAnswerProposal`, la secuencia, el resolvedor y la preparación de la lectura separada de la
   del envío, sin ofrecerlo.
5. **WhatsApp.** Compilar con r17, el origen por ítem y el reenvío, con una prueba con Meta en la vista oficial.
6. **La app.** Abrir la carga con la propuesta, con su tablero antes. Va antes del modelo porque el mensaje de WhatsApp manda a
   «Revisar en la app».
7. **El modelo** (segundo despliegue de I4). La lectura, la propuesta y la aclaración v2 ofrecidas en los canales que hoy
   las usan: el automático de WhatsApp, la sugerencia al operador y «Probar». Con los casos de calificación y la corrida real.
8. **Documentos.** `propose-entry@2` ofrecida: la foto o el PDF con ítems.
9. **Lo que queda.** «Elegir primero», las listas dependientes dentro de un ítem, las condiciones, «elegir varias», y la
   ubicación y los archivos del mismo mensaje. Cada uno suma su manejador o su paso.

Fuera de alcance: confirmar en el chat sin abrir el formulario (C2), un formulario junto con otras acciones
([W-1](../reviews/2026-11-18-barrido-documental.md#w-1-un-formulario-junto-con-otras-acciones-en-una-respuesta-del-agente)),
importar respuestas desde un Excel (C4) y generar los esquemas de todos los codecs.

### Decisiones de C1

Tomadas el 2026-12-01: en cada una, el usuario eligió la primera, que era la recomendada. No se vuelven a preguntar.

- **C1-A1. La forma de lo propuesto.** La lista de campo y valor de las acciones, con el número de ítem (recomendado: es la
  forma del ADR 0034, y la acción de responder un formulario la reusa); o un árbol propio de cada formulario.
- **C1-A2. Las opciones de un catálogo.** Las listas cortas, en la lectura; el resto, por texto, con el resolvedor de palabras
  (recomendado: entra en el presupuesto con listas de miles, es determinista y no manda datos de personas al proveedor); siempre
  la lista entera hasta 200, como hoy; o una herramienta de búsqueda para el modelo, que gasta llamadas y tiempo.
- **C1-A3. La lógica por tipo.** Manejadores registrados desde la etapa 1 (recomendado: los tipos que la etapa 9 suma ya existen
  y hoy quedan afuera); o extender el `switch` actual para C1 y pasar a manejadores cuando llegue el primer tipo que no es
  escalar.
- **C1-A4. Sobre qué se monta.** Sobre las capacidades de hoy, en su versión 2 y con la forma de las acciones (recomendado: no
  espera al motor de acciones, y ese motor la reusa); o esperar al motor de acciones.
- **C1-A5. Más ítems de los que carga WhatsApp.** Los primeros 10, y el mensaje lo dice con «Revisar en la app» (recomendado);
  partirlos en dos respuestas; o no mandar el formulario.
- **C1-A6. Una opción dudosa en WhatsApp.** Vacía, con la marca y lo que se oyó (recomendado: nada se guarda mal sin que la
  persona elija); o precargar la primera candidata, con la marca.
- **C1-A7. Hasta dónde se ordena el código por tipo.** Lo que toca la propuesta y la captura, más la prueba que no deja crecer
  el resto (recomendado: la planilla, el PDF, el Excel, la compilación del Flow y el front pasan cuando se toquen); o todo ahora.
- **C1-A8. Qué canal primero.** WhatsApp, donde llegan los audios, con la app justo después (recomendado); o la app primero.
- **C1-A9. Varias respuestas de un formulario sin bloque.** Hasta tres propuestas, como hoy, y el mensaje dice si quedaron más
  (recomendado); o una sola, con el aviso del resto.
- **C1-A10. Los formularios con bloque ya publicados.** Un aviso en el formulario, «Volvé a publicarlo para precargar sus
  ítems», que lo republica a mano quien lo administra (recomendado: cada publicación pasa por Meta); o republicarlos todos solos
  al desplegar r17.

## Etapas

Eran las recomendadas. Desde el 2026-12-26 no hay un orden fijo (PC1): cada capacidad se hace cuando una empresa la pida.

0. **Diseño, antes de programar:** el [ADR 0033](../decisions/0033-motores-configurables-para-procesos.md), en borrador, con
   las reglas de arriba, y el esquema y los tableros de cada motor nuevo. Las acciones del asistente ya tienen su ADR, el
   [0034](../decisions/0034-acciones-del-asistente.md), y sus tableros.
1. **Que se pasen:** C1, C2, C3, C4, C14 y C16. Reemplaza al bot de audio y a las planillas de
   carga.
2. **Saber cómo está:** C8, C9, C10, C11 y C12.
3. **Ordenar el trabajo:** C6 y C7. Con esto las órdenes de trabajo quedan atadas al stock.
4. **Lo avanzado:** C5, C13 y C15.

C17 acompaña a todas: cada capacidad sale con su versión por chat.

Las [acciones del asistente](#acciones-del-asistente) siguen [sus propias etapas](#etapas-de-las-acciones): el alta de personas
de C3 entra en la 2 y las respuestas de los formularios, a las que C1 les suma varios ítems de un mensaje, en la 3.

## Decisiones

Recomendadas primero. Están tomadas una parte de PC2, PC3 y PC4. PC1, PC5 y lo que falta de PC2 ya no se esperan desde el
2026-12-26 (AB-40, cerrado): se deciden con el primer pedido que las necesite.

- **PC1. El orden de las etapas.** El de arriba (recomendado: empieza por lo que se carga todos los días y no espera a Meta);
  las órdenes primero; o los saldos primero.
- **PC2. Personal en la calle (C3).** Ya está decidido que el asistente prepara el alta y se confirma en «Nuevo usuario», como el
  alta a mano ([acciones del asistente](#acciones-del-asistente), AU1-A). Falta cómo empieza a usarlo quien sólo tiene el
  teléfono: un alta guiada por teléfono (recomendado); como hoy, con la invitación y el ingreso por la web; o formularios
  abiertos a números sin cuenta, que cambia el ADR 0011.
- **PC3. Confirmar en el chat (C2).** Decidida el 2026-12-13 en la
  [carga conversacional](../features/whatsapp.md#carga-conversacional--ab-338-alcance-y-cierre-2026-12-21): sólo en los formularios
  marcados «Conversando con el asistente», con la enmienda de la regla 6 del ADR 0034. Las opciones eran sólo en los
  formularios marcados como cortos o siempre en el formulario de WhatsApp, como hoy.
- **PC4. Paquetes por rubro (C16).** Decidida el 2026-11-30 (AB-145): no hay paquetes por rubro; la biblioteca trae sólo
  estándares que sirven a cualquier empresa y cada una guarda los suyos.
- **PC5. Mapas y carga sin conexión (C5 y C13).** En la etapa 4 (recomendado), antes, junto con las órdenes, o fuera de la
  hoja.

## Lo que ya se puede armar

Ejemplos de lo que un cliente configura hoy, sin programar:

| Formulario | Qué usa |
| --- | --- |
| Lectura de medidores | Sucursal, fecha, lectura y foto; un aviso si pasa un umbral |
| Entrada de insumos | Depósito obligatorio, el remito como documento, renglones con producto, cantidad, lote y vencimiento, y «¿Llegó todo bien?» con un aviso si es No |
| Salida de insumos | Depósito obligatorio, renglones con producto y cantidad, y los números de orden y los lotes como texto (hasta C7) |
| Traslado entre depósitos | Tipo, categoría, cantidad y depósitos de origen y de destino |
| Control de producción | Planta y línea, producto, contratista, destino y, con una condición, el pallet con su ubicación y su foto |
| Recorrida de control | Lugar, problema, gravedad, estado, foto y ubicación, con un aviso por umbral |
| Visita comercial | El cliente filtrado por vendedor, el plan de compras y los productos de interés en renglones, y el próximo paso |

**Los catálogos**, por ahora, salen del ERP con consultas de sólo lectura, pasan a una planilla y entran con «Importar
opciones», que reemplaza la lista: las ubicaciones una vez por período, artículos y clientes una vez por mes. Después, con C15.

## Multitenant y módulos

- Todo va por organización, como el resto de Formularios. Los estándares de la biblioteca los comparte la plataforma entre
  organizaciones; los propios (C16) son de cada una.
- Cada instalación prende sus módulos y, dentro de uno prendido, el administrador configura sus funciones (MO1-B,
  [ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md)). Estas capacidades se prenden con Formularios.
- La visita comercial se cruza con el CRM que se está diseñando: si el CRM registra actividades con clientes, la visita pasa a
  ser una de ellas.
- Lo que se programe va en un traspaso al multitenant.

## Relación con otros planes

- [Catálogos: hoja de ruta](2026-10-21-catalogos-con-origenes-externos.md): el conector, la búsqueda en vivo y los tamaños de
  las dos bases. Los catálogos `External` todavía no tienen campos, y una lista de ubicaciones los necesita para elegir primero
  por zona.
- [WhatsApp](2026-10-01-bandeja-whatsapp.md#plantillas-de-meta): las plantillas de Meta (W-10), para C9.
- [Casos del asistente](2026-10-21-casos-del-asistente.md): la etapa de agentes, para C11.
- [Integraciones](integraciones/estudio-2026-10-22.md): «Ejecutar en un sistema externo», como descontar stock en el ERP, y los
  eventos externos, para C15.
- [Solicitudes de ingreso](2026-09-30-solicitudes-de-ingreso.md): se cruza con C3.
- El [índice de planes](README.md) registra los tableros que cruzan formularios: C10 y C12 son los primeros.
