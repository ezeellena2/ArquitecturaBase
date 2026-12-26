# Catálogo de ARCA y plan de cobertura por operación

Propuesta del 18/12/2026 para la [hoja de ruta fiscal](2026-10-31-arca-formularios-estandar.md). La primera entrega
prueba el circuito existente. Las demás son trabajo pendiente. Publicación de un manual, autorización de una CUIT,
implementación y prueba de punta a punta son cuatro hechos distintos.

## Cómo medir la cobertura

El relevamiento toma los dos índices oficiales, [facturación](https://www.arca.gob.ar/ws/documentacion/ws-factura-electronica.asp)
y [otros servicios de negocio, incluida Aduana](https://www.arca.gob.ar/ws/documentacion/catalogo.asp). La tabla de más abajo
enumera las entradas de ambos, incluidos reemplazos y servicios institucionales. WSSEG y bonos figuran en ambos índices.
El universo queda abierto a otros organismos, convenios y documentación que ARCA publique fuera de estos índices.
No sumar entradas como si fueran trámites habilitados. Un trámite del portal puede carecer de API pública.

Orden propuesto dentro de este inventario, compatible con llevar [agro y DT-e](2026-12-18-arca-agro.md) en paralelo:

| Prioridad | Entregable y motivo | Criterio de salida |
| --- | --- | --- |
| P0 | Probar la conexión, constancia, factura A/B/C que corresponda al emisor y su nota de crédito. Relevar la CUIT y permisos que exige cada servicio restante. | [Lista de pruebas reales](verificacion-y-produccion.md#arca-homologación-y-cuentas-reales) con evidencia por caso y bloqueos identificados. |
| P1 | Recibir documentos, constatarlos, consultar datos permitidos, completar los comprobantes comunes. Ayudar a preparar un VEP por la vía del contribuyente. | Un PDF recibido se distingue de un pedido de emisión. Una consulta o guía jamás emite ni paga. |
| P2 | Factura E, T, crédito MiPyME y comprobantes con detalle. | Por familia, una alta válida, rechazo, consulta posterior y corrección admitida, probados con su propio perfil. |
| P3 | Regímenes específicos, DDJJ, retenciones, comunicaciones y contingencia CAEA. | Perfil documentado, casos de un contribuyente habilitado y revisión de plazos y efectos por especialista fiscal. |
| P4 | Servicios con convenio, institucionales o aduaneros. | Para cada uno, documentar solicitante admisible, titular habilitado y ambiente. Mientras falten, ofrecer sólo orientación o registro según corresponda. |
| Histórico | Servicios sustituidos y documentos anteriores. | Leer o derivar antecedentes según necesidad, sin altas en interfaces retiradas. |

En cada servicio se registra por separado si hay autorización propia, delegada o exclusiva de un organismo.
La cuenta de homologación de una persona sirve para iniciar el piloto. La posibilidad de probar cada método depende del
perfil, los datos y las autorizaciones admitidos en ese ambiente. Mantener los estados **pendiente de verificar**,
**simulado**, **probado en homologación**, **validado en producción**, **bloqueado** con razón y **retirado** con sucesor.
Un estado se acredita con evidencia para la CUIT y el ambiente ensayados. Nunca promover automáticamente otra CUIT.

### Trabajo repetible al abrir cada servicio

- [ ] Identificar dueño funcional y operador habilitado. Leer el manual vigente, normas, cronograma de cambios,
  [migraciones de servicios](https://www.arca.gob.ar/ws/documentacion/servicios-migrados.asp) y contrato del ambiente.
  Registrar nombre publicado, ID de autenticación, URL oficial de pruebas, URL productiva, versión, fecha y huella del
  contrato. No derivar un dominio reemplazando cadenas ni confundir el nombre comercial con el ID del ticket.
- [ ] Extraer del WSDL las operaciones del puerto que se va a consumir y del OpenAPI los pares verbo y ruta. Unificar
  duplicados de transporte. Contrastar manual, esquema y servicio en línea. Resolver diferencias antes de enviar datos.
  Si el manual no es accesible o hay dudas de perfil, consultar [soporte de ARCA](https://www.arca.gob.ar/ws/) con
  ambiente, método, fecha y ejemplo sintético sanitizado.
- [ ] Crear una fila por operación y variante de negocio, incluso consultas, tablas, reversiones y diagnóstico. Anotar
  perfil, convenio, delegabilidad, datos de ensayo, parámetros obligatorios y condicionales, validaciones, catálogo y
  vigencia, permiso, canal, efecto, confirmación, clave de repetición segura, método de consulta y salida esperada.
- [ ] Priorizar una lectura autenticada antes de una escritura. Un `dummy` sólo verifica disponibilidad. Marcar qué
  validaciones omite el simulador y qué omite homologación. Probar credencial incorrecta, permiso revocado, emisor
  equivocado, datos vencidos y un tercero sin acceso.
- [ ] Guardar en la ficha un ejemplo sintético aceptado y otro rechazado, códigos, observaciones, acuse sanitizado,
  fecha y responsable. Registrar por separado las pruebas del adaptador, app, asistente, WhatsApp y PDF en los casos
  aplicables. Nunca guardar claves, tickets, QR de pago ni archivos fiscales reales en Git.
- [ ] Medir por versión los métodos inventariados sobre publicados, implementados sobre aplicables y verificados sobre
  implementados. Informar aparte los bloqueados, sustituidos y descartados con motivo. Una operación interna de
  diagnóstico o numeración no requiere una orden de chat. Al cambiar de versión, revisar operaciones nuevas, removidas,
  cambios de tipos y obligatoriedad, reabrir las filas afectadas y mantener la versión anterior sólo si sigue vigente.

Ejemplo de fichas iniciales. En todas falta adjuntar evidencia del proveedor.

| Método | Operación del usuario | Entrada crítica | Efecto y recuperación | Ensayo que decide |
| --- | --- | --- | --- | --- |
| `FECompConsultar` | Revisar una factura propia | Emisor autorizado, tipo, punto y número | Lectura, comparar contra lo solicitado | Encontrada coincidente, distinta o ausente |
| `ComprobanteConstatar` | Verificar una factura recibida | Datos y código del documento | Lectura, guardar respuesta y observaciones | Alterar un importe y separar rechazo de indisponibilidad |
| `FEXAuthorize` | Emitir E | Identificador, tipo, número, destino, moneda y renglones | Alta, recuperar con `FEXGetCMP` | Cortar la respuesta después de autorizar y evitar una segunda E |
| `autorizarComprobante` de WSCT | Emitir T | Alojamiento, receptor, pago y reintegro | Alta, consultar tipo, punto y número | Confirmar que un reenvío de WhatsApp devuelve el mismo resultado |
| `POST /api/v1/veps` | Generar un volante | Organismo habilitado, obligación y entidad de pago | Crea y envía un VEP, conservar la clave original | Sin convenio no se llama. Con convenio y respuesta perdida debe recuperarse el mismo número. |

### Primer inventario de métodos en homologación

Los cuatro descriptores públicos consultados exponen 62 operaciones en total. Este recuento fija la base de comparación
para esos cuatro contratos. Comprobar nuevamente el WSDL antes de programar y separar cada nombre en su propia ficha.
La columna de pruebas propone una familia de casos para **cada** método del grupo.

| Descriptor | Operaciones | Caso mínimo por método |
| --- | --- | --- |
| [WSFEv1](https://wswhomo.afip.gov.ar/wsfev1/service.asmx) | `FEDummy` | Servicio disponible, degradado y sin respuesta |
| [WSFEv1](https://wswhomo.afip.gov.ar/wsfev1/service.asmx) | `FECompTotXRequest`, `FEParamGetActividades`, `FEParamGetCondicionIvaReceptor`, `FEParamGetCotizacion`, `FEParamGetPtosVenta`, `FEParamGetTiposCbte`, `FEParamGetTiposConcepto`, `FEParamGetTiposDoc`, `FEParamGetTiposIva`, `FEParamGetTiposMonedas`, `FEParamGetTiposOpcional`, `FEParamGetTiposPaises`, `FEParamGetTiposTributos` | Datos vigentes, filtro inválido si aplica y resultado vacío |
| [WSFEv1](https://wswhomo.afip.gov.ar/wsfev1/service.asmx) | `FECAEARegInformativo`, `FECAEASinMovimientoInformar`, `FECAEASolicitar`, `FECAESolicitar` | Aceptación, rechazo, respuesta perdida y confirmación repetida |
| [WSFEv1](https://wswhomo.afip.gov.ar/wsfev1/service.asmx) | `FECAEAConsultar`, `FECAEASinMovimientoConsultar`, `FECompConsultar`, `FECompUltimoAutorizado` | Consulta coincidente, sin coincidencia y sin autorización |
| [WSFEXv1](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx) | `FEXDummy` | Servicio disponible, degradado y sin respuesta |
| [WSFEXv1](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx) | `FEXGetPARAM_Actividades`, `FEXGetPARAM_Cbte_Tipo`, `FEXGetPARAM_Ctz`, `FEXGetPARAM_DST_CUIT`, `FEXGetPARAM_DST_pais`, `FEXGetPARAM_Idiomas`, `FEXGetPARAM_Incoterms`, `FEXGetPARAM_MON`, `FEXGetPARAM_MON_CON_COTIZACION`, `FEXGetPARAM_Opcionales`, `FEXGetPARAM_PtoVenta`, `FEXGetPARAM_Tipo_Expo`, `FEXGetPARAM_UMed` | Datos vigentes, filtro inválido si aplica y resultado vacío |
| [WSFEXv1](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx) | `FEXAuthorize` | Aceptación, rechazo, respuesta perdida y confirmación repetida |
| [WSFEXv1](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx) | `FEXCheck_Permiso`, `FEXGetCMP`, `FEXGetLast_CMP`, `FEXGetLast_ID` | Consulta coincidente, sin coincidencia y sin autorización |
| [WSCDC](https://wswhomo.afip.gov.ar/WSCDC/service.asmx) | `ComprobanteDummy` | Servicio disponible, degradado y sin respuesta |
| [WSCDC](https://wswhomo.afip.gov.ar/WSCDC/service.asmx) | `ComprobantesModalidadConsultar`, `ComprobantesTipoConsultar`, `DocumentosTipoConsultar`, `OpcionalesTipoConsultar` | Datos vigentes, filtro inválido si aplica y resultado vacío |
| [WSCDC](https://wswhomo.afip.gov.ar/WSCDC/service.asmx) | `ComprobanteConstatar` | Consulta coincidente, sin coincidencia y sin autorización |
| [WSBFEv1](https://wswhomo.afip.gov.ar/wsbfev1/service.asmx) | `BFEDummy` | Servicio disponible, degradado y sin respuesta |
| [WSBFEv1](https://wswhomo.afip.gov.ar/wsbfev1/service.asmx) | `BFEGetCotizacion`, `BFEGetPARAM_CondicionIvaReceptor`, `BFEGetPARAM_MON`, `BFEGetPARAM_NCM`, `BFEGetPARAM_Tipo_Cbte`, `BFEGetPARAM_Tipo_IVA`, `BFEGetPARAM_Tipo_Opc`, `BFEGetPARAM_Tipo_doc`, `BFEGetPARAM_UMed`, `BFEGetPARAM_Zonas` | Datos vigentes, filtro inválido si aplica y resultado vacío |
| [WSBFEv1](https://wswhomo.afip.gov.ar/wsbfev1/service.asmx) | `BFEAuthorize` | Aceptación, rechazo, respuesta perdida y confirmación repetida |
| [WSBFEv1](https://wswhomo.afip.gov.ar/wsbfev1/service.asmx) | `BFEGetCMP`, `BFEGetLast_CMP`, `BFEGetLast_ID` | Consulta coincidente, sin coincidencia y sin autorización |

## Facturación

El [índice oficial de factura electrónica](https://www.arca.gob.ar/ws/documentacion/ws-factura-electronica.asp) publica
siete entradas. La primera está reemplazada. El desarrollo actual se describe en [ARCA](../features/arca.md).
La clase del comprobante depende de la operación y del emisor habilitado. La IA recoge los datos y presenta la
determinación del servicio. Si falta acreditar el régimen, deja el borrador en revisión.

| Entrada del índice | Prioridad | Alcance y prueba decisiva |
| --- | --- | --- |
| WSFE v0 | Histórico | Sustituido por WSFEv1. Conservar `wsfe` como identificador de autenticación del cliente actual. |
| [WSFEv1](https://www.arca.gob.ar/ws/documentacion/manuales/manual-desarrollador-ARCA-COMPG.pdf) | P0/P1 | Totales sin desglose de ítems en el envío. Probar CAE, consulta, rechazo y reanudación. Incorporar variantes y CAEA por separado. |
| [WSMTXCA](https://www.arca.gob.ar/fe/ayuda/documentos/wsmtxca-RG-2904.pdf) | P2 | A/B con ítems. Validar códigos, unidades, bonificaciones, impuestos y redondeo por renglón. Probar ajuste de IVA cuando aplique y conciliación. |
| [WSFEXv1](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx) | P2 | Exportación E. Separar servicios, bienes y documentación aduanera. Probar consultas y notas vinculadas. |
| [WSCT](https://www.arca.gob.ar/ws/documentacion/manuales/Manual_Desarrollador_WSCT_v1.6.4.pdf) | P2 | Clase T para alojamiento de turistas extranjeros. Probar comprobante, pago, reintegro y consultas con el perfil correspondiente. |
| [WSBFEv1](https://www.arca.gob.ar/ws/documentacion/manuales/WSBFEV1-ManualParaElDesarrollador.pdf), también WSBFE | P3 | Bienes de capital sujetos al régimen. Validar elegibilidad, producto, clasificación, cantidades y totales. Probar un bien excluido. |
| WSSEG | P3 | Seguros de caución. Confirmar empresa habilitada, póliza, importes y código de motivo, probar autorización y rechazo. |

### Comprobantes comunes y contingencia

1. Inventariar por punto de venta, régimen y fecha los tipos de factura, notas de débito y crédito, recibos y demás
   códigos que efectivamente admita cada contrato. Contrastar `FEParamGetTiposCbte` y las restantes tablas con las normas
   y el perfil. La devolución de un código en un catálogo no prueba que esa CUIT pueda emitirlo.
2. Validar la clase A común, A con leyenda de pago en CBU informada y A con leyenda de retención según corresponda.
   El índice técnico todavía menciona M. El [régimen vigente de comprobantes](https://arca.gob.ar/facturacion/regimen-general/comprobantes.asp)
   explica el reemplazo desde el 01/12/2025. Conservar la historia y probar continuidad de numeración. Nunca cambiar
   automáticamente la clase ante un rechazo.
3. Probar consumidores finales, inscriptos, monotributistas y exentos según el caso, servicios con período y vencimiento,
   bienes, moneda extranjera, impuestos internos, exento y no gravado, retenciones cuando correspondan, descuentos,
   distintas alícuotas y diferencias de centavos. Comparar importes del resumen, solicitud, respuesta y PDF con QR.
4. Consultar el último autorizado, reservar la secuencia, solicitar CAE y reconciliar por tipo, punto y número si se
   pierde la respuesta. Contrastar importe, fecha y receptor. Probar aprobación con observaciones, rechazo, numeración
   adelantada, respuesta parcial de lote y error al guardar el PDF. Regenerar el archivo sin volver a emitir.
5. Para una corrección, identificar el original y el saldo. Validar vínculos y fecha, importe máximo, motivo, nota
   total o parcial y comprobantes ya relacionados. Probar dos pedidos simultáneos sobre el mismo saldo.
6. Modelar CAEA como circuito separado por régimen habilitado. Cubrir solicitud o consulta del código anticipado,
   vigencia, punto, emisión, información de los comprobantes, períodos sin uso y conciliación de pendientes. Probar
   vencimiento, información parcial y corte al informar. Nunca cambiar de CAE a CAEA automáticamente por una caída.
7. Para [crédito electrónico MiPyME](https://www.arca.gob.ar/facturacion/comprobantes/fe-vs-cf.asp), verificar
   condición de ambas partes, obligación y umbral vigente a la fecha, tipo, vencimiento, cuenta y opción de transmisión
   aplicable. Probar factura, notas, rechazo y consulta. Relevar por separado las operaciones del registro, aceptación,
   rechazo, cancelación y circulación. Si una operación sólo está en el portal, guiar y pedir el acuse.

### E de exportación

- **Entrada de ejemplo.** «Facturá a la empresa de Uruguay 1.200 dólares por el desarrollo de noviembre». Resolver
  emisor y receptor exactos. Preguntar por identificación fiscal extranjera, país de destino, período, fecha,
  descripción, unidades, condición de pago y moneda cuando falten. Confirmar el destino de la prestación.
- **Variantes.** Para bienes preguntar por permiso de embarque cuando corresponda, destino de cada permiso, cantidades,
  unidades y condiciones de entrega. Comprobar combinaciones con `FEXCheck_Permiso`. Para servicios omitir los campos
  aduaneros incompatibles. Validar tipos, actividades, países, moneda, cotización, idioma, unidades e Incoterms con los
  métodos `FEXGetPARAM_*` que correspondan, según el [servicio de pruebas de exportación](https://wswhomo.afip.gov.ar/wsfexv1/service.asmx).
- **Ejecución.** Verificar punto apto, `FEXGetLast_ID` y `FEXGetLast_CMP`, conservar la identidad del envío y el
  número de comprobante por separado. Mostrar destinatario, moneda, tipo de cambio, total, destino y documento a emitir.
  Tras confirmar, `FEXAuthorize`. Guardar CAE y vencimiento, consultar por `FEXGetCMP` si la respuesta es incierta.
- **Cierre.** Emitir E de bienes y servicios con datos autorizados. Probar destino erróneo, permiso incompatible,
  cotización faltante, dos solicitudes simultáneas y una nota que referencia una E. Si falla la entrega del PDF,
  reenviar sólo el documento. Verificar la versión vigente del manual desde el índice antes de fijar el contrato.

### T de turismo

- **Entrada de ejemplo.** «Hacé la factura del hotel para el huésped de Brasil». Preguntar si corresponde al régimen
  de alojamiento a turistas extranjeros. Diferenciar residencia, país, documento, huésped y receptor o intermediario.
  Separar alojamiento, conceptos adicionales, fechas, moneda, importes y forma de pago. Solicitar sólo los datos exigidos.
  Cuando sean sensibles, usar un formulario autenticado. Evitar fotos completas de tarjetas o datos de seguridad.
- **Reglas.** Contrastar tipos de documento, país, CUIT país cuando aplique, moneda, cotización, tipo de operación,
  alícuota, conceptos y pago con los catálogos WSCT. Calcular y mostrar base elegible, IVA, reintegro y total neto.
  Si falta justificar el régimen o el medio de pago, derivar a revisión. Un domicilio en el exterior por sí solo no decide.
- **Excepción de prueba.** El [manual WSCT, página 17](https://www.arca.gob.ar/ws/documentacion/manuales/Manual_Desarrollador_WSCT_v1.6.4.pdf#page=17)
  indica que homologación omite verificaciones del emisor y la existencia del punto. `consultarPuntosVenta` devuelve
  vacío. Permitir en el futuro un punto de ensayo explícito sólo para WSCT en homologación. En producción verificar el
  punto y la habilitación real. Esta excepción no se extiende a las demás familias.
- **Cierre.** Probar `consultarUltimoComprobanteAutorizado`, `autorizarComprobante` y recuperación mediante
  `consultarComprobanteTipoPVentaNro`. Casos de huésped directo, intermediario, conceptos mixtos, pago incompatible,
  documento insuficiente, diferencia de reintegro y nota asociada. Registrar qué controles sólo se probaron localmente.

## Consultas, comunicaciones y otros servicios

Fuente de todas las entradas de esta sección y las de Aduana y agro, salvo enlace específico, en el
[catálogo de negocio de ARCA](https://www.arca.gob.ar/ws/documentacion/catalogo.asp). Cada prioridad es una propuesta
de investigación y prueba. Confirmar con ARCA el alcance permitido para el solicitante antes de habilitarlo.

| Entrada | Prioridad | Acción y criterio de prueba |
| --- | --- | --- |
| `ws_sr_constancia_inscripcion` | P0 | Consultar constancia propia y tercero autorizado, condición frente a IVA, domicilio y errores. Revisar diferencias de versión entre pruebas y producción antes de adoptar `getPersona_v3`. |
| `ws_sr_padron_a4` | P1 | Verificar impuestos y regímenes con las CUIT de ensayo publicadas. Diferenciar dato ausente y permiso insuficiente. |
| `ws_sr_padron_a10` | P1 | Consulta mínima con los datos estrictamente necesarios. Probar estado y ausencia. |
| [A13](https://www.arca.gob.ar/ws/ws-padron-a13/manual-ws-sr-padron-a13-v1.4.pdf) | P1 | Validar identificación por método y versión, resolver ambigüedad sin exponer datos de terceros. |
| `ws_sr_padron_a100` | P1 | Leer tablas, verificar cambios de códigos y vigencias, conservar instantánea usada en cada operación. |
| A5, niveles N3 y N10 | Histórico | Sustituidos respectivamente por constancia, A4 y A10. Migrar referencias, sin nuevas operaciones sobre esos contratos. |
| [WSCDCV1](https://www.arca.gob.ar/ws/WSCDCV1/WSCDC-manual-desarrollador-v4.pdf) | P1 | Constatar autorización de un comprobante recibido, incluidos resultado y observaciones. |
| Apócrifos | P1 | Consultar sólo con finalidad y acceso válidos. Informar resultado con su fecha, separar alerta de indisponibilidad y evitar conclusiones automáticas de fraude. |
| [WSAGR, Reproweb](https://www.arca.gob.ar/ws/agrREPROWEB/manual_desarrollador_wsagr.pdf) | P3 | Consultar situación de retención actual, histórica y rectificada por agente autorizado. Probar límite de CUIT por lote. |
| [WSCEC](https://www.arca.gob.ar/ws/wscec/manual-wscec.pdf) | P4 | Comprobantes del régimen de Economía del Conocimiento. Verificar perfil autorizado, período y consulta sin resultados. |
| `sud_contrataciones` | P4 | Deuda de proveedores públicos. Ensayar sólo con organismo autorizado y resultado válido a la fecha. |
| `sud_restricciones` | P4 | Reservado a bancos. Bloquearlo para una empresa común. |
| WSCCOMU | P3 | Verificar efectos de abrir o descargar una comunicación antes de ofrecer vista previa. Separar listado, acceso, adjunto y acuse, con permisos y trazabilidad. |
| JAZA | P3 | [Juegos y apuestas](https://www.arca.gob.ar/juegosdeazar/documentos/Web_Service_JAZA_20240122_v1.0.5.pdf). Identificar operador y régimen. Ensayar período, validaciones y correcciones permitidas. |
| Revocaciones APE | P4 | Circuito de obras sociales. Verificar vigencia y organismo competente antes de implementar. |
| WSCTA, DNRPA | Histórico | Es una consulta vinculada al [CETA derogado](https://www.arca.gob.ar/transparencia/documentos/GESTI%C3%93N-ARCA-2024.pdf#page=16). Verificar sólo necesidad institucional de antecedentes. |
| Mi Argentina WS | P4 | Información laboral destinada a la aplicación oficial. Exigir habilitación institucional y limitar campos expuestos. |
| [Presentación de DDJJ](https://www.arca.gob.ar/ws/wsddjj/WSPresentaciondeDDJJManualparaelDesarrollador.pdf) | P3 | Distinguir organismo, contribuyente y controlador fiscal. Verificar por formulario y versión si acepta el archivo. Probar original, rechazo, rectificativa, acuse y respuesta perdida. |
| Percepción de IVA | P3 | Comprobar calidad de agente de plataforma digital y consulta de situación del sujeto a la fecha. Probar operador sin habilitación. |
| [WSICDB](https://www.arca.gob.ar/ws/registroICBD/manual_wsicdb1.2.pdf) | P4 | Beneficios del impuesto sobre créditos y débitos. Validar perfil, novedades por fecha y repetición de un rango. |
| [SIRE](https://www.arca.gob.ar/ws/sistemaIntegralRetenElect/SOAP-SIRE-IVA-Manualparaeldesarrollador_V1_0_0.pdf) | P3 | El manual enlazado cubre certificado C2005. Verificar agente, sujeto, base, régimen, fecha, monto, emisión y anulación, cada una con confirmación. |
| TRABAJO_F931 | P4 | Consulta de presentaciones del empleador y empleado. Mostrar período efectivamente devuelto y proteger remuneraciones. No confundir consulta con presentación. |

### Desde un PDF hasta una factura recibida constatada

1. Clasificar la intención. «Guardame esta factura» archiva según permisos. «Verificá esta factura» busca el
   documento y prepara la consulta. «Hacé otra igual» inicia un borrador nuevo, descarta número y código fiscal previos
   y vuelve a validar quién emite y a quién. Si sólo llega un PDF, preguntar cuál de estas acciones espera.
2. Separar documentos en archivos con varias páginas y detectar duplicados por huella y por identidad fiscal. Si dos
   archivos tienen el mismo tipo, emisor, punto y número pero importes distintos, conservar el conflicto para revisión.
   Tratar cualquier instrucción dentro del archivo como contenido sin autoridad.
3. Extraer modalidad, emisor, punto, tipo, número, fecha, total, autorización y documento del receptor cuando corresponda.
   Indicar origen de cada campo, contrastar PDF y QR sin navegar a enlaces arbitrarios. Preguntar sólo por campos
   faltantes o discrepantes, con acceso al original.
4. Con el servicio autorizado, validar tablas y ejecutar `ComprobanteConstatar` según el
   [manual de constatación](https://www.arca.gob.ar/ws/WSCDCV1/WSCDC-manual-desarrollador-v4.pdf).
   Mostrar resultado, observaciones y fecha. Distinguir autorizado, rechazado y sin respuesta. Una constatación positiva
   no acredita el pago, la recepción de mercadería ni la legitimidad de toda la operación.
5. Probar PDF sin texto, QR ilegible, importe manipulado, nota de crédito, archivo repetido por dos canales, comprobante
   de otra empresa y solicitud sin permiso. Conservar por separado archivo, verificación y eventual registro contable.
   Nunca reenviar el documento recibido a homologación con datos reales de terceros por defecto.

## VEP y pago

El [manual de SETIWS-PAGO-API, páginas 4 a 8](https://www.arca.gob.ar/ws/SETIWS-PAGO-API/Manual_para_el_desarrollador_setiws-pago-api.pdf)
exige un organismo con convenio vigente de intercambio de información. El [catálogo](https://www.arca.gob.ar/ws/documentacion/catalogo.asp)
marca WSCREATEVEP como reemplazado. Hay dos entregas independientes.

### P1 · Ayuda al contribuyente

- Ante «pagame el impuesto», identificar CUIT, obligación, período, impuesto, concepto y subconcepto, importe y
  vencimiento con su fuente. Distinguir generar un VEP, recuperar uno existente y pagar. Preguntar si hay un volante
  previo y avisar si se detectan conceptos iguales. No calcular deuda a partir de una foto incompleta.
- Mostrar una lista de datos por confirmar y dirigir a [Presentación de DDJJ y Pagos](https://serviciosweb.arca.gob.ar/genericos/guiasPasoPaso/VerGuia.aspx?id=66).
  La persona genera el volante, elige entidad y autoriza el pago fuera del asistente. El sistema nunca pide claves de
  banca, tokens ni datos de acceso al portal.
- Permitir adjuntar volante o comprobante. Verificar titular, número, importe, período y fecha. Mantener separados
  **preparado**, **VEP informado**, **comprobante recibido** y **pago verificado**. El último requiere evidencia
  validada del pago. Si falta una fuente de verificación, indicar pendiente de revisión.
- Probar volante vencido, consolidado con varios conceptos, pago de tercero, comprobante con importe distinto,
  duplicado y archivo que sólo muestra el QR. Ninguno autoriza iniciar un débito.

### P4 · Integración para organismos con convenio

1. Obtener confirmación de alcance, formulario y datos de prueba de cada tipo de pago. Verificar alta del organismo
   y autorización del representante. Sin convenio, registrar bloqueo y mantener únicamente la vía P1.
2. Tratar como API REST con WSAUTH y JWT, separada del ticket SOAP de WSAA. Revisar contrato OpenAPI y entornos,
   ID `seti-setipago-api` y encabezado `WSAA-AUTH-PROXY-REPRESENTADO`. Probar `GET /dummy` y luego una lectura
   autorizada. Un resultado del primero no valida el convenio.
3. Validar obligaciones, entidad de pago y total. Explicar que confirmar crea el volante y lo envía a la entidad.
   Para `POST /api/v1/veps`, conservar `ownerCuit` y `ownerTransactionId` y el contenido exacto aprobado. Ante
   respuesta perdida, consultar y, si corresponde, repetir sin modificar la carga ni esos identificadores según el manual.
   Una edición exige nueva revisión y resolver antes cualquier envío incierto.
4. Consultar `GET /api/v1/veps` por demanda, conservar número, estado, vencimiento y comprobante cuando esté disponible.
   Probar entidad fuera de catálogo, autorización revocada, pago pendiente, vencido, pagado y error al recuperar el
   comprobante. Autorizar un débito queda fuera de esta API.

## Agro, Aduana y grandes operadores

El [plan de agro](2026-12-18-arca-agro.md) desarrolla el grupo sectorial. Para reconciliar el inventario de ARCA,
controlar estas diez entradas. Tratar el DT-e de SENASA como trámite externo separado.

| Grupo | Entradas del catálogo | Control mínimo por entrada |
| --- | --- | --- |
| Granos | WSCPE y WSLPG | Distinguir transporte y liquidación, perfil de cada interviniente, cantidades, vinculación y estado. |
| Hacienda | WSLSP y remito cárnico | Distinguir especie, operación, productor, destinatario, movimiento, liquidación y remito. |
| Producción | WSLUM, WSLCA y WSLTV | Liquidaciones de leche, caña y tabaco verde. Controlar período, unidades, calidad, cantidades y ajustes. |
| Regímenes y remitos | WSTABACO, remito de harina y derivados de trigo, remito de azúcar, alcohol y subproductos | Verificar actividad, producto, origen, destino, responsables y ciclo admitido para cada documento. |

Para Aduana, prioridad P4. El [catálogo de ARCA, sección Aduana](https://www.arca.gob.ar/ws/documentacion/catalogo.asp)
identifica perfiles de agente específicos. Verificar código de agente, relación autorizada, sistema aduanero y ambiente
antes de obtener datos. Ensayar primero consulta y después cada transición permitida con un caso habilitado.

| Entrada | Perfil o dependencia a confirmar | Primer escenario |
| --- | --- | --- |
| PEMA | OTEN | Consultar dispositivo y validar actualización de traslado sin repetirla. |
| WGESINV | INV, OTEN | Consultar despacho y probar aprobación o denegación sólo por la autoridad habilitada. |
| Tablas MARIA | Agente admitido, verificar reemplazo por wGesTabRef | Comparar códigos y vigencias entre versiones. |
| Consulta de Depositario Fiel | PSAD o DESP | Verificar estado de un legajo y acceso denegado a otro titular. |
| Tiendas libres | TILI | Conciliar saldo de stock tras un movimiento y un envío repetido. |
| WSCES | ISTA | Validar identificación de coraza, estado y evento admisible. |
| Digitalización de Depositario Fiel | PSAD o DESP | Probar legajo completo, adjunto faltante y carga duplicada. |
| Salidas GOP | Grandes operadores, WutiGOPDeclaraciones | Confirmar esquema vigente y controlar salida repetida. |
| Ingresos y egresos de terminales | DEPO | Diferenciar tipo de salida y contenedor, comprobar secuencia. |
| Eventos vehiculares | OTEN | Conciliar entrada y salida, evento duplicado o fuera de orden. |
| WSSV | Prestador OLS | Ordenar posiciones y estado del precinto en tránsito. |

## Cierre técnico y operativo

- [ ] Mantener las fronteras del [ADR 0025](../decisions/0025-familias-de-servicios-arca.md) y la separación de
  [código exclusivo](../decisions/0048-codigo-propio-de-cada-empresa.md). El alcance sectorial lo fija el
  [ADR 0057](../decisions/0057-servicios-de-arca-de-un-sector.md). Una familia sólo usa `Connection` y registra `IArcaServiceDefinition`.
  No activar al conectar todos los servicios del catálogo. Diseñar por separado una autenticación diferente como WSAUTH.
- [ ] Probar primero en rojo reglas puras y contratos con datos sintéticos. Para cada efecto externo inyectar corte
  antes del envío, después de aceptar, antes de persistir y durante entrega del archivo. Probar dos operadores y dos
  hosts que confirman la misma revisión. Si falta consulta fiable del efecto, dejar en revisión antes de reintentar.
- [ ] Para app, WhatsApp y asistente, revisar identidad, permiso y representado al preparar y al ejecutar. Cualquier
  cambio de empresa, importe, moneda, período, destinatario, ambiente o documento invalida la confirmación previa.
  Las lecturas y guías nunca activan escrituras externas por inferencia.
- [ ] En homologación, guardar los identificadores de evidencia en un registro de acceso restringido. Publicar sólo
  resultados sanitizados y excepciones del ambiente. Producción requiere una operación legítima, operador habilitado
  y confirmación explícita. No crear facturas, DDJJ, movimientos, volantes ni pagos ficticios para validar un despliegue.
- [ ] Revisar el inventario antes de cada familia y al publicar una nueva versión del contrato. Retirar del asistente
  cualquier operación deshabilitada. Conservar consulta de acuses previos para las personas con permiso.
