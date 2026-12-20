# Volumen 2 — Fichas de hallazgos técnicos/fiscales, arquitectura, seguridad/concurrencia y sector agropecuario

> Parte de la [Auditoría integral ARCA, Agro e IA](../2026-12-18-auditoria-integral-arca-agro-ia.md). Cubre los entregables obligatorios **7 (Errores técnicos o fiscales encontrados)**, **8 (Riesgos de arquitectura)**, **9 (Riesgos de seguridad, concurrencia y robustez)** y **13 (Auditoría profunda de operaciones agropecuarias, ganaderas, granarias y SENASA)**.
>
> **Todos los hallazgos (`AUD-01` a `AUD-38`) incluyen los 10 atributos obligatorios:** Identificador único, Severidad (`Crítica`, `Alta`, `Media`, `Baja`), Documento y sección afectada, Archivo y línea de código, Descripción precisa, Evidencia verificable, Consecuencia, Recomendación concreta, Dependencias y Criterio de aceptación.

---

## 7. Errores técnicos o fiscales encontrados en código y plan (`AUD-01` a `AUD-10`, `AUD-33`)

### `AUD-01` — Lista vacía de puntos de venta en Homologación bloquea globalmente toda la conexión ARCA (incluido Padrón y futuras familias)
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-homologacion.md` (§5 paso 3 y §Si te trabás), `docs/plans/2026-12-18-arca-catalogo.md` (§T de turismo, L157-160), `docs/plans/2026-12-18-arca-agro.md` (§AG1 paso 3, L60-62).
- **Archivo y línea de código:**
  - [`PointOfSaleZone.tsx`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/invoicing/PointOfSaleZone.tsx#L21-L70) y [`ArcaSettingsPage.tsx`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/connection/ArcaSettingsPage.tsx#L89-L95)
  - [`ArcaInvoicingServiceDefinition.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Channels/Invoicing/ArcaInvoicingServiceDefinition.cs#L32-L33)
  - [`ArcaConnection.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Domain/Modules/Arca/Connection/ArcaConnection.cs#L140-L152) y `ArcaServiceSessionIssuer.cs` (`OpenChosenAsync`, L56)
- **Descripción precisa:** Cuando se habilita `wsfe` en `Testing` y ARCA devuelve 0 puntos de venta en `FEParamGetPtosVenta` (situación normal en WSASS para CUITs personales que nunca sincronizaron puntos en homologación, y comportamiento **documentado oficialmente siempre vacío** en `WSCT` y `WSLSP` homologación), `PointOfSaleZone` devuelve `onReady(null)`, el botón «Activar la conexión» queda permanentemente deshabilitado, `ArcaConnection.Status` jamás pasa a `Active` y `OpenChosenAsync` bloquea con `Arca.Connection.NotActive` **a todas las familias instaladas**, impidiendo incluso consultar Padrón.
- **Evidencia verificable:** En `ArcaConnection.cs#L144-L146`, `(LastTestPassed, familiesComplete)` exige `(true, true)` globalmente para pasar a `Active`. En `PointOfSaleZone.tsx#L30-L41`, `query.data.length === 0` solo ofrece «Volver a buscar».
- **Consecuencia:** Alta probabilidad de bloqueo inmediato en el Día 1 al ejecutar `H01`–`H02`, e imposibilidad estructural de activar `WSCT` o `WSLSP` en `Testing`.
- **Recomendación concreta:** 1) Separar la disponibilidad de cada familia (`IsFamilyReady(service)`) de la activación de la conexión base (`Status == Active` cuando el certificado es válido y al menos un servicio responde). 2) Exclusivamente cuando `Environment == Testing` y la consulta de puntos de venta devuelva vacío (o en familias cuyos manuales documentan lista vacía en homologación), permitir ingresar un punto de venta de ensayo explícito (`1..99998`) marcado con insignia «Punto de ensayo (solo Homologación)», prohibiéndolo estrictamente en `Production`.
- **Dependencias:** Ninguna (debe resolverse antes o durante `Tarea 03 / H01`).
- **Criterio de aceptación:** Test de integración y escena de UI donde `FEParamGetPtosVenta` devuelve `[]` en `Testing`: el padrón sigue operativo, en `Testing` puede declararse un punto de ensayo explícito, y en `Production` `[]` exige alta real en ARCA sin permitir ingreso manual.

---

### `AUD-02` — Validación `Ordinal` rígida de `IssuerCommonName` sin validación criptográfica de cadena X.509 + rechazo de `.crt`/`.cer` en DER binario + host `afip.gov.ar` en Padrón Testing
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-homologacion.md` (§Si te trabás, L86-87), `docs/plans/2026-12-18-arca-entregas.md` (controles previos, L23), `docs/guides/configurar-arca.md` (L102-103).
- **Archivo y línea de código:**
  - [`ArcaCredentialService.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Connection/Security/ArcaCredentialService.cs#L41-L55) y `#L86-L90`
  - [`appsettings.json`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Api/appsettings.json#L77-L94)
  - `ArquitecturaBaseFront/src/features/arca/connection/CertificatePicker.tsx#L25-L36`
- **Descripción precisa:** Concurren tres defectos en la admisión de certificados y endpoints:
  1. `ArcaCredentialService.Inspect` (`#L46-L48`) valida el ambiente solo con `string.Equals(issuer, Environment(environment).IssuerCommonName, StringComparison.Ordinal)` contra `"Computadores Test"` / `"Computadores"`. No valida la firma criptográfica contra los certificados raíz/intermedios oficiales de la CA de AFIP/ARCA (`X509Chain` con `CustomTrustStore`), por lo que un certificado autofirmado falso con `CN=Computadores` pasa la inspección, mientras que un cambio de CN en la transición institucional AFIP -> ARCA (ej. `"ARCA Computadores"` o diferencia de capitalización) bloquea certificados legítimos.
  2. `Inspect` tampoco verifica `certificate.NotBefore.ToUniversalTime() > nowUtc` (con tolerancia de clock skew).
  3. `CertificatePicker.tsx` declara `accept=".crt,.cer,.pem"` y usa `file.text()`, y `Read()` (`#L88`) solo invoca `X509Certificate2.CreateFromPem`. En Windows es habitual guardar `.cer`/`.crt` en DER binario o `.p7b`; subirlo da `CertificateUnreadable`.
  4. `appsettings.json#L83` apunta `ws_sr_constancia_inscripcion` de `Testing` a `https://awshomo.afip.gov.ar/sr-padron/webservices/personaServiceA5`, mientras el manual vigente de ARCA publica `awshomo.arca.gob.ar` (como advierte la propia guía `2026-12-18-arca-homologacion.md#L87` sin haber actualizado ni parametrizado el fallback).
- **Evidencia verificable:** Líneas exactas citadas en `ArcaCredentialService.cs#L46-L53,#L88` y `appsettings.json#L79-L93`.
- **Consecuencia:** Fallo potencial en el paso 5 de `H01` al subir el `.crt` real o consultar el padrón de homologación, y debilidad criptográfica en la verificación del emisor del certificado.
- **Recomendación concreta:** 1) Anclar en recursos embebidos/configuración los certificados públicos de las Autoridades Certificantes de Homologación y Producción de AFIP/ARCA y validar `X509Chain` (`TrustMode = CustomRootTrust`, `RevocationMode = NoCheck` si no publican OCSP accesible), admitiendo lista de `AllowedIssuerCommonNames` durante la transición AFIP/ARCA. 2) Aceptar tanto PEM como DER binario en la subida (leyendo bytes/Base64 y detectando cabecera `-----BEGIN` vs ASN.1 `0x30`). 3) Validar `NotBefore <= nowUtc + 5m`. 4) Confirmar en `H01` la resolución DNS y TLS de `awshomo.arca.gob.ar` vs `awshomo.afip.gov.ar`.
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Tests unitarios con (a) certificado firmado por CA de prueba válida vs certificado autofirmado con mismo `CN=Computadores` (este último rechazado), (b) `.cer` en DER binario aceptado y normalizado a PEM, (c) `NotBefore` futuro rechazado.

---

### `AUD-03` — Mapeo fiscal defectuoso en Padrón (`ArcaCompanyDataPolicy`) clasifica sujetos con CUIT como `Consumidor Final (5)` y omite variantes de Monotributo e IVA
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/features/arca.md` (§Registry, L155; §Completar con ARCA, L252-260), `docs/plans/2026-12-18-arca-catalogo.md` (§Comprobantes comunes, L116).
- **Archivo y línea de código:** [`ArcaCompanyDataPolicy.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Services/Registry/ArcaCompanyDataPolicy.cs#L20-L36) y `ArcaRegistryClient.cs#L65`.
- **Descripción precisa:** `ArcaCompanyDataPolicy.VatCondition` (`#L20-L24`) solo evalúa tres casos booleanos: `person.IsMonotax` -> `Monotax (6)`, `TaxIds.Contains(30)` -> `RegisteredTaxpayer (1)`, `TaxIds.Contains(32)` -> `Exempt (4)`, y cualquier otro caso cae en `NotRegistered`, que `ReceiverVatCondition` (`#L30-L36`) convierte silenciosamente en **`5` (`Consumidor Final`)**. Esto comete dos errores fiscales:
  1. Ignora códigos válidos y obligatorios de `FEParamGetCondicionIvaReceptor` (**RG 5616**): `13` (Monotributista Social), `16` (Monotributo Trabajador Independiente Promovido), `15` (IVA No Alcanzado — ej. organismos públicos, fundaciones o actividades no alcanzadas sin código 32), `10` (IVA Liberado – Ley N° 19.640 Tierra del Fuego), `7` (Sujeto No Categorizado), `8`/`9` (Proveedor/Cliente del Exterior).
  2. Enviar a WSFEv1 un comprobante con `DocTipo = 80` (CUIT de persona jurídica o ente estatal no alcanzado) y `CondicionIVAReceptorId = 5` (Consumidor Final) o omitir caracterizaciones reales provoca rechazo de validación en ARCA (`10242`/`10243`) o emisión con encuadre tributario erróneo que queda persistido en el catálogo `Clientes`.
- **Evidencia verificable:** `ArcaCompanyDataPolicy.cs#L30-L36`: `_ => 5`.
- **Consecuencia:** Rechazos en WSFEv1 bajo vigencia estricta de RG 5616 o emisión de comprobantes con condición de IVA incorrecta guardada permanentemente en `arca.customers`.
- **Recomendación concreta:** Extraer categoría/tipo de monotributo (`6`, `13`, `16`) y regímenes/caracterizaciones de `getPersona_v2`/`v3` (Ley 19.640 -> `10`; persona jurídica sin IVA ni exención -> **no asumir `5` Consumidor Final automáticamente**: devolver `VatConditionUnclear` para que el operador elija explícitamente entre `15 IVA No Alcanzado`, `4 Exento` o `7 No Categorizado`).
- **Dependencias:** Revisar estructura XML completa devuelta por `getPersona_v2`/`v3` en `H01`.
- **Criterio de aceptación:** Tests unitarios en `ArcaCompanyDataPolicyTests` cubriendo los 11 códigos de `ArcaReceiverVatConditions` y verificando que una sociedad (`30-...`) sin impuesto `30` ni `32` jamás se clasifique en silencio como `Consumidor Final (5)`.

---

### `AUD-04` — Imposibilidad de emitir Factura A con leyenda («OPERACIÓN SUJETA A RETENCIÓN» `51–54` y «PAGO EN CBU INFORMADA») bajo RG 5762/2025 (reemplazo de Factura M)
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/features/arca.md` (L302-304, L358), `docs/plans/2026-12-18-arca-catalogo.md` (§Comprobantes comunes, punto 2, L112-115).
- **Archivo y línea de código:** [`ArcaVoucherClassPolicy.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Domain/Modules/Arca/Invoicing/ArcaVoucherClassPolicy.cs#L22-L24), `ArcaVoucherTypes.cs#L6-L16`, [`ArcaFiscalPdfRenderer.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Pdf/ArcaFiscalPdfRenderer.cs#L173-L200).
- **Descripción precisa:** Desde el `01/12/2025` (**RG 5762/2025**), ARCA eliminó la emisión de nuevas Facturas M y las sustituyó por: (a) **Factura A «OPERACIÓN SUJETA A RETENCIÓN»** (que reutiliza técnicamente los códigos `51` Factura, `52` ND, `53` NC, `54` Recibo) para contribuyentes que no acreditan solvencia o tienen inconsistencias, y (b) **Factura A «PAGO EN CBU INFORMADA»** (código `1/2/3` con opcional/modalidad CBU). Hoy `ArcaVoucherClassPolicy` asigna siempre `CbteTipo = 1` a cualquier RI frente a RI/Monotributo, `ArcaInvoicingSettings` no permite configurar el régimen de Clase A del emisor ni su CBU fiscal, y `ArcaFiscalPdfRenderer` no imprime ninguna de las dos leyendas reglamentarias obligatorias en cabecera.
- **Evidencia verificable:** `ArcaVoucherTypes.cs#L6-L16` solo mapea `{1, 3, 6, 8, 11, 13}`; `arca.md#L303` confirma que hoy ARCA rechaza con `10000` si el emisor no está autorizado a A común.
- **Consecuencia:** Cualquier empresa o profesional Responsable Inscripto nuevo (o alcanzado por RG 5762) queda 100 % bloqueado para facturar a otros RI o monotributistas en producción.
- **Recomendación concreta:** Incorporar en `ArcaInvoicingSettings` la modalidad Clase A del emisor (`StandardA`, `RetentionSubjectA_51`, `InformedCbuA` + CBU validada con `CbuNumber`), soportar códigos `51, 52, 53, 54`, renderizar las leyendas textuales exactas de la RG 5762 en el PDF fiscal y permitir notas sobre comprobantes históricos clase M anteriores al 01/12/2025.
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Emisión simulada y en homologación de tipos `1` (con y sin leyenda CBU) y `51`/`53`, verificando XML enviado a WSFEv1, numeración por secuencia propia (`51` es secuencia distinta de `1`) y leyendas reglamentarias en el PDF.

---

### `AUD-05` — Hardcodeo de `PES` / cotización `1`, `ImpTrib = 0` (sin percepciones ni impuestos internos), ausencia de `CanMisMonExt` (RG 5616) y de múltiples `CbtesAsoc` / `Actividades` (RG 5259)
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (L116-118), `docs/plans/2026-12-18-arca-agro.md` (§AG3 punto 3, L157-159).
- **Archivo y línea de código:** `ArcaVoucherRequestPolicy.cs#L19,#L60-L63,#L92,#L97`, `ArcaInvoicingClient.cs#L129-L161`, [`ArcaFiscalPdfRenderer.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Pdf/ArcaFiscalPdfRenderer.cs#L257,#L265,#L276).
- **Descripción precisa:** El motor de emisión actual tiene cinco restricciones fijas en código compilado:
  1. Moneda fija `"PES"` y `MonCotiz = 1m` (pese a que ya descarga el catálogo `arca.currencies`), sin consultar `FEParamGetCotizacion`, sin enviar **`<CanMisMonExt>` (`"S"`/`"N"`, obligatorio por RG 5616)** y dibujando el símbolo `"$"` fijo en todo el PDF.
  2. `ImpTrib = 0m` fijo y ausencia total del array `<Tributos>` (percepciones de IVA, percepciones de IIBB provinciales, tasas municipales, impuestos internos). Además, en Factura B el recuadro de Transparencia Fiscal (Ley 27.743 / RG 5614) imprime hardcodeado `"Otros Impuestos Nacionales Indirectos: $ 0,00"`.
  3. Sin bonificaciones por línea ni globales en el cálculo fiscal.
  4. `Cancels` en `ArcaVoucherPayload` solo soporta **un único** comprobante asociado (`CbtesAsoc`) y no soporta `PeriodoAsoc` ni `<Actividades>`, lo que además **impide cumplir la RG 5259** (vincular uno o varios Remitos Electrónicos Cárnicos `Tipo = 995` más el código de actividad cárnica al facturar carne en `AG3`).
- **Evidencia verificable:** `ArcaFiscalPdfRenderer.cs#L265`: `Text(body, $"Otros Impuestos Nacionales Indirectos: $ {Money(0m)}", ...)`; `ArcaFiscalPdfRenderer.cs#L276`: `$"Importe total: $ {Money(document.Total)}"`.
- **Consecuencia:** Imposibilidad de facturar en USD/EUR, imposibilidad legal de operar para agentes de percepción de IIBB o empresas con impuestos internos, e imposibilidad de vincular remitos cárnicos a facturas.
- **Recomendación concreta:** Evolucionar `ArcaVoucherPayload` a `version = 2` (respetando la regla `H2` de lectura estricta de versiones previas) incorporando: `CurrencyCode`, `ExchangeRate`, `CancelsInSameForeignCurrency` (`CanMisMonExt`), colección `Tributes` (`Id`, `Desc`, `BaseImp`, `Alic`, `Importe`), colección `AssociatedVouchers` (`Tipo`, `PtoVta`, `Nro`, `Cuit`, `CbteFch`), `AssociatedPeriod`, `Activities` y `Optionals`; actualizar el PDF para mostrar símbolo de moneda dinámico, tabla de otros tributos y suma real de impuestos nacionales indirectos en RG 5614.
- **Dependencias:** Debe diseñarse antes de las tareas `17`, `21 (AG3)`, `22` y `23` para no crear tres migraciones incompatibles de `PayloadJson`.
- **Criterio de aceptación:** Pruebas unitarias y de integración validando XML WSFEv1, cálculo half-even, QR JSON (`moneda`, `ctz`) y PDF para: (a) factura en `DOL` con `CanMisMonExt = S/N` y cotización BNA, (b) factura A y B con percepción IIBB + impuesto interno (verificando recuadro RG 5614 > 0), y (c) factura con 3 remitos asociados `Tipo = 995` y `<Actividades>`.

---

### `AUD-06` — Truncamiento ilegal de razón social y domicilio fiscal del emisor y superposición visual en Notas de Crédito en `ArcaFiscalPdfRenderer`
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/features/arca.md` (§PDF fiscal, L349-352).
- **Archivo y línea de código:** [`ArcaFiscalPdfRenderer.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Pdf/ArcaFiscalPdfRenderer.cs#L187-L189) y `#L213-L216`.
- **Descripción precisa:**
  1. En `StartPage` (`#L187-L188`), el nombre legal y el domicilio fiscal del **emisor** usan `Fit(..., middle - Margin - 40)` (~222 pt), que **corta el texto en una sola línea agregando `…`** cuando supera ~35–40 caracteres (casi cualquier dirección comercial con calle, número, piso, localidad y provincia en Argentina supera 40 caracteres, ej. *"Av. Leandro N. Alem 1050 Piso 8 Of. B, Ciudad Autónoma de Buenos Aires"*). La RG 1415 exige razón social y domicilio comercial/fiscal completos e íntegros en el encabezado.
  2. En `Receiver` (`#L215-L216`), `document.Cancels` se dibuja en `Margin + 8` en la fila `3 * ReceiverRow` sin ajustar ancho, pudiendo invadir o acercarse a la columna derecha (`middle + 4`) cuando el domicilio del receptor ocupa 3 o más líneas.
- **Evidencia verificable:** `ArcaFiscalPdfRenderer.cs#L187-L188` vs `#L304-L310` (`Fit` recorta con `"…"`).
- **Consecuencia:** Representación impresa del comprobante fiscal con razón social o domicilio del emisor mutilados.
- **Recomendación concreta:** Reemplazar `Fit` por `Wrap` multi-línea (2 líneas para razón social con ajuste de cuerpo tipográfico si excede, y 2–3 líneas para domicilio del emisor creciendo dinámicamente la caja superior si es necesario) y acotar `document.Cancels` al ancho de la columna izquierda (`middle - Margin - 16`) con `Wrap`.
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Test de renderizado PDF verificando extracción de texto completo (sin `…` ni colisión horizontal) para un emisor con razón social de 90 caracteres y domicilio de 110 caracteres en una Nota de Crédito A.

---

### `AUD-07` — Ausencia de modelo de Saldos de Comprobantes e imposibilidad de Notas de Crédito parciales, Notas de Débito, Recibos y ajustes sobre comprobantes externos
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§Comprobantes comunes, punto 5, L121-123), `docs/plans/2026-12-18-arca-entregas.md` (Tarea 22, L51).
- **Archivo y línea de código:** `ArcaVoucherService.cs#L83-L106`, `ArcaVoucherTypes.cs#L6-L16`, `FormIssueActionService.cs#L49-L66`.
- **Descripción precisa:** Hoy la única forma de emitir una Nota de Crédito es **anular por completo una respuesta de formulario**, lo cual dispara `EnqueueCreditNoteAsync` clonando el 100 % de los renglones e importes del `ArcaVoucher` original y bloqueando cualquier segunda operación (`ExistsCreditNoteAsync`). No existe forma de:
  - Emitir una **Nota de Crédito parcial** (por cantidad devuelta o descuento monetario).
  - Emitir **dos notas de crédito parciales** sucesivas sobre la misma factura controlando que la suma no supere el saldo remanente bajo concurrencia.
  - Emitir una **Nota de Débito** (`2, 7, 12`, `202, 207, 212`, `20`, `196`) o un **Recibo** (`4, 9, 15`).
  - Emitir una nota sobre una factura histórica emitida en *Comprobantes en línea* u otro sistema previo, o por `PeriodoAsoc`.
- **Evidencia verificable:** `FormIssueActionService.cs#L47-L66` (`ReverseAsync` solo se invoca en el evento `Voided` de la respuesta original).
- **Consecuencia:** Bloquea la operación comercial real de cualquier PyME (devoluciones parciales, descuentos comerciales, recargos financieros, transición desde otro facturador) y bloquea también `FCE MiPyME` y `Ajustes de Liquidación Pecuaria/Granos`, que dependen exactamente del control concurrente de saldos por comprobante y por renglón.
- **Recomendación concreta:** Desacoplar los comprobantes fiscales de la relación `1 respuesta = 1 factura + 1 anulación total`: modelar `ArcaVoucher` (o un libro de documentos comerciales/fiscales) con tipos completos (`Invoice`, `CreditNote`, `DebitNote`, `Receipt`, `Settlement`, `Adjustment`), referencias explícitas a comprobantes asociados (locales o externos verificados con `FECompConsultar`) y un **control transaccional de saldo disponible por comprobante/ítem bajo advisory lock del comprobante original** para impedir que dos solicitudes simultáneas acrediten más del 100 % del saldo.
- **Dependencias:** Base indispensable para Tareas `17`, `19`, `21`, `22` y `23`.
- **Criterio de aceptación:** Test de concurrencia con 2 pedidos simultáneos de Nota de Crédito del 60 % sobre una misma Factura de $100.000: exactamente uno se encola y el segundo es rechazado con `409 Arca.Invoicing.InsufficientVoucherBalance`.

---

### `AUD-08` — Omisión del Web Service `wsfecred` en el inventario de ARCA y bloqueo de `FchVtoPago` en productos para Factura de Crédito Electrónica MiPyME
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§Primer inventario y §Comprobantes comunes punto 7, L127-130), `docs/plans/2026-12-18-arca-entregas.md` (Tarea 23, L52).
- **Archivo y línea de código:** `ArcaVoucherOrderPolicy.cs#L39`, `ArcaVoucherTypes.cs`.
- **Descripción precisa:**
  1. El plan menciona relevar *"si una operación sólo está en el portal"* para el registro de crédito MiPyME, omitiendo en el inventario de servicios el Web Service SOAP oficial **`wsfecred` (`FECredService`)**, que es donde ARCA expone: `consultarMontoObligadoRecepcion` (consulta por CUIT receptora si es «Empresa Grande» obligada y el monto mínimo vigente: **$5.549.862** desde el 14/04/2026), `consultarCtasCtes`, `aceptarFECred`, `rechazarFECred`, información de retenciones al aceptar, cancelación y transmisión a `SCA` / `ADC`.
  2. En `WSFEv1`, cuando corresponde emitir FCE (`201, 206, 211`), es obligatorio enviar `FchVtoPago` **incluso cuando `Concepto == 1` (Productos)**, además de `<Opcionales>` `2101` (CBU), `2102` (Alias opcional) y `27` (`SCA` o `ADC`), y `CantReg` debe ser `1` (que la cola ya cumple), mientras las NC/ND FCE (`202, 203, 207, 208, 212, 213`) requieren `Opcional 22` (`S/N` si anula FCE rechazada). Hoy `ArcaVoucherOrderPolicy.cs#L39` borra `PaymentDueOn` cuando `Concepto == 1`.
- **Evidencia verificable:** Catálogo oficial ARCA (`FECredService`, `https://serviciosjava.afip.gob.ar/wsfecred/FECredService?wsdl`) ausente en las tablas de `2026-12-18-arca-catalogo.md`.
- **Consecuencia:** Toda PyME proveedora de supermercados, automotrices, petroleras, bancos, frigoríficos exportadores o grandes empresas recibe rechazo en `WSFEv1` al superar el umbral FCE, y carece de gestión de cuenta corriente FCE recibida/emitida.
- **Recomendación concreta:** Incorporar `wsfecred` como familia propia (`Modules/Arca/.../CreditRegistry`) y agregar detección preventiva pre-emisión (`consultarMontoObligadoRecepcion` cacheado por receptor y día): si el receptor es Empresa Grande y el total supera el umbral vigente, proponer automáticamente comprobante `FCE (201/206/211)` pidiendo vencimiento de pago, CBU y opción `SCA`/`ADC`.
- **Dependencias:** `AUD-05` (`Opcionales`) y `AUD-07` (ND/NC parciales).
- **Criterio de aceptación:** Caso de prueba completo: consulta de receptor obligado en `wsfecred`, emisión de `201` de productos con `FchVtoPago` + `2101` + `27`, consulta de estado en cuenta corriente `wsfecred` y Nota de Crédito `203` con `Opcional 22`.

---

### `AUD-09` — `SoapEnvelope` traduce respuestas mayores a `512 KiB` (`MaxResponseBytes`) como `SoapResult.Unavailable()`, provocando bucles de reintento infinitos
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/features/arca.md` (§Robustez y privacidad, L452), `docs/guides/configurar-arca.md`.
- **Archivo y línea de código:** [`SoapEnvelope.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Connection/Soap/SoapEnvelope.cs#L47-L48) y `#L91-L105`, [`appsettings.json`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Api/appsettings.json#L74).
- **Descripción precisa:** `appsettings.json` fija `MaxResponseBytes = 524288` (512 KiB). En `SoapEnvelope.ReadAsync` (`#L93, #L100`), si `Content-Length > maxBytes` o el stream supera `maxBytes`, devuelve `null`, y `SendAsync` (`#L48`) retorna `new SoapResult.Unavailable()`. En `WSLSP`, `WSLPG`, `WSCPE`, `WSFECRED` o `FECompConsultar` / `getPersona_v3` de grandes contribuyentes (o catálogos extensos como localidades/NCM/actividades), las respuestas XML SOAP superan fácilmente 512 KiB. Al devolver `Unavailable` en lugar de `ResponseTooLarge`, la cola de comprobantes (`ArcaVoucherProcessor`) cree que ARCA se cayó y **reintenta indefinidamente cada hora frenando toda la secuencia**.
- **Evidencia verificable:** `SoapEnvelope.cs#L47-L48`: `var body = await ReadAsync(...); if (body is null || ...) return new SoapResult.Unavailable();`.
- **Consecuencia:** Bloqueo silencioso de secuencias de emisión o imposibilidad de sincronizar catálogos grandes en familias agropecuarias/exportación/bienes de capital, diagnosticado falsamente como «ARCA no responde».
- **Recomendación concreta:** 1) Agregar un caso explícito `SoapResult.TooLarge(int LimitBytes)` en `SoapEnvelope` con log `Warning` estructurado y error determinista no reintentable a ciegas (o paso a revisión). 2) Subir el default de `MaxResponseBytes` a `2097152` (2 MiB) o permitir override por operación para descargas de tablas paramétricas y consultas de liquidaciones extensas.
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Test unitario en `SoapEnvelopeTests` verificando que un payload de `600 KiB` con límite de `512 KiB` devuelve `SoapResult.TooLarge` (y nunca `Unavailable`).

---

### `AUD-10` — `ArcaInvoicingSetupService` permite seleccionar puntos de venta `CAEA` para emisión `CAE` y `ArcaReconciliationPolicy` no compara alícuotas ni asociados en `FECompConsultar`
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/features/arca.md` (§Invoicing, L161-163; §Reconciliación, L327-333).
- **Archivo y línea de código:** `ArcaInvoicingSetupService.cs#L53`, `ArcaInvoicingClient.cs#L107-L108`, `ArcaReconciliationPolicy.cs#L23-L30`.
- **Descripción precisa:**
  1. Al listar y guardar el punto de venta en `ArcaInvoicingSetupService`, solo se verifica `!Blocked && DroppedOn is null`, pero **no se verifica `EmissionType` (`EmisionTipo` de `FEParamGetPtosVenta`, ej. `"CAE"` vs `"CAEA"`)**. Si un administrador elige por error su punto de contingencia CAEA, la conexión queda `Active` en verde y todas las facturas fallan recién en la cola al llamar a `FECAESolicitar`.
  2. En reconciliación (`FECompConsultar`), `ArcaReconciliationPolicy.Matches` solo verifica `Concept`, `DocumentType`, `DocumentNumber`, `IssuedOn` y `Total`, sin leer ni comparar `<Iva>`, `<ImpNeto>`, `<ImpOpEx>`, `<MonId>` ni `<CbtesAsoc>`. Si otro sistema en el mismo punto de venta emitió el mismo día una factura al mismo cliente por igual total pero distinta composición de IVA o distinto comprobante asociado (en una NC), la reconciliación adoptaría erróneamente ese CAE como propio.
- **Evidencia verificable:** `ArcaReconciliationPolicy.cs#L23-L30`.
- **Consecuencia:** Fallas tardías de emisión por punto de venta incompatible y riesgo residual de falso positivo de conciliación en puntos de venta compartidos.
- **Recomendación concreta:** Filtrar `EmissionType` compatible con `CAE` en la selección del punto principal de WSFEv1 (reservando puntos `CAEA` para el circuito explícito de contingencia cuando se implemente) y ampliar `FindVoucherAsync` + `ArcaReconciliationPolicy` para comparar moneda, neto gravado, IVA total y primer comprobante asociado.
- **Dependencias:** Confirmar los strings exactos de `<EmisionTipo>` devueltos por `FEParamGetPtosVenta` en `H01` (monotributo vs RI).
- **Criterio de aceptación:** Test de integración rechazando la selección de un punto `CAEA` para emisión `CAE` online, y test de reconciliación enviando a revisión humana un comprobante con igual total pero distinto `ImpIVA` o distinto `CbteAsoc`.

---

### `AUD-33` — Detección frágil de CUIT inexistente por subcadena en español (`"no existe"`) en `ArcaRegistryClient`
- **Severidad:** **Baja**
- **Documento y sección afectada:** `docs/features/arca.md` (L254-255).
- **Archivo y línea de código:** `ArcaRegistryClient.cs#L45-L46`.
- **Descripción precisa:** `FindPersonAsync` distingue una CUIT inexistente de un fallo del servicio buscando `message.Contains("no existe", StringComparison.OrdinalIgnoreCase)` sobre el `faultstring` SOAP. Si ARCA reformula el mensaje (ej. *"Persona no encontrada"* o *"Sin constancia para el identificador"*), se clasifica como caída/rechazo del servicio (`ServiceRejected`) en vez de `PersonNotFound`.
- **Evidencia verificable:** `ArcaRegistryClient.cs#L45-L46` y `arca.md#L255`.
- **Consecuencia:** Mensajes de error engañosos ante cambios menores de redacción en el padrón de ARCA.
- **Recomendación concreta:** Relevar en `H01` el `faultcode`, `detail` XML y variantes exactas devueltas por `awshomo` y `aws` ante CUIT válida sin inscripción vs CUIT con verificador válido inexistente, centralizando el clasificador con logging del código de fault sanitizado.
- **Dependencias:** `Tarea 03 (H01)`.
- **Criterio de aceptación:** Clasificador cubierto con fixtures XML reales capturados y sanitizados en `H01`.

---

## 8. Riesgos de arquitectura (`AUD-11`, `AUD-12`, `AUD-13`, `AUD-29`, `AUD-35`, `AUD-36`)

### `AUD-11` — Restricción dura `Scope = 1` en `ArcaConnections` impide coexistencia Homologación + Producción y múltiples empresas representadas en una instalación
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/features/arca.md` (L23), `docs/decisions/0023-arca-como-modulo-opcional.md` (Decisión 6), `docs/plans/2026-10-31-arca-formularios-estandar.md` (L21, L55) frente a Objetivo del Producto (#2 y #7 puntos 6, 7 y 10).
- **Archivo y línea de código:** [`ArcaConnection.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Domain/Modules/Arca/Connection/ArcaConnection.cs#L22) y `ArcaConnectionConfiguration.cs#L11-L13` (`CK_ArcaConnections_Scope: "Scope" = 1` + índice único).
- **Descripción precisa:** La base de datos permite **una única fila** en `ArcaConnections`. Esto provoca dos bloqueos arquitectónicos severos para el objetivo planteado:
  1. **Destrucción de Producción para probar Homologación:** una vez que una empresa está facturando en `Production`, no puede habilitar ni probar una nueva familia en `Testing` (ej. `WSLSP` o `WSFEXv1`) en su instalación sin borrar su conexión y su certificado productivo.
  2. **Imposibilidad de grupos empresarios / múltiples CUITs:** en el agro argentino y en PyMEs medianas es la norma que una misma administración opere 2 a 10 CUITs (la SRL operativa, la SA inmobiliaria/campos, dos socios personas humanas o clientes representados). Con `Scope = 1` necesitarían desplegar, pagar y mantener 5 instalaciones completas separadas, y el usuario no podría responder en WhatsApp a la pregunta que el propio plan propone en [`2026-12-18-arca-agro.md#L91`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/plans/2026-12-18-arca-agro.md#L91): *«Si la persona tiene permisos para dos CUIT, preguntar "¿Para cuál empresa?"»* (**¡hoy esa pregunta del plan es imposible en el código porque solo existe 1 CUIT en toda la instalación!**).
- **Evidencia verificable:** Contradicción directa entre `2026-12-18-arca-agro.md#L90-L91` (*«permisos para dos CUIT»*) y `ArcaConnectionConfiguration.cs#L11-L13` (`"Scope" = 1`).
- **Consecuencia:** El plan de Agro y Asistente diseña diálogos multi-CUIT que la base de datos actual prohíbe por constraint SQL, además de dificultar la transición futura a `ArquitecturaBaseMultitenant`.
- **Recomendación concreta:** Redactar un nuevo ADR (evolucionando la Decisión 6 del ADR 0023 sin romper instalaciones de 1 sola empresa) que reemplace `Scope = 1` por **Perfil Emisor + Ambiente (`IssuerCuit, Environment`)**:
  - Cuando hay 1 sola empresa activa en Producción, la UX no pregunta empresa (cero fricción para PyME simple).
  - Permite mantener simultáneamente una conexión `Testing` (aislada con banner naranja y PDF con marca de agua grande `«HOMOLOGACIÓN - SIN VALIDEZ FISCAL»`) junto a la conexión `Production`, y permite dar de alta 1..N CUITs emisoras con permisos por usuario/rol.
- **Dependencias:** Decisión del propietario (Apartado 19, Decisión D-01).
- **Criterio de aceptación:** Migración compatible hacia atrás donde las conexiones existentes conservan su `Id`, se pueden configurar `Testing` y `Production` en paralelo sin pisarse, y una instalación con 2 CUITs aísla certificados, tickets, puntos de venta, secuencias y permisos por `(Cuit, Environment)`.

---

### `AUD-12` — Acoplamiento de toda la facturación al motor de respuestas de `BusinessForms` (`1 respuesta = 1 comprobante`) y ausencia de dominio fiscal transversal
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/features/arca.md` (L194-251), `docs/plans/2026-12-18-arca-asistente.md` (§AS6, L189-191).
- **Archivo y línea de código:** `ArcaStructuredRecordIssuer.cs`, `ArcaInvoiceStandardSource.cs`, `FormIssueActionService.cs`.
- **Descripción precisa:** Hoy `Arca` no expone ningún caso de uso ni API propia para preparar, previsualizar, emitir, consultar o ajustar comprobantes: la única puerta de entrada a `IArcaVoucherService` es `ArcaStructuredRecordIssuer` disparado como efecto secundario (`IssueDocument`) de guardar una respuesta del formulario `Factura` en `BusinessForms`. Si se intenta escalar este mismo acoplamiento a 25 servicios de ARCA (liquidaciones pecuarias con 40 campos condicionales e imputación de múltiples DT-e, ajustes físicos/monetarios sobre renglones previos, cartas de porte con ciclo `emisión -> arribo -> desvío -> confirmación definitiva`, remitos cárnicos facturados parcialmente semanas después, aceptación/rechazo de FCE en `wsfecred`), **forzar cada paso del ciclo de vida como un «formulario estático de 1 pantalla» volverá inmanejable a `BusinessForms`**.
- **Evidencia verificable:** `BusinessForms` es inmutable por respuesta y solo conoce `group` de 1 nivel de escalares (`formularios.md#L17`), sin relaciones muchos-a-muchos entre documentos, sin máquinas de estados multi-actor externas (como remitente/transportista/destinatario en `WSCPE` o `WSREMCARNE`) y sin saldos.
- **Consecuencia:** Sobrecarga accidental de `BusinessForms` o duplicación de lógica fiscal si cada canal intenta armar trámites complejos solo como preguntas sueltas de formulario.
- **Recomendación concreta:** Mantener `BusinessForms` para lo que hace brillantemente (captura configurable de ventas simples, pedidos internos, partes diarios y extensión con campos propios de la empresa), pero establecer dentro de `Modules/Arca` **Servicios de Aplicación y Borradores Operativos Propios por Familia (`FiscalOperationDraft` / `ArcaDocumentLedger`)** consumibles por **tres vías simétricas**: (1) Pantallas específicas del trámite cuando el ciclo tiene múltiples estados externos (ej. Bandeja de Comprobantes, CPE, FCE, Liquidaciones), (2) Reglas de `BusinessForms` a través del puerto neutral `IStructuredRecordIssuer` para formularios configurables, y (3) Acciones declaradas del Asistente (`ADR 0034`).
- **Dependencias:** Decisión de arquitectura previa al Tercer Tramo (`Tareas 17–24`).
- **Criterio de aceptación:** Un comprobante emitido por formulario, por pantalla fiscal o iniciado por asistente comparte la misma validación determinista, la misma tabla de auditoría/consulta en `Modules/Arca` y el mismo control de saldos y PDF.

---

### `AUD-13` — `IArcaServiceDefinition` y `Connection` están acoplados a SOAP `WSAA` `(Token, Sign)` y no soportan APIs REST con `WSAUTH` / JWT ni el conflicto de `AB-145`
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§P4 VEP, L239; §Cierre técnico, L285), `docs/plans/2026-10-31-arca-formularios-estandar.md` (§Alcance, L51-54).
- **Archivo y línea de código:** [`IArcaServiceDefinition.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Interfaces/Channels/Connection/IArcaServiceDefinition.cs#L11-L24), `ArcaCredentialService.cs#L64-L78`, `ArcaOptions.cs#L21`, `ArcaFamilyBoundaryTests.cs#L16`.
- **Descripción precisa:**
  1. `Connection` asume en todos sus tipos (`ArcaAccessTicket`, `ProtectTicket`, `ArcaEnvironmentOptions.Wsaa`) que todo servicio de ARCA usa SOAP `WSAA` y produce un par `(Token, Sign)`. Las nuevas APIs REST de ARCA (como `seti-setipago-api`) usan **`WSAUTH` REST con JWT Bearer** y header `WSAA-AUTH-PROXY-REPRESENTADO`.
  2. `ArcaFamilyBoundaryTests` prohíbe que una familia de `Arca` referencie a otra familia (`Invoicing` no puede ver `MeatRemito` ni `CreditRegistry`), pero fiscalmente **emitir una factura cárnica en `Invoicing` (`WSFEv1`) necesita leer y marcar como facturados los remitos de `WSREMCARNE`**, y **emitir en `Invoicing` necesita consultar obligación FCE de `WSFECRED`**.
  3. Sigue vigente la decisión `AB-145` (30/11/2026: *"ningún rubro en el repositorio base"*), que choca frontalmente con meter 10 familias agropecuarias y hoteleras dentro de `src/ArquitecturaBase.*/Modules/Arca`.
- **Evidencia verificable:** `ArcaFamilyBoundaryTests.cs` y nota explícita en `2026-10-31-arca-formularios-estandar.md#L51-L52`.
- **Consecuencia:** Sin resolver (1) la comunicación controlada entre familias de `Arca`, (2) la abstracción de credenciales SOAP TA vs REST JWT en `Connection`, y (3) dónde viven los módulos sectoriales bajo `AB-145` y `ADR 0040`, el equipo se frenará al abrir la primera familia nueva.
- **Recomendación concreta:**
  1. En `Connection`, abstraer `ArcaAuthScheme` (`WsaaCmsPair` vs `WsAuthJwtBearer`) reutilizando el mismo certificado X.509 y `ArcaKeyRing`.
  2. Permitir contratos livianos de solo lectura/vinculación en una carpeta compartida `Modules/Arca/Contracts` (o en `Connection/Shared`) controlada por `ArcaFamilyBoundaryTests`, para que `Invoicing` pueda consultar umbrales FCE o vincular remitos sin acoplar implementaciones.
  3. Resolver `AB-145` con **Interruptores de Familias Sectoriales Opcionales** (`Arca:Families:<Familia>:Enabled`, alineado con `ADR 0025` y `ADR 0040`): el código de un protocolo público estatal de ARCA (como `WSLSP` o `WSCPE`) es **infraestructura fiscal estándar del país reutilizable por miles de empresas** (no código exclusivo de un cliente del `ADR 0048`), pero permanece apagado e invisible en menú, permisos, catálogos e IA en toda instalación comercial o industrial que no lo active.
- **Dependencias:** Decisión del propietario `D-02` (ADR sectorial).
- **Criterio de aceptación:** ADR aprobado + test de arquitectura que valida contratos compartidos mínimos entre familias de `Arca` e invisibilidad total de familias sectoriales apagadas.

---

### `AUD-29` — Ausencia total de modelo de dominio y persistencia para Comprobantes Recibidos (Compras), Proveedores e Identidad Fiscal de Documentos
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§Desde un PDF hasta una factura recibida constatada, L196-214), `docs/plans/2026-12-18-arca-entregas.md` (Tareas 09 y 10, L31-32).
- **Archivo y línea de código:** `FormReceivedDocument.cs` (`Modules/BusinessForms`), ausencia de entidad en `Modules/Arca`.
- **Descripción precisa:** Las Tareas `09` (*Original privado*) y `10` (*Constatar recibido*) asumen que guardar una factura de proveedor y constatarla con `WSCDC` puede apoyarse en `Archivos` y `Formularios`. Pero en el código real:
  - `FormReceivedDocument` es una **cola efímera de triaje** de WhatsApp que borra descartados/no clasificados a los 90 días y solo sobrevive si se convierte en respuesta de un formulario de usuario.
  - **No existe entidad `ReceivedFiscalDocument` (Libro de Compras / Archivo Fiscal Recibido)** con índice único de identidad fiscal `(ReceiverCompanyCuit, IssuerCuit, VoucherType, PointOfSale, VoucherNumber)`, ni estados separados de `Archivado`, `Extraído`, `Constatado WSCDC (Aprobado / Observado / Rechazado / Pendiente)`, `Control Apócrifos WSAPOC` e `Imputado a Compras`, ni política de conservación legal de **10 años** (art. 328 CCCN y Ley 11.683).
- **Evidencia verificable:** Inspección completa de tablas de `Modules/Arca` (`8` tablas: `ArcaConnections`, `ArcaCertificates`, `ArcaAccessTickets`, `ArcaRobotRuns`, `ArcaRegistryCompanies`, `ArcaInvoicingSettings`, `ArcaVouchers`, `ArcaVoucherSequences`) y `Modules/BusinessForms`.
- **Consecuencia:** Si se archivan facturas de compra como simples respuestas de un formulario editable por el cliente, se pierde la unicidad fiscal `(CUIT Emisor + Tipo + PV + Número)`, no se detectan conflictos de importes ante re-escaneos, no se puede cruzar contra el CSV de *Mis Comprobantes Recibidos* ni exportar *Portal IVA Compras*.
- **Recomendación concreta:** Crear la familia **`ReceivedDocuments` (o `PurchasesRegistry`)** dentro de `Modules/Arca` con tabla propia auditada, retención fiscal de 10 años en `IPrivateFileRetentionSource` (inmune a la purga de 90 días de WhatsApp/bandeja), índice de identidad fiscal `(CompanyCuit, IssuerCuit, VoucherType, PointOfSale, Number)` + hash `SHA-256` del binario, parser determinista del **QR fiscal de ARCA** embebido en el PDF/foto (¡que ya trae JSON exacto en Base64 con `cuit, ptoVta, tipoCmp, nroCmp, importe, moneda, codAut` sin gastar tokens de LLM ni alucinar números!) y verificación contra `WSCDC` + `WSAPOC`.
- **Dependencias:** Previo a Tareas `09`, `10` y `14`.
- **Criterio de aceptación:** Subir un PDF con QR fiscal de ARCA extrae determinísticamente el 100 % de la clave fiscal desde el QR en `< 50 ms` sin LLM, usa IA solo para renglones/impuestos si hace falta, detecta duplicado exacto vs conflicto de importe sobre la misma clave fiscal y conserva el original aunque se borre la conversación de Inicio o WhatsApp.

---

### `AUD-35` — Omisión de conectores por archivos oficiales para trámites sin API pública (*Mis Comprobantes CSV*, *Portal IVA Simple TXT*, *SICORE TXT* y alertas de topes de Monotributo)
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§Consultas, comunicaciones y otros servicios).
- **Archivo y línea de código:** No implementado.
- **Descripción precisa:** El plan se concentra en los WSDL publicados en `catalogo.asp`, pero en la operatoria real argentina tres de las necesidades más pedidas en los Apartados 2, 6 y 11 **no tienen Web Service en ARCA**: (1) traer todas las facturas recibidas del mes desde *Mis Comprobantes Recibidos*, (2) subir compras y ventas mensuales a *Portal IVA / IVA Simple (RG 5705/2025, F.2051)* o *Libro IVA Digital*, y (3) monitorear la facturación acumulada últimos 12 meses frente a las escalas vigentes de *Monotributo*.
- **Evidencia verificable:** Verificación oficial en Apartado 3 (#41, #42, #45, #46) y comparativa de mercado (Apartado 15: Xubio, Colppy, Contabilium, Tango y Tramitito).
- **Consecuencia:** Desventaja competitiva directa frente a cualquier sistema de gestión argentino si el contador o el dueño tienen que recargar compras a mano o armar el IVA fuera del sistema.
- **Recomendación concreta:** Sumar entregas livianas de altísimo retorno y cero dependencia de convenios: (a) **Importador y conciliador del CSV/XLSX oficial de *Mis Comprobantes Emitidos y Recibidos***, (b) **Exportador de archivos TXT reglamentarios de Compras, Ventas y Alícuotas para *Portal IVA / Libro IVA Digital*** y *SICORE*, y (c) **Semáforo proactivo de recategorización y exclusión de Monotributo** (alertas al 75 %, 90 % y 95 % del tope anual).
- **Dependencias:** `AUD-29` (registro de comprobantes recibidos).
- **Criterio de aceptación:** Importación de un CSV oficial de *Mis Comprobantes Recibidos* conciliando faltantes contra PDFs cargados, y generación byte-exacta de los TXT de *Portal IVA* validada contra las longitudes y posiciones del diseño de registro oficial de ARCA.

---

### `AUD-36` — Ausencia total de pantalla propia de comprobantes emitidos, cola fiscal y conciliación en `ArquitecturaBaseFront/src/features/arca`
- **Severidad:** **Baja**
- **Documento y sección afectada:** `docs/features/arca.md` (§Permisos y pantalla, L29-40).
- **Archivo y línea de código:** `ArquitecturaBaseFront/src/features/arca/` (solo contiene configuración de conexión, punto de venta y datos de cabecera).
- **Descripción precisa:** Hoy un responsable fiscal o administrador con `arca.read` / `arca.issue` no tiene en la sección ARCA ninguna bandeja consolidada para ver qué comprobantes se emitieron hoy, cuáles están esperando en `ArcaVouchers` por caída de ARCA, cuáles están frenando una secuencia en `NeedsReview` (¡tiene que adivinar en qué formulario y respuesta individual entrar para destrabar la secuencia!), ni consultar un comprobante en ARCA con `FECompConsultar`.
- **Evidencia verificable:** Inspección de rutas en `ArquitecturaBaseFront/src/app/routes.tsx` y carpeta `src/features/arca/`.
- **Consecuencia:** Cuando una secuencia queda bloqueada en `NeedsReview` (`ADR 0028` / `ADR 0031`), ningún otro comprobante de ese tipo y punto de venta sale, y el operador no tiene un panel central de salud de secuencias fiscales para encontrar y destrabar el comprobante bloqueante en 1 clic.
- **Recomendación concreta:** Diseñar (primero en tablero según regla visual del front) e implementar una vista **Comprobantes y secuencias** bajo ARCA que liste secuencias activas/frenadas, comprobantes emitidos/en revisión/rechazados, descarga de PDF y consulta puntual contra ARCA (`FECompConsultar`).
- **Dependencias:** Tablero visual previo aprobado por el propietario.
- **Criterio de aceptación:** Un usuario con `arca.read` + `arca.issue` visualiza de inmediato cualquier secuencia frenada en `NeedsReview` y navega o resuelve el bloqueo desde un único lugar.

---

## 9. Riesgos de seguridad, concurrencia y robustez en producción (`AUD-14` a `AUD-20`)

### `AUD-14` — `Represents()` hace *fail-open* cuando el token WSAA no se puede parsear y `FEDummy` no valida `<Auth>`, marcando `Ready` una delegación inexistente; además `Arca:Robot:Platform:FiscalKey` expone la Clave Fiscal de la plataforma
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/features/arca.md` (L384, L399-400), `docs/decisions/0026-robot-de-delegacion-arca.md`, `docs/decisions/0027-delegacion-guiada-arca.md` (Consecuencias, L46-47).
- **Archivo y línea de código:** `ArcaAccessTicketProvider.cs#L97-L103`, `ArcaInvoicingServiceDefinition.cs#L19-L30`, `ArcaRobotBrowserOptions.cs#L55-L64`.
- **Descripción precisa:**
  1. En modo delegación (`PlatformDelegation`), `ArcaAccessTicketProvider.Represents` lee `<relations>` del token XML en Base64. Si `ArcaTicketToken.ReadRelations(token)` devuelve `null` (formato cambiado, token cifrado por ARCA o error de parseo), el método registra un warning y **devuelve `true` (fail-open)**. Acto seguido, la prueba de Facturación (`ArcaInvoicingServiceDefinition.CheckAsync`) solo llama a `FEDummy`, que es un ping público sin `<Auth>` ni CUIT. Resultado: **«Verificar la delegación» pasa en verde aunque la delegación no exista o haya sido revocada**.
  2. Si el modo Robot está encendido, `ArcaRobotBrowserOptions` exige configurar en el servidor **`Arca:Robot:Platform:FiscalKey`** (la Clave Fiscal real Nivel 3+ del operador de la plataforma, que tiene control total sobre todos los trámites impositivos, bancarios y delegaciones de la plataforma en ARCA).
- **Evidencia verificable:** `ArcaAccessTicketProvider.cs#L101-L102`: `LogUnreadableRelations(logger, service.Value); return true;`.
- **Consecuencia:** Falsos positivos en verificación de delegación y riesgo catastrófico de compromiso de la Clave Fiscal maestra del operador si se despliega el robot en contenedores de clientes.
- **Recomendación concreta:** 1) En `CheckAsync` de cada familia delegable, ejecutar siempre una **lectura autenticada inocua con `<Auth><Token><Sign><Cuit>`** después del `Dummy` (en `WSFEv1`, `FEParamGetTiposConcepto` o `FEParamGetPtosVenta`): así ARCA valida criptográficamente el token y la relación `600/601` aunque el XML interno del token sea opaco. 2) Prohibir por política operativa desplegar `Arca:Robot:Platform:FiscalKey` en instalaciones de clientes (mantener `Arca:Robot:Enabled = false` en despliegues de clientes).
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Test de integración con token WSAA opaco y CUIT no delegada: `POST /api/arca/connection/test` reporta `NotDelegated` / `NotAuthorized` gracias a la lectura autenticada, nunca `Ready`.

---

### `AUD-15` — `ArcaPointOfSaleRobotStep` crea siempre un Punto de Venta fiscal nuevo en el portal productivo de ARCA en la primera corrida, contradiciendo su contrato
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/features/arca.md` (L404-407), comentario de `ArcaPointOfSaleRobotStep.cs` (L11-14).
- **Archivo y línea de código:** [`ArcaPointOfSaleRobotStep.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Robot/ArcaPointOfSaleRobotStep.cs#L32-L52).
- **Descripción precisa:** Aunque el encabezado XML de la clase dice *"Si ya hay uno de web service vigente lo usa; si no, da de alta el siguiente número"*, las líneas `L33-L41` solo verifican si `job.Outputs.GetValueOrDefault(StepKey)` de una corrida interrumpida previa existe. En la primera ejecución sobre una cuenta real de ARCA, **hace clic directamente en `Agregar` y da de alta un punto de venta fiscal nuevo (`used + 1`) en el padrón productivo del contribuyente**, acto administrativo permanente en ARCA (los puntos de venta dados de alta quedan registrados históricamente en la constancia fiscal). Además, `PlaywrightArcaDelegationRobot.cs#L290` busca el texto `"ARCA"` con `ClickIfPresentAsync`, que puede fallar silenciosamente si el portal renderiza un logo/imagen sin texto accesible `"ARCA"`.
- **Evidencia verificable:** `ArcaPointOfSaleRobotStep.cs#L33-L46` leído íntegramente.
- **Consecuencia:** Creación no deseada de puntos de venta productivos en la cuenta fiscal del cliente si ya había creado uno para la plataforma, o rotura del robot en el árbol de Administrador de Relaciones.
- **Recomendación concreta:** Antes de ejecutar el robot del cliente, exigir en la UI RB1-A una elección explícita: *«Usar mi punto de venta Web Service Nº ___»* o *«Autorizo a crear un punto de venta Web Service nuevo exclusivo»*, y alinear selectores con atributos resilientes verificados en la primera corrida controlada de laboratorio.
- **Dependencias:** Corrida supervisada del robot únicamente con cuenta propia del titular si decide conservar el modo 3.
- **Criterio de aceptación:** Test del robot donde una empresa que elige usar su punto Web Service existente `0005` completa la delegación sin hacer clic en `Agregar` en ABM de puntos de venta.

---

### `AUD-16` — Confirmaciones fiscales (`issue-preview` en Web y `¿La emito?` en WhatsApp) NO están vinculadas al hash exacto del contenido fiscal ni tienen vencimiento (TTL)
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/plans/2026-10-31-arca-formularios-estandar.md` (§Qué significa cubrir un trámite, punto 4, L31), `docs/plans/2026-12-18-arca-catalogo.md` (L289-290), Apartado 10 del pedido (*Confirmaciones vinculadas al contenido exacto* y *Confirmaciones vencidas*).
- **Archivo y línea de código:**
  - [`FormIssueActionService.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueActionService.cs#L32-L37) y `#L69-L77`
  - [`FormIssueDecisionRecorder.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueDecisionRecorder.cs#L39-L51)
  - [`FormIssueConfirmationService.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueConfirmationService.cs#L28-L52)
  - `ArquitecturaBaseFront/src/features/business-forms/entry/useEntryEditor.ts#L159-L170`
- **Descripción precisa:** Se detectaron **tres vulnerabilidades de integridad de confirmación** en el código actual:
  1. **Web (`Submit` sin hash de `issue-preview`):** `POST /api/forms/entries/{id}/issue-preview` calcula clase (A/B/C), condición IVA del receptor, fecha efectiva (si estaba vacía, `hoy`), desglose de IVA y total fiscal. Cuando el usuario pulsa «Emitir factura», el navegador llama a `POST /api/forms/entries/{id}` enviando solo las respuestas crudas del formulario, **sin enviar ningún `previewHash` ni `expectedPreview`**. Si a las `23:59:58` vio fecha `18/12` y el worker procesa a las `00:00:02` con fecha `19/12`, o si otro administrador cambió `PricesIncludeVat`, el punto de venta, el ambiente o la condición IVA del cliente en el catálogo `Clientes` en ese intervalo, **`ArcaStructuredRecordIssuer.EnqueueAsync` recalcula desde cero y emite un comprobante legal distinto al que el usuario confirmó**.
  2. **WhatsApp (`ConfirmFormIssue` recalcula sin comparar contra `PriorPreview`):** en WhatsApp, `AskAsync` guarda el `StructuredIssuePreview` en `run.OutcomeJson`, pero cuando la persona toca el botón «Emitir», `FormIssueDecisionRecorder.DecideAsync` (`#L46`) libera el `run` sin sello de hash y en la siguiente vuelta `FormIssueActionService.ExecuteAsync` (`#L36`) vuelve a armar `request` y llama a `issuer.EnqueueAsync(request)` recalculando padrón, fecha `today` y condición fiscal sin verificar que el comprobante resultante sea byte-a-byte idéntico al `PriorPreview` mostrado en el mensaje de WhatsApp.
  3. **Sin vencimiento (`ConfirmationExpiresAtUtc` ausente):** el estado `AwaitingConfirmation` dura para siempre. Si el usuario deja el mensaje «¿La emito?» sin responder el viernes 29 de fin de mes (con fecha vacía = `29/11`) y toca el botón «Emitir» el miércoles 4 del mes siguiente, el sistema emite la factura imputada fiscalmente al **mes siguiente (`04/12`)** sin volver a mostrar vista previa ni advertir el cambio de período fiscal de IVA.
- **Evidencia verificable:** Verificado en `FormIssueActionService.cs#L32-L37` y `FormIssueDecisionRecorder.cs#L39-L50`.
- **Consecuencia:** Emisión de comprobantes con valor legal cuyo período fiscal, clase (A vs B), punto de venta o importe total con IVA difiere de lo que la persona aprobó expresamente.
- **Recomendación concreta:**
  1. Hacer que `PreviewAsync` calcule y devuelva un **`PreviewHash` (SHA-256 canónico)** sobre `(Environment, IssuerCuit, PointOfSale, VoucherType, ReceiverDocType, ReceiverDocNumber, ReceiverVatCondition, EffectiveIssueDate, Currency, ExchangeRate, NetAmount, VatBreakdown, Tributes, TotalAmount)` junto con `ExpiresAtUtc` (ej. fin del día fiscal en zona del negocio o 30 minutos, lo que ocurra primero).
  2. Exigir `ExpectedPreviewHash` tanto al confirmar desde Web como al despertar `EnqueueAsync` tras el toque de WhatsApp: si al momento de encolar el hash recalculado difiere o el preview venció, **bloquear el encolado (`409 PreviewChanged / PreviewExpired`) y presentar la nueva vista previa para re-confirmar**.
- **Dependencias:** Resolver antes de `Tarea 04 (H02/H03)` y `Tarea 15`.
- **Criterio de aceptación:** Tests de integración probando: (a) cambio de condición IVA del cliente o cruce de medianoche entre `Preview` y `Confirm` -> no emite y pide confirmar el nuevo resumen; (b) toque sobre confirmación vencida (> TTL) -> rechaza y regenera vista previa actualizada.

---

### `AUD-17` — Riesgo de suplantación, teléfono compartido o reciclado en operaciones fiscales por WhatsApp sin re-autenticación por sensibilidad
- **Severidad:** **Crítica**
- **Documento y sección afectada:** `docs/features/whatsapp.md` (L20, L27-28, L31), `docs/plans/2026-12-18-arca-asistente.md` (§AS3, L138-145), Apartado 10 del pedido (*Acceso mediante números de WhatsApp, Suplantación de identidad, Permisos por operación*).
- **Archivo y línea de código:** `WhatsAppContactLinker.cs`, `FormIssueDecisionRecorder.cs#L27-L32`, `ArcaStructuredRecordIssuer.cs`.
- **Descripción precisa:** La arquitectura actual de WhatsApp tiene aciertos muy sólidos (un mensaje entrante nunca crea cuenta ni vincula teléfono; verificar el número desde el perfil web sella `LinkRevision` y un cambio de `BSUID` no traslada la cuenta). Sin embargo, para **operaciones fiscales irreversibles** persisten tres brechas concretas:
  1. **Asimetría de permisos en emisión automática:** hoy cargar el formulario `Factura` por WhatsApp solo exige `formrecords.create` (sin `arca.issue`), y si la regla «Emitir al llegar» está activa, tocar «Emitir» en WhatsApp **autoriza ante ARCA una factura legal de decenas de millones de pesos solo con `formrecords.create`**.
  2. **Dispositivo compartido / teléfono de mostrador o camioneta desbloqueado:** una vez vinculado el teléfono a la cuenta en la web, ese vínculo es **permanente sin expiración de sesión**. En PyMEs y establecimientos rurales es habitual que el celular corporativo o WhatsApp Web de la oficina quede abierto y lo usen tres empleados distintos: cualquiera que envíe un audio o toque «Emitir» actúa legalmente como el usuario vinculado en la auditoría fiscal, sin umbral de monto que exija aprobación en la app o reválida de sesión.
  3. **Sin control de monto máximo por canal / rol:** no existe política configurable en ARCA (`MaxAutoIssueAmountViaChannel` o aprobación obligatoria por `arca.issue` superado cierto monto o para Notas de Crédito / Liquidaciones).
- **Evidencia verificable:** `arca.md#L33`: *"Cargar la «Factura» no lo pide [`arca.issue`]"*; `FormIssueDecisionRecorder.cs#L27` valida `FormRecordAmendmentGuard` (`formrecords.create`).
- **Consecuencia:** Emisión de facturas, notas o liquidaciones por montos críticos desde un WhatsApp Web desatendido o por personal operativo de calle sin supervisión fiscal.
- **Recomendación concreta:**
  1. Introducir permisos granulares por familia y acto en `ArcaPermissions` (`arca.invoicing.prepare`, `arca.invoicing.issue`, `arca.invoicing.credit`, `arca.purchases.verify`, `arca.agro.settle`, `arca.vep.prepare`).
  2. Configurar en `Administración → Configuración → ARCA` una regla de negocio gobernable (según premisa de reglas en Configuración): **«Por WhatsApp: (a) Solo preparar borrador / pedir aprobación en la app, o (b) Permitir confirmar emisión hasta $ ___ para usuarios con `arca.invoicing.issue`»**; superado el umbral, o para anulaciones/ajustes, exigir confirmación en sesión web autenticada (o aprobación de un segundo usuario supervisor).
- **Dependencias:** Decisión del propietario `D-04`.
- **Criterio de aceptación:** Test de integración donde un empleado con permiso de preparar carga una venta por WhatsApp que supera el umbral configurado: el borrador queda listo en estado `Pendiente de aprobación fiscal` sin llamar a ARCA hasta que un usuario con `arca.invoicing.issue` lo aprueba.

---

### `AUD-18` — Colchón de apenas 20 segundos en `Arca:Invoicing:Worker:Lease` frente a 5 llamadas SOAP sin renovación por latido (*heartbeat*)
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/guides/configurar-arca.md` (tabla de reservas, L92-100).
- **Archivo y línea de código:** [`ArcaVoucherWorkerOptions.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaVoucherWorkerOptions.cs#L9-L24) y [`ArcaVoucherProcessor.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaVoucherProcessor.cs#L137-L167).
- **Descripción precisa:** `ArcaVoucherWorkerOptions` fija `Lease = 3 minutos (180 s)`, mientras que una vuelta con renovación de ticket WSAA + reconciliación de 3 llamadas + emisión suma `TicketLease (60 s) + 5 × RequestTimeout (100 s) = 160 s`, dejando solo **20 segundos de margen total** para latencia de PostgreSQL, apertura de conexiones TLS, cola de thread pool bajo carga o GC pauses. A diferencia del robot (`H20`), **`ArcaVoucherProcessor` NO renueva la lease de la secuencia entre un paso SOAP y el siguiente**. Si la llamada #5 (`FECAESolicitar`) tarda 19 s tras una espera previa de 165 s, la lease vence a los 180 s: el Host B puede reclamar la misma secuencia y empezar a consultar `FECompConsultar` **mientras el pedido `FECAESolicitar` del Host A todavía se está procesando adentro de los servidores de ARCA** (pudiendo recibir `502 Transacción Activa` o ver `No existe` un segundo antes de que ARCA confirme el commit del Host A y reenviar el mismo número en paralelo).
- **Evidencia verificable:** `ArcaVoucherWorkerOptions.cs#L23`: `Lease >= arca.TicketLease + arca.RequestTimeout * 5` (`180s >= 160s`), y ausencia de renovación de lease entre `L142`, `L150` y `L154` de `ArcaVoucherProcessor.cs`.
- **Consecuencia:** Condición de carrera distribuida entre dos réplicas cuando ARCA responde lento cerca de los 18–20 s por operación.
- **Recomendación concreta:** 1) Renovar la lease de la secuencia en `AssignNumberAsync` y al cerrar `ReconcileAsync` justo antes de invocar `RequestAuthorizationAsync` (garantizando que antes del `POST` a `FECAESolicitar` queden siempre `3 minutos` frescos en el mismo fence), y 2) subir el default de `Lease` a `5 minutos`.
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Test multi-host con `FakeTimeProvider` simulando 170 s acumulados en ticket + reconciliación antes de `FECAESolicitar`: la renovación de lease en el paso previo al envío impide que un segundo worker reclame la secuencia mientras `FECAESolicitar` está en vuelo.

---

### `AUD-19` — Rate limits de `Arca` y cupo de padrón viven en memoria por réplica (sin Redis) y una espera de `10016` acumulada frena toda la secuencia hasta 1 hora
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/guides/configurar-arca.md` (L77-80), `docs/features/arca.md` (L338-340), `docs/decisions/0031-fecha-rechazada-y-numero-adelantado-arca.md`.
- **Archivo y línea de código:** `ArcaRegistryOptions.cs` (`LookupsPerMinute = 6`), política de backoff en `ArcaVoucher`.
- **Descripción precisa:**
  1. Los límites `arca-remote` y el cupo de consultas de padrón (`6/min`) están en RAM de cada proceso: con `N` réplicas detrás del balanceador se multiplican por `N`, y si una ráfaga de emisiones en background agota el cupo de padrón para clientes «Otro: escribir la CUIT», las facturas quedan pospuestas.
  2. Como reconoce `arca.md#L338-L340`, tras una caída prolongada de ARCA el backoff por comprobante llega a **1 hora** (`30s -> 1m -> 2m -> 5m -> 10m -> 30m -> 60m`). Cuando ARCA vuelve a estar online, si el comprobante pendiente con número asignado está durmiendo su ventana de 60 minutos, **todas las facturas nuevas del día de esa misma secuencia quedan bloqueadas esperando hasta 59 minutos** porque no existe un botón «Reintentar / Conciliar ahora» con `arca.issue` ni un despertar al volver `FEDummy` a verde.
- **Evidencia verificable:** `arca.md#L338-L340` (*«después de un corte largo, la espera tras un 10016 sigue la acumulada, hasta una hora, con la secuencia frenada»*).
- **Consecuencia:** Parálisis operativa de facturación de hasta 1 hora después de que ARCA ya se recuperó de una caída.
- **Recomendación concreta:** 1) Permitir que un operador con `arca.issue` dispare **«Conciliar y reintentar ahora»** sobre una secuencia en espera (con cooldown de 30 s anti-abuso), o que una prueba exitosa de conexión (`POST /api/arca/connection/test` en verde) despierte inmediatamente por RabbitMQ las secuencias que esperaban por `ArcaNoAnswer`. 2) Mover cuotas sensibles de llamadas externas de escritura/consulta masiva a contadores atómicos con ventana en Redis (con fallback local si Redis cae, `ADR 0032`).
- **Dependencias:** Ninguna.
- **Criterio de aceptación:** Test de integración donde una secuencia pospuesta a +60 min por `ArcaNoAnswer` se despierta y emite inmediatamente cuando `POST /api/arca/connection/test` confirma que ARCA volvió a responder.

---

### `AUD-20` — Descalce entre la retención de 1–90 días de archivos del chat y la obligación legal de conservar documentación fiscal respaldatoria por 10 años
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/features/whatsapp.md` (L147), `docs/features/arca.md` (L347-348), `docs/plans/2026-12-18-arca-asistente.md` (§AS4, L158-159).
- **Archivo y línea de código:** `WhatsAppSettings` (`MessageRetentionDays`, rango `1..3650`, default `90`), `WhatsAppReceivedDocumentRetentionSource.cs`, `ArcaPrivateFileRetentionSource.cs`, `PrivateFileCleanupService.cs#L15-L39`.
- **Descripción precisa:** Hoy `ArcaPrivateFileRetentionSource` protege indefinidamente `arca-vouchers/{id}.pdf` (los PDFs emitidos por nosotros), pero **cualquier PDF o foto recibida por WhatsApp o subida en Inicio** (facturas de compra, DT-e de SENASA, Cartas de Porte recibidas, tickets de balanza, volantes VEP y comprobantes bancarios de pago) vive bajo `whatsapp/` o `ai/assistant/documents/` o `forms/documents/`, sujetos a purga automática de **1 a 90 días** (`MessageRetentionDays` / `DiscardedRetentionDays`), tras lo cual `PrivateFileCleanupService` elimina definitivamente el blob de Azure a las 24 horas. Asimismo, tampoco existe un plan verificado de backup cruzado e inmutable (*WORM / Soft Delete >= 30 días + backup sincronizado PostgreSQL + KeyRings + Blob Storage*) para recuperación ante desastres sobre documentos con valor legal de 10 años.
- **Evidencia verificable:** `formularios/README.md#L80-L81` y `PrivateFileCleanupService.cs#L15-L39`.
- **Consecuencia:** Pérdida irreversible de comprobantes fiscales recibidos, DT-e o constancias de pago a los 90 días (o al día siguiente si el admin bajó `MessageRetentionDays` a `1`), generando contingencia grave ante una fiscalización de ARCA o SENASA.
- **Recomendación concreta:** Todo archivo clasificado o archivado como respaldo fiscal/sanitario (`arca-received/`, `arca-attachments/`) debe copiarse con `WriteOnceAsync` a un prefijo fiscal inmutable gobernado por `ArcaPrivateFileRetentionSource` con política de retención legal (default **10 años / 3.650 días**, piso no inferior al plazo legal sin doble confirmación administrativa) totalmente independiente de la limpieza de conversaciones de WhatsApp e IA.
- **Dependencias:** `AUD-29`.
- **Criterio de aceptación:** Test de integración donde se archiva un PDF fiscal recibido por WhatsApp, se borra el mensaje/chat y se corre tanto la retención de WhatsApp/IA como `PrivateFileCleanupService` avanzando el reloj 400 días: el blob del chat desaparece, pero el respaldo fiscal permanece íntegro y descargable con permiso fiscal.

---

## 13. Auditoría profunda del Sector Agropecuario, Ganadero y Granario (`AUD-30`, `AUD-31`, `AUD-32`, `AUD-34`, `AUD-37`)

### 13.1. Análisis de punta a punta de los circuitos reales (Documentos previos, intermedios y posteriores)

El plan [`2026-12-18-arca-agro.md`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/plans/2026-12-18-arca-agro.md) identifica bien los servicios principales de ARCA, pero **trata cada servicio casi como un documento aislado**. En el campo argentino real, una operación ganadera o granaria es una **cadena documental multi-organismo donde cada eslabón consume saldos o códigos del anterior y condiciona los impuestos del siguiente**:

#### Circuito A — Ganadería y Carnes (Hacienda en pie → Faena → Carne)

```mermaid
flowchart TD
    A["1. Decisión comercial o traslado<br/>(Venta directa, Remate/Consignación, Inverne o Traslado entre campos propios)"] --> B["2. Control previo sanitario y registral<br/>RENSPA origen y destino activos + Stock en SIGSA + Vacunación antiaftosa + Matrícula SIOCAL (si va a faena/consignatario)"]
    B --> C["3. Guía Provincial / Tasas Municipales (según provincia)<br/>o DUT unificado (ej. Bs. As. integra Guía + DT-e)"]
    C --> D["4. Emisión de DT-e en SENASA (SIGSA + pago arancel SIGAD)<br/>Ampara el camión en ruta: especie, categorías, cabezas, caravanas, patente, chofer, vigencia"]
    D --> E["5. Transporte físico, descarga y pesaje / romaneo<br/>Ticket de balanza (desbaste) o Romaneo oficial de playa de faena (kilos limpios / rinde)"]
    E --> F["6. CIERRE OBLIGATORIO DEL DT-e en SIGSA en destino<br/>(Confirma cabezas arribadas, muertas o diferencias; sin cerrar bloquea futuros movimientos del RENSPA)"]
    F --> G{"¿Hubo compraventa, consignación o servicio?"}
    G -- "Solo traslado entre campos propios de misma CUIT" --> H["Fin del circuito<br/>(Solo movimiento de stock interno por RENSPA; CERO liquidación fiscal)"]
    G -- "Venta directa (Productor a Productor / Frigorífico)" --> I["7A. Liquidación de Compra Directa en ARCA (WSLSP)<br/>La suele emitir el comprador obligado (frigorífico/invernador) o vendedor según matriz WSLSP; imputa N° de DT-e y RENSPA -> CAE"]
    G -- "Venta por Consignatario / Feria / Mercado" --> J["7B. Doble Liquidación en ARCA (WSLSP)<br/>1) Cuenta de Venta y Líquido Producto al Productor vendedor (descuenta comisión, flete, guías, retenciones)<br/>2) Liquidación de Compra al Comprador -> CAEs independientes"]
    I --> K["8. Ajustes posteriores en WSLSP (hasta plazo normativo)<br/>Ajuste Físico (diferencia de cabezas/kg), Ajuste Monetario (precio/rinde) o Ajuste Financiero (gastos/IVA/retenciones)"]
    J --> K
    E --> L["9. Post-faena: despacho de medias reses / cortes / subproductos<br/>Emisión de Remito Electrónico Cárnico (ARCA WSREMCARNE: generación -> autorización -> emisión -> viaje -> recepción)"]
    L --> M["10. Facturación de carne o servicio de faena (ARCA WSFEv1)<br/>Obligatorio por RG 5259 vincular los REC en CbtesAsoc Tipo=995 + código Actividad CLAE"]
```

**Distinciones innegociables que el dominio debe modelar por separado:**
- **Un DT-e (SENASA)** es una **autorización sanitaria y zootécnica de tránsito de animales vivos** entre dos números de **RENSPA** (establecimientos físicos). No tiene precios, no calcula IVA y es obligatorio incluso si el productor mueve sus propias vacas de un campo suyo a otro campo suyo a 10 km (donde **no existe venta ni liquidación**).
- **Una Liquidación Pecuaria (`WSLSP` de ARCA)** es el **comprobante fiscal impositivo (con CAE)** que documenta la compraventa o consignación de hacienda/carnes, sustituyendo a la Factura A/B tradicional en las operaciones alcanzadas. Imputa uno o varios números de DT-e (y controla cuántas cabezas de cada DT-e se liquidaron). En **consignación**, una sola operación comercial genera **dos documentos fiscales espejados** (la *Liquidación de Compra* al comprador y la *Cuenta de Venta y Líquido Producto* al productor comitente).
- **Un Remito Electrónico Cárnico (`WSREMCARNE` de ARCA)** ampara el **traslado físico de carnes y subproductos de faena** (nunca animales vivos), tiene ciclo multi-actor (remitente, titular, depositario, destinatario que acepta/rechaza mercadería recibida) y luego se **vincula obligatoriamente (`Tipo 995`)** a la Factura electrónica (`WSFEv1`).

#### Circuito B — Agricultura y Granos (Cosecha/Acopio → Transporte → Certificación → Liquidación)

1. **Pre-requisito fiscal:** Productor, acopiador, corredor y planta destino activos en **SISA** (con **Estado SISA 1, 2 o 3** vigente, que define las alícuotas de retención de IVA y Ganancias y el reintegro sistémico). Si hay contrato previo a fijar o forward, registración en **SIO-Granos** (Bolsas de Comercio) e instrumentación/sellado.
2. **Traslado del grano (`WSCPE` — Carta de Porte Electrónica):** antes de que el camión salga del lote o planta, se emite la **CPE Automotor** (o Ferroviaria / Derivados Granarios) con origen (campo/planta), grano, campaña, peso bruto/tara estimados (o pesaje en destino), titular, remitente comercial, corredor, destinatario, destino (planta SISA), transportista, chofer y patentes chasis/acoplado.
3. **Eventos en tránsito y descarga en planta (`WSCPE`):** el camión llega a puerto o acopio -> el destino registra **`confirmarArriboCPE`** (o **`desvioCPE`** a otra planta, o **`rechazarCPE`**) -> tras calada (humedad, cuerpos extraños, zaranda, grado) y balanza oficial de entrada/salida, registra **`confirmacionDefinitivaCPEAutomotor`** con los kilos brutos y tara reales descargados.
4. **Acondicionamiento y Certificación Primaria de Granos (`WSCPG` / `WSLPG`):** si el grano queda depositado en el acopio/cooperativa sin fijar precio todavía, la planta aplica tablas oficiales de **merma por secado, zarandeo y volátil**, factura o deduce gastos de acondicionamiento y emite el **Certificado Primario de Depósito de Granos (COE)** (ex F.1116/A), generando un **saldo de kilos netos certificados** a favor del productor por grano y campaña (que luego puede tener certificados de *Retiro* o *Transferencia*).
5. **Comercialización y Liquidación (`WSLPG` Primaria vs. `WSLSG` Secundaria):**
   - Cuando el productor vende total o parcialmente esos kilos al acopio/exportador (o fija precio sobre un contrato), el operador comprador/corredor habilitado emite la **Liquidación Primaria de Granos (`WSLPG`, COE)** descontando del saldo de certificados disponibles y calculando retenciones de IVA y Ganancias según el **Estado SISA** del productor.
   - Si la venta ocurre entre dos operadores secundarios (ej. acopio vende a exportador), se emite **Liquidación Secundaria de Granos (`WSLSG`, COE)** (el productor primario ya no interviene).
   - Ajustes posteriores (unificados, crédito/débito por diferencia de análisis de cámara arbitral, calidad o precio) referencian el COE original.

---

### Hallazgos específicos de Agro (`AUD-30`, `AUD-31`, `AUD-32`, `AUD-34`, `AUD-37`)

### `AUD-30` — Subespecificación en `WSLSP` de especies no cubiertas (ovinos/equinos/caprinos), doble comprobante de consignación, discrepancia de método WSDL (`ajustarLiquidacion` vs `generarAjuste`) y padrón SIOCAL
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-agro.md` (§AG1, L47-101).
- **Archivo y línea de código:** Planificado (cero código en `Modules/Arca`).
- **Descripción precisa:**
  1. `WSLSP` tiene operaciones diferenciadas para **bovinos/bubalinos y porcinos** (`generarLiquidacion`) y para **avícolas** (`generarLiquidacionAvicola`, con conceptos propios de crianza/integración), pero **no toda otra especie ganadera (ovinos, caprinos, equinos, camélidos) tiene liquidación específica independiente**: varias operan bajo esquemas de carnes/faena general o facturación común según actividad CLAE. Prometer «otras especies» sin contrastar las tablas vivas `consultarTiposComprobante` y `consultarCategorias` del WSDL actual induce a error.
  2. El plan menciona consignación y líquido producto en una sola línea (`L86`), pero no modela que un **consignatario de hacienda** debe emitir y conciliar **dos liquidaciones vinculadas por remate/tropa** (Liquidación de Compra al frigorífico comprador + Cuenta de Venta y Líquido Producto al productor vendedor, trasladando o desglosando gastos, comisiones, flete y guías).
  3. El propio plan detecta (`L78-79`) una contradicción interna del manual `v2.0.6` entre `ajustarLiquidacion` (§2.7.19) y `generarAjuste` (§4.7), que requiere inspección directa del `?wsdl` en `fwshomo` antes de escribir el contrato C#.
  4. El manual histórico habla de `RUCA`, hoy reemplazado por **SIOCAL** (*Sistema de Información de Operadores de Carnes y Lácteos*, SAGyP): el modelo de participantes debe validar matrícula SIOCAL y RENSPA vigentes.
- **Evidencia verificable:** `2026-12-18-arca-agro.md#L47-L89` contrastado con normativa SAGyP/ARCA vigente (Apartado 3, #24 y #38).
- **Consecuencia:** Modelo de dominio insuficiente para consignatarias/ferias y errores de contrato SOAP al implementar ajustes pecuarios.
- **Recomendación concreta:** 1) Descargar y versionar en `tests/` el WSDL exacto de `fwshomo.arca.gov.ar/wslsp/LspService?wsdl` en la Tarea `07` antes de diseñar DTOs. 2) Modelar la entidad **Operación/Tropa Pecuaria** que agrupa `1..N` DT-e de respaldo, `1..N` Liquidaciones `WSLSP` (soportando el par Compra + Líquido Producto en consignación) y `0..N` Ajustes (físicos, monetarios y financieros) con control de saldos de cabezas y kilos por ítem y por DT-e.
- **Dependencias:** ADR sectorial (`AUD-13`) y Tarea `07`.
- **Criterio de aceptación:** Emisión en homologación de: (a) compra directa bovina, (b) operación de consignación porcina con su par Compra + Líquido Producto cuadrando comisiones y gastos, (c) liquidación avícola y (d) ajuste físico y monetario validando no exceder el saldo de cabezas/kilos del original.

---

### `AUD-31` — Fusión riesgosa de `WSLPG`, `WSLSG` y `WSCPG` en `AG4b`, y omisión del Estado `SISA` (1/2/3/Inactivo) y `SIO-Granos` para el cálculo determinista de retenciones de granos
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-agro.md` (§AG4b, L186-200), `docs/plans/2026-12-18-arca-catalogo.md` (L257).
- **Archivo y línea de código:** Planificado (cero código).
- **Descripción precisa:**
  1. `AG4b` agrupa bajo `WSLPG` la Certificación Primaria, la Liquidación Primaria (LPG) y la Liquidación Secundaria (LSG). En ARCA, **Liquidación Secundaria (`WSLSG`) y Certificación Primaria de Granos (`WSCPG` / `WSCertificacion`, RG 3691)** tienen contratos/operaciones, actores habilitados y reglas fiscales propias, y todos devuelven **COE** (no CAE) numerado por `ptoEmision` + `nroOrden`.
  2. El cálculo del importe neto a pagar en una LPG depende críticamente de la calificación del productor en **SISA (Estado 1, Estado 2, Estado 3 o Inactivo/Sin SISA)**, que modifica drásticamente las alícuotas de retención de IVA y de Impuesto a las Ganancias. Sin consultar o registrar con vigencia diaria el Estado SISA de la contraparte, el sistema **no puede ofrecer una vista previa determinista del neto de la liquidación**.
  3. Tampoco contempla la referencia al registro de contrato en **SIO-Granos** ni las tablas de cálculo de **mermas técnicas de secado y zarandeo** entre la CPE confirmada y el Certificado de Depósito.
- **Evidencia verificable:** `2026-12-18-arca-agro.md#L188-L199`.
- **Consecuencia:** Imposibilidad de previsualizar importes netos reales antes de emitir un COE en `WSLPG` y ruptura de trazabilidad entre kilos descargados en CPE y kilos disponibles para liquidar.
- **Recomendación concreta:** Separar `AG4b` en tres entregables explícitos con su propio descriptor WSDL verificado: `AG4b-1` (**Certificación Primaria de Depósito/Retiro/Transferencia + libro de saldos de kilos por planta/productor/grano/campaña**), `AG4b-2` (**Liquidación Primaria `WSLPG` + tabla parametrizable de alícuotas por Estado SISA + referencia de contrato/SIO-Granos**) y `AG4b-3` (**Liquidación Secundaria `WSLSG`**).
- **Dependencias:** Solicitud temprana de adecuación de CUIT y set de datos de prueba a `sri@arca.gob.ar` (Día 1).
- **Criterio de aceptación:** Cadena completa probada en simulador y homologación: `CPE confirmada (30.000 kg brutos) -> Merma secado -> Certificado Depósito COE (28.800 kg netos) -> 2 LPG parciales concurrentes (20.000 kg + 10.000 kg -> la segunda rechazada por exceder saldo de 8.800 kg)`.

---

### `AUD-32` — Falta de máquina de estados multi-actor y alertas de vencimiento en tránsito para `WSCPE` y Remitos Electrónicos (`WSREMCARNE`, `WSREMHARINA`, `WSREMAZUCAR`)
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-agro.md` (§AG3 y §AG4a, L146-185).
- **Archivo y línea de código:** Planificado (cero código).
- **Descripción precisa:** A diferencia de una factura (que termina al obtener el CAE), una **Carta de Porte (`WSCPE`)** o un **Remito Cárnico/Harinero/Azucarero** es un **documento vivo de logística con vencimiento horario/diario estricto** donde distintos actores externos ejecutan transiciones en ARCA fuera de nuestra app (el titular autoriza la carga, el remitente emite antes de partir, en ruta puede haber contingencia o desvío, y la planta destino confirma arribo y luego confirmación definitiva o rechazo parcial/total). Como nuestra arquitectura prohíbe el polling periódico en reposo (`ADR 0049`), el plan no define cómo se entera la empresa de que una CPE está por **vencer en ruta sin arribo confirmado** o que el frigorífico receptor registró una **diferencia/rechazo parcial** en `WSREMCARNE`.
- **Evidencia verificable:** Premisa `ADR 0049` (*cero consultas periódicas de descubrimiento en reposo*) frente a `2026-12-18-arca-agro.md#L180-L184`.
- **Consecuencia:** Cartas de porte vencidas con camión en ruta (infracción grave en control caminero/AFIP) o facturación errónea de un remito cárnico que tuvo rechazo parcial en recepción, o violación del `ADR 0049` si alguien agrega un poller cada 5 minutos a ARCA.
- **Recomendación concreta:** Respetar estrictamente `ADR 0049`/`ADR 0050` usando **eventos de calendario a plazo conocido** (igual que el vencimiento de turnos en RabbitMQ / agenda pasiva `C8.5`): al emitir una CPE o un Remito con `FechaVencimiento` conocida, programar un **único despertar puntual** `N` horas antes de su vencimiento exacto para consultar estado una sola vez y alertar al responsable si sigue en tránsito, complementado con botón «Sincronizar estado con ARCA» bajo demanda al abrir la bandeja o antes de facturar el remito.
- **Dependencias:** Agenda de avisos (`C8.5`) o mensajes diferidos RabbitMQ (`x-opt-delivery-time`).
- **Criterio de aceptación:** Cero consultas a ARCA cuando no hay viajes activos con alarma programada (`BackgroundPollingTests` en verde), alerta puntual antes del vencimiento de una CPE sin arribo y bloqueo de facturación automática de un REC hasta refrescar su estado de recepción real en `WSREMCARNE`.

---

### `AUD-34` — Omisión en `AG2a` (DT-e SENASA) del **Cierre Obligatorio del DT-e en destino**, guías provinciales / **DUT** y catálogo estructurado de Establecimientos y `RENSPA`
- **Severidad:** **Alta**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-agro.md` (§AG2, L103-145).
- **Archivo y línea de código:** Planificado (cero código).
- **Descripción precisa:**
  1. En SENASA (`SIGSA`), emitir el DT-e es solo la mitad del trámite: **todo DT-e debe cerrarse obligatoriamente en SIGSA dentro del plazo reglamentario una vez arribada la hacienda**. Si queda un DT-e abierto sin cerrar, **SENASA bloquea el RENSPA e impide emitir nuevos DT-e** en el próximo embarque. `AG2a` menciona registrar el cierre en una línea (`L125`), pero no diseña la alerta de vencimiento de cierre ni la validación de la constancia de cierre PDF de SIGSA.
  2. Tampoco contempla que en provincias ganaderas clave (como Provincia de Buenos Aires con el **DUT — Documento Único de Tránsito**) el trámite unifica el DT-e de SENASA con la Guía Municipal de traslado, mientras que en otras provincias (Córdoba, Santa Fe, Entre Ríos, Corrientes, La Pampa) la **Guía Policial / Municipal de Ganado** es un documento y tasa aparte que luego se descuenta como gasto en la liquidación `WSLSP`.
  3. No existe hoy un catálogo maestro tipado de **Establecimientos y RENSPA** (con validación del formato oficial de RENSPA `NN.NNN.N.NNNNN/NN`, CUIT titular, localidad/provincia y especie) vinculado a cada cliente/proveedor.
- **Evidencia verificable:** `2026-12-18-arca-agro.md#L110-L132`.
- **Consecuencia:** Bloqueos sanitarios reales en SIGSA por DT-e olvidados sin cerrar y gastos de guías omitidos en las liquidaciones de consignación.
- **Recomendación concreta:** Incorporar en `AG2a`: (1) validador determinista de número de `RENSPA` y catálogo de Establecimientos por contraparte, (2) ciclo de estados explícito del DT-e (`Borrador preparado -> Pendiente emisión SIGSA -> Emitido en tránsito -> Arribado pendiente de cierre -> Cerrado con constancia SIGSA / Anulado`), con recordatorio puntual antes de vencer el plazo de cierre, y (3) soporte opcional de adjunto/importe de Guía Provincial o marca DUT para prellenar automáticamente las deducciones de `WSLSP`.
- **Dependencias:** Ninguna externa (funciona 100 % en modo asistido + lectura documental).
- **Criterio de aceptación:** Flujo completo probado: preparación de borrador con RENSPA validados, subida de PDF de DT-e emitido (extracción de número, vigencia, categorías y cabezas), alerta de cierre pendiente, subida de constancia de cierre e imputación de sus cabezas y gasto de guía en un borrador de `WSLSP`.

---

### `AUD-37` — Omisión del Remito Digital de mercaderías generales (**RG 5678/2025** con CAI) y del **COT provincial (ARBA / Santa Fe)**
- **Severidad:** **Media**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` y `docs/plans/2026-12-18-arca-agro.md`.
- **Archivo y línea de código:** No contemplado.
- **Descripción precisa:** El plan cubre remitos sectoriales de ARCA (`WSREMCARNE`, `WSREMHARINA`, `WSREMAZUCAR`) y `WSCPE`, pero omite por completo el traslado de **insumos agropecuarios (semillas, agroquímicos, fertilizantes, repuestos, alimento balanceado) y mercaderías comerciales/industriales generales**, que se amparan con **Remito R / X Digital (RG 1415 actualizada por RG 5678/2025 con CAI y confirmación electrónica de recepción)** más el **Código de Operación de Traslado (COT)** ante **ARBA (Buenos Aires)** o **API (Santa Fe)**.
- **Evidencia verificable:** Verificación normativa en Apartado 3 (#58 y #59).
- **Consecuencia:** Una agronomía, cooperativa agropecuaria o distribuidora puede liquidar granos pero no puede despachar legalmente un camión de fertilizantes o mercadería general desde la misma plataforma.
- **Recomendación concreta:** Planificar en etapa posterior un talonario de **Remito Digital con control de rango/vencimiento de CAI + enlace/confirmación de recepción (RG 5678/2025)** y conector opcional a **WS COT (ARBA/Santa Fe)** con clave CIT cifrada en anillo propio.
- **Dependencias:** Ninguna sobre el primer tramo de ARCA.
- **Criterio de aceptación:** Emisión de Remito R digital validando vigencia y tope numérico de CAI, PDF con QR/código de barras CAI, registro de conformidad de recepción y vínculo opcional con factura posterior.

---

### `AUD-38` — Residuos en el árbol de trabajo local y falta de fixtures WSDL congelados con hash SHA-256 para detectar cambios silenciosos de ARCA
- **Severidad:** **Baja**
- **Documento y sección afectada:** `docs/plans/2026-12-18-arca-catalogo.md` (§Trabajo repetible, L37-39).
- **Archivo y línea de código:** Raíz del backend (`?? d.results)` en `git status`) y `tests/ArquitecturaBase.Api.IntegrationTests/Modules/Arca/`.
- **Descripción precisa:** 1) En el working tree local del backend existe el archivo huérfano sin trackear `d.results)` detectado en `git status`. 2) Aunque el plan recomienda registrar la huella de cada contrato WSDL/OpenAPI, hoy `Modules/Arca` no versiona en `tests/` los snapshots sanitizados de los WSDL oficiales (`wsaa`, `wsfev1`, `personaServiceA5`) junto a un test de contrato que valide los elementos XML exactos que generan `ArcaInvoicingClient` y `ArcaRegistryClient` contra los XSD de esos WSDL.
- **Evidencia verificable:** `git status --short` ejecutado en esta auditoría (`?? d.results)`) e inspección de `tests/.../Modules/Arca`.
- **Consecuencia:** Un error sutil de orden de elementos `xs:sequence` o de casing en un nodo XML pasa los tests contra `FakeArcaVouchers` (que lee con `XElement` flexible) pero es rechazado por el parser estricto JAX-WS / Axis / .NET ASMX de ARCA en homologación.
- **Recomendación concreta:** 1) Limpiar `d.results)` del workspace local. 2) Incorporar en `tests/` validación `XmlSchemaSet` (XSD oficial extraído del WSDL de cada servicio de ARCA) sobre cada request SOAP generado por nuestros clientes antes siquiera de tocar la red.
- **Dependencias:** Descarga de WSDLs en `Tarea 07` / `H01`.
- **Criterio de aceptación:** Test automático `ArcaSoapSchemaValidationTests` que valida contra el XSD oficial del WSDL el 100 % de los requests XML generados por `ArcaAuthClient`, `ArcaRegistryClient` y `ArcaInvoicingClient` (y cada nueva familia).
