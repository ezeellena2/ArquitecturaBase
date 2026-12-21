# Primera prueba de ARCA con tu CUIT

[Plan completo](2026-10-31-arca-formularios-estandar.md) · [Configuración técnica](../guides/configurar-arca.md) · [Pruebas pendientes](verificacion-y-produccion.md#arca-homologación-y-cuentas-reales)

Objetivo del primer recorrido. Obtener un certificado de prueba, ver qué devuelve el padrón, consultar los puntos de venta, emitir un comprobante de prueba y verificarlo. El segundo recorrido separa al firmante del emisor. Esta guía no acredita una ejecución. Registrá los resultados en el control de verificación existente.

## Elegí el caso antes de generar la clave

La persona que entra a WSASS obtiene el certificado. La CUIT representada indica por quién opera en cada servicio. El alias identifica una clave y no cambia al titular. La persona que recibe una factura es un tercer dato.

| Caso | Titular del certificado y CUIT del pedido | Emisor en la aplicación | Autorizaciones en WSASS |
| --- | --- | --- | --- |
| Probás por tu cuenta, aun si usás un nombre comercial | Tu CUIT personal | Tu CUIT personal, certificado de la empresa | Constancia y facturación con tu CUIT representada |
| Probás por una sociedad o cliente autorizado | Tu CUIT personal en una instalación de prueba con delegación guiada | CUIT de la sociedad o cliente | Constancia con tu CUIT y facturación con la CUIT del cliente como representada |
| El cliente persona humana prueba por sí mismo | Su CUIT personal con su propio acceso | Su CUIT personal, certificado de la empresa | El cliente autoriza ambos servicios para sí |

Fuentes de ARCA sobre [acceso personal a WSASS](https://arca.gob.ar/ws/WSASS/html/introduccion.html), [titular del pedido](https://www.arca.gob.ar/ws/WSASS/html/crearcertificado.html) y [representación por servicio](https://www.arca.gob.ar/ws/WSASS/html/crearautorizacion.html). En producción rige otro circuito de [certificados](https://www.arca.gob.ar/ws/documentacion/certificados.asp) y [delegación](https://www.arca.gob.ar/ws/WSAA/ADMINREL.DelegarWS.pdf).

## 1. Prepará un lugar de prueba

1. Usá una instalación separada con datos de prueba, sin envíos a personas ajenas. Revisá base, almacenamiento, caché, correo, número de WhatsApp y destinos de red. Una factura de homologación puede disparar un correo o un mensaje real.
2. Si la aplicación ya abre, entrá en **Administración → Configuración → ARCA**. Si ya tiene una conexión, verificá quién la usa. No la desconectes para probar. Desconectar elimina credenciales locales. Hay una sola conexión y un ambiente por instalación.
3. Para levantarla localmente seguí el [inicio del proyecto](../../README.md) y [configurá el anillo y el almacén privado](../guides/configurar-arca.md#el-anillo-de-claves) sólo si faltan. Usá `aspire run` y al terminar `aspire stop`. Si la pantalla no aparece, comprobá módulo, sesión y permisos `arca.read` y `arca.manage`. Verificar un certificado requiere gestión.
4. Verificá que la instalación use los destinos de **Testing** para WSAA, constancia y WSFEv1. El entorno Development de .NET por sí solo no selecciona homologación. Deshabilitá salidas productivas del laboratorio. Sin robot, sin P12 y sin delegar nada en el portal productivo.
5. Reservá un alias nuevo, por ejemplo `pruebafiscal01`. En la app tiene entre 3 y 30 caracteres, empieza con letra minúscula y admite minúsculas, dígitos y guion. Elegí otro si ya se usó.

## 2. Habilitá WSASS una vez

1. Entrá por el [portal oficial de ARCA](https://www.arca.gob.ar/) con **tu propia clave fiscal** como persona humana. La clave sólo se escribe en el portal oficial. No la pegues en la aplicación, el chat ni un PDF.
2. Buscá **WSASS** en Mis Servicios. Si ya figura, abrilo y seguí al paso 3 de esta guía.
3. Si falta, abrí **Administrador de Relaciones de Clave Fiscal → Adherir servicio**. Seleccioná tu persona, **ARCA → Servicios interactivos** y buscá **WSASS** (autogestión de certificados de homologación).
4. Continuá, revisá el servicio y confirmá la adhesión. Cerrá sesión, volvé a entrar y abrí WSASS desde Mis Servicios. Si aparece «servicio no delegable», verificá que estés actuando por vos. Esta adhesión da acceso a la herramienta de prueba. No habilita facturación real.

[Instructivo de adhesión con capturas](https://www.arca.gob.ar/ws/WSASS/WSASS_como_adherirse.pdf).

## 3. Obtené el pedido desde la app

1. En la pantalla ARCA elegí **Conectar con ARCA**. Para el primer recorrido usá el certificado de la empresa, tu CUIT de 11 dígitos, **Homologación** y el alias elegido.
2. Dejá **Constancia de inscripción** y seleccioná **Facturación**. Revisá los datos antes de pulsar **Generar el pedido**.
3. Pulsá **Descargar el pedido**. Guardá el archivo `.csr` fuera del repositorio. La app ya creó y protegió la clave privada. No generes una segunda con OpenSSL ni reemplaces el pedido pendiente.
4. Abrí el archivo con un editor de texto plano. Copiá el bloque completo, desde `-----BEGIN CERTIFICATE REQUEST-----` hasta `-----END CERTIFICATE REQUEST-----` inclusive. El estado esperado es **Esperando el certificado**.

## 4. Creá el certificado y las dos autorizaciones

1. En WSASS abrí **Nuevo certificado**. Usá el mismo alias en «Nombre simbólico del DN». Confirmá que la CUIT fija del formulario coincida con la del pedido. Pegá el bloque completo en la solicitud PKCS#10 y pulsá **Crear DN y obtener certificado**.
2. Copiá el certificado resultante desde `-----BEGIN CERTIFICATE-----` hasta `-----END CERTIFICATE-----` inclusive. Guardalo en texto plano como `pruebafiscal01.crt` (tipo «Todos los archivos» en Windows). Verificá que no termine en `.txt`. Es PEM. No incluye la clave privada.
3. Abrí **Crear autorización a servicio**. Elegí el alias, revisá la CUIT del certificado y escribí tu CUIT en **CUIT representado**. Seleccioná `ws_sr_constancia_inscripcion` y pulsá **Crear autorización de acceso**.
4. Repetí con el mismo alias y representado para `wsfe` (Facturación Electrónica, aplicación WSFEv1). Revisá que ambas autorizaciones estén registradas antes de subir el certificado. Cada servicio requiere su permiso y su propio ticket.
5. Guardá como evidencia privada sólo el ambiente, el alias, los servicios, la fecha de vencimiento y el resultado. No adjuntes al repositorio certificados, solicitudes, credenciales ni capturas identificables.

Consultá las pantallas oficiales de [certificado](https://www.arca.gob.ar/ws/WSASS/html/crearcertificado.html) y [autorización](https://www.arca.gob.ar/ws/WSASS/html/crearautorizacion.html).

## 5. Validá la conexión antes de emitir

1. Volvé a la misma instalación y pedido. En **Certificado → Elegir archivo** subí el `.crt`. Se validan la clave pública contra el pedido, la CUIT, el emisor configurado para el ambiente y el vencimiento. La app prueba los servicios.
2. Comprobá que el padrón devuelva la empresa que esperás y una condición de IVA compatible. Si no hay datos utilizables, anotá el resultado y pedí un caso de prueba válido. No sustituyas la respuesta por una condición fiscal inventada.
3. Consultá los puntos de venta. Elegí uno de web service que devuelva homologación y que esté reservado para esta prueba. Pulsá **Activar la conexión**. Una prueba de disponibilidad correcta (`FEDummy`) por sí sola no acredita autorización para emitir.
4. Revisá que diga **Homologación** y **Activa**. Completá ingresos brutos e inicio de actividades en los datos del comprobante según el caso de ensayo. Verificá tablas fiscales en Catálogos → ARCA. Si falla un paso, usá el diagnóstico de abajo.

## 6. Probá el ciclo completo

- [ ] **Antes de empezar.** Usuario autorizado para formularios y configuración de la regla, con `arca.issue` para habilitar la emisión, resolver revisiones y anular. Verificá si la regla se ejecuta al recibir o al aprobar. Usá sólo destinatarios de prueba y desmarcá «Mandar copia al cliente».
- [ ] **Vista previa.** Agregá «Factura» desde la biblioteca, revisá «Clientes» y las tablas, publicá y cargá desde la app. Usá un producto de ensayo, cantidad 2 y precio unitario $ 500,00, consumidor final si el perfil lo admite. Verificá cálculo, clase, fecha, destinatario y punto de venta. Para servicios, agregá período y vencimiento. La condición fiscal determina la clase. Una única CUIT no demuestra A, B y C.
- [ ] **Cancelar.** Elegí «No emitir» y verificá que no se haya autorizado un comprobante. Repetí con un pedido distinto. Si el formulario ejecuta una regla al enviar, tratá el envío como acción con efecto.
- [ ] **Autorizar en prueba.** Confirmá sólo en homologación. Verificá número, CAE de prueba, vencimiento, importes, QR, PDF privado y resultado en la respuesta del formulario. Contrastá mediante consulta del comprobante en el mismo ambiente. Si no hay consulta en la interfaz, verificá con el adaptador de integración antes de marcarla probada.
- [ ] **Corregir.** Anulá desde la respuesta mediante nota de crédito. Verificá clase e importe, asociación al original y que una segunda acción no duplique la nota. Conservá ambos documentos.
- [ ] **Repetir por canal.** Enviá el formulario a una cuenta de prueba de WhatsApp, completá los ítems, revisá el resumen y recuperá el PDF. Verificá que un botón viejo no vuelva a emitir. Completá «Fecha», confirmá el mismo día y contestá «No emitir» a todo «¿La emito?» pendiente antes de cerrar o reconectar el laboratorio: hasta la tarea V3 de entregas, la confirmación no queda atada al ambiente. Este recorrido usa formularios. La conversación libre se planifica [por separado](2026-12-18-arca-asistente.md).
- [ ] **Ampliar.** Ejecutá la matriz de [C, A y B y sus notas](verificacion-y-produccion.md#arca-homologación-y-cuentas-reales) con perfiles adecuados. Guardá cada combinación aprobada, rechazada o bloqueada por falta de perfil. Forzá cortes y carreras sólo contra el simulador.

## 7. Probá la representación de otra CUIT

Usá otro laboratorio para conservar lo anterior. La autorización de homologación no acredita el mandato ni los permisos de producción.

1. Identificá al firmante personal y a la empresa de prueba autorizada. Configurá sólo en ese laboratorio `Arca:Platform:Cuit` con la CUIT personal de WSASS y `Arca:Platform:Name` con una etiqueta de prueba. Reiniciá la aplicación. Verificá que no cambió otra instalación.
2. Elegí delegación guiada, **Homologación**, la CUIT de la empresa como emisora y otro alias. El pedido debe llevar la CUIT personal del firmante. Repetí el alta del certificado en WSASS.
3. Autorizá constancia con la CUIT personal como representada. Todavía no autorices `wsfe` para la empresa.
4. Control negativo primero, en el laboratorio aislado. Subí el certificado y consultá los puntos de venta, que es una consulta autenticada: tiene que decir que la empresa no delegó Facturación. La prueba de disponibilidad no lleva credenciales y da verde igual. Hacelo antes de autorizar: si la autorizás y después la revocás, el ticket guardado sigue incluyendo a la empresa hasta 12 horas y los puntos de venta quedan tres minutos en caché. Diferenciá alias sin servicio de empresa no incluida en el ticket. Registrá lo visto sin guardar el token.
5. Autorizá `wsfe` con la CUIT de la empresa como representada. No uses «Aceptación de designación» de producción para esta prueba. Esperá diez minutos antes de volver a probar: WSAA de homologación no entrega otro ticket en ese plazo y la app lo informa con la hora en que se puede reintentar. Después verificá la delegación, el padrón de la empresa y sus puntos de venta, y confirmá en el comprobante de prueba que el emisor es la empresa. Nunca pruebes con CUIT elegidas al azar.
6. Repetí para un segundo cliente en su propia instalación si hay autorización. Un operador no debe poder consultar, descargar ni emitir documentos del otro cliente.

## Si te trabás

| Síntoma | Qué revisar | Cuándo seguir |
| --- | --- | --- |
| WSASS rechaza el pedido | Alias ya usado, bloque incompleto, formato, CUIT de la sesión y del pedido | Cuando el portal devuelva el certificado correspondiente |
| La app rechaza el certificado | Misma instalación y pedido vigente, PEM, CUIT, vigencia y emisor. Comparar el CN real con `Arca:Testing:IssuerCommonName` sin desactivar la validación | Al identificar la causa y pasar la prueba |
| No responde el padrón | Autorización exacta, reloj, DNS, TLS y destino. El 20/12 los hosts `arca.gob.ar` de homologación no resolvían y el [manual WSFEv1 4.8](https://www.arca.gob.ar/ws/documentacion/manuales/manual-desarrollador-ARCA-COMPG.pdf) publicaba `wswhomo.afip.gov.ar`. No cambies el host de la configuración sin una respuesta válida del nuevo. Si la constancia trae errores o no conoce la CUIT, anotalo: la conexión no debe quedar activa con una condición inventada | Con una respuesta de homologación válida |
| WSAA informa ticket vigente | Respetar la espera indicada y reutilizar el ticket válido. Revisar reloj y anillo de claves | Al vencer el bloqueo o recuperarse el ticket |
| Sin puntos de venta o sin autorización | Confirmar representado, servicio y respuesta de `FEParamGetPtosVenta` del [manual WSFEv1](https://www.arca.gob.ar/ws/documentacion/manuales/manual-desarrollador-ARCA-COMPG.pdf). Registrar el bloqueo y consultar soporte de homologación | Cuando exista una opción válida en el selector. No crear un punto real para resolverlo |
| Tiempo de espera después de confirmar | Conservar operación, número y estado. Consultar y conciliar el mismo pedido. Si hay CAE pero falta PDF, recuperar sólo el PDF | Cuando se sepa el resultado, sin volver a iniciar la venta |

## Registro mínimo de una prueba

Una fila por caso en un registro privado. En el plan público sólo el identificador anónimo y la conclusión.

| Caso | Versión y fecha | Ambiente y perfil | Paso y canal | Esperado | Observado y referencia protegida | Estado y siguiente acción |
| --- | --- | --- | --- | --- | --- | --- |
| H01 | Por completar | Homologación, propio | Alta y dos autorizaciones | Conexión activa | Sin ejecutar | Pendiente |
| H02 | Por completar | Homologación, propio | Factura y nota desde app | Una de cada clase de documento, asociadas | Sin ejecutar | Depende de H01 |
| H03 | Por completar | Homologación, propio | Formulario WhatsApp | PDF correcto, sin duplicar | Sin ejecutar | Depende de H02 y canal de prueba |
| H04 | Por completar | Homologación, representado | Emisión y control negativo | Sólo opera para el autorizado | Sin ejecutar | Depende de segunda CUIT y alta aislada |

Al terminar, cerrá el portal y las sesiones de prueba. Si usaste Aspire, ejecutá `aspire stop`. Conservá la base y el anillo bajo resguardo si vas a continuar. El pase a producción es un alta independiente, con autorización explícita y certificado distinto.
