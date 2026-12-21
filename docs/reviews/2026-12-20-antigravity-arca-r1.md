# Revisión independiente ARCA-R1 — Verificación de auditoría, plan corregido y entregas V1 y V2

- **Fecha:** 2026-12-20
- **Auditor:** Antigravity (auditor técnico y funcional independiente, modo estricto de solo lectura)
- **Dictamen de la entrega `ARCA-R1`:** **requiere cambios**
- **Alcance exacto revisado:**
  - **Backend (`ArquitecturaBase`):** rango solicitado `5e199bc24 → 2a989f3ad` (`9897a4241` verificación y plan; `25d85f826` arreglo `V1` / `AB-423`; `2a989f3ad` arreglo `V2` / `AB-424`), contrastado contra el código fuente de `Modules/Arca`, `Modules/BusinessForms`, `Modules/ArtificialIntelligence`, `Modules/WhatsApp`, `docs/features/arca.md`, `docs/architecture/premisas-de-la-plantilla.md` y los ADR `0018`, `0023`, `0025`, `0027`, `0028` y `0031`.
  - **Frontend (`ArquitecturaBaseFront`):** commit solicitado `f7d5486c` (`src/features/arca/**`, `src/features/business-forms/**`, `src/locales/{es,en}/arca*.json`).
  - **Movimiento del árbol de trabajo durante la lectura:**
    - Al iniciar la revisión (`20:33 -03:00`), `ArquitecturaBase` estaba en `HEAD = afbf08818` (con modificaciones locales de otra sesión en `harnesses/assistant-qualification/*` y dos rutas sin seguimiento: `d.results)` y `docs/reviews/2026-12-17-auditoria-cliente-mcp-y-dab-antigravity.md`) y `ArquitecturaBaseFront` estaba en `HEAD = 5b81c838` (con cambios locales de otra sesión en `docs/guides/escenas-visuales.md`, `docs/marketing/video-60s/produccion/fixtures.cjs` y `docs/design/notificaciones.md`).
    - Durante la revisión (`20:51 -03:00`), **el árbol del backend cambió**: otra sesión commiteó `941d920ad` (`test(whatsapp,formularios): calificación en vivo de la carga conversacional en verde (AB-375, AB-338)`). Se comprobó con `git log 2a989f3ad..941d920ad` y `git log f7d5486c..5b81c838` que **ningún archivo de `Modules/Arca`, `src/features/arca` ni los planes/revisiones de ARCA sufrió modificaciones** fuera de los tres commits auditados (`9897a4241`, `25d85f826`, `2a989f3ad`).

### Motivo ejecutivo del dictamen «requiere cambios»

La verificación del 20/12 (`9897a4241`) elevó sustancialmente el rigor del proyecto: corrigió con razón cuatro afirmaciones excesivas de nuestra auditoría inicial (hosts `afip.gov.ar` de homologación en `AUD-02`, `CanMisMonExt` en pesos en `AUD-05`, no colisión de `document.Cancels` en `AUD-06` y operaciones de `LSG`/`CPG` dentro del WSDL de `WSLPG` en `AUD-31`), detectó siete problemas reales nuevos (`NV-01` a `NV-07`) y reordenó acertadamente el primer tramo con `V1`–`V5` y la fila `29` del ADR sectorial.

Sin embargo, la entrega **`ARCA-R1` requiere cambios puntuales antes de dar por cerradas `V1` y `V2`, antes de ejecutar `H01`/`H04` con el titular y antes de codificar `V3` y `V4`**:

1. **`V1` (`25d85f826`, marcada `[x]`) incumple la mitad visible de su criterio de aceptación y deja abierto un caso idéntico en `H01`:** el front (`ServiceRows.tsx:37-40`) ignora `check.failureCode` y muestra siempre el genérico *«ARCA rechazó la consulta»* (nunca dice qué falta en la constancia); si la CUIT en homologación viene sin `<errorRegimenGeneral>`/`<errorMonotributo>` pero sin inscripción activa en IVA `30`/`32` ni Monotributo (o con `<errorConstancia>`), `V1` igual guarda `NotRegistered`, **activa la conexión en verde** y falla después al emitir con `IssuerNotRegistered`; y en una renovación sobre conexión ya activa, un error parcial transitorio del padrón impide promover el certificado nuevo (`R1-01`, `R1-02`).
2. **`V2` (`2a989f3ad`, marcada `[x]`) resuelve el truncamiento con `…` del emisor, pero introduce dos defectos geométricos demostrados en la paginación y su test no inspecciona el PDF:** `TableHeader` se dibuja en la Hoja 1 antes de verificar si entra el primer ítem (dejando un encabezado de tabla vacío huérfano cuando emisor + receptor son largos) y en Hoja 2+ (donde `StartPage` repite todo el emisor más `Hoja N`, `+14 pt`) `Above` y `Footer` se dibujan en `Y` fijo sin salto previo, **pisando físicamente los renglones con los subtotales de IVA / leyenda RG 5003** (`R1-03`). Además, el renglón `Condición frente al IVA` sin `Wrap` invade `51,90 pt` la columna derecha con condición `16` y `GrossIncomeNumber` de 30 caracteres desborda el marco derecho (`R1-04`).
3. **La pantalla de alta en `Testing` (`SetupZones.tsx` y `model.ts`) guía a pantallas de Producción y a una URL directa de WSASS sin sesión SSO (`R1-05`)**, contradiciendo la guía `2026-12-18-arca-homologacion.md` justo antes de ejecutar `H01`.
4. **Dos refutaciones parciales en `2026-12-20-verificacion-auditoria-arca.md` son inexactas contra el código (`AUD-16` con *«Otro: escribir la CUIT»* y `AUD-18` ante vencimiento de lease con pérdida de CAE)** y **los diseños propuestos para `V3` y `V4` tienen huecos concretos** (`ConfirmedAtUtc` vs reloj del worker, flujo `Cuando se aprueba` / `NV-07` bloqueado por `403` en `FormIssueDecisionRecorder:32`, y puntos no elegibles en `V4`) que deben ajustarse antes de implementarlos (`R1-06`, `R1-07`).

---

## 1. Cuestionamiento crítico de `2026-12-20-verificacion-auditoria-arca.md`

### 1.1. Confirmación del error de citas en nuestro Anexo 04 (autocrítica del auditor)

**Confirmado al 100 %.** En nuestra auditoría inicial del 18/12, las fichas canónicas de los volúmenes [`02-hallazgos-tecnicos-arquitectura-seguridad-agro.md`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/reviews/2026-12-18-auditoria-integral-arca-agro-ia/02-hallazgos-tecnicos-arquitectura-seguridad-agro.md) y [`03-ia-whatsapp-documentos-y-escenarios.md`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/reviews/2026-12-18-auditoria-integral-arca-agro-ia/03-ia-whatsapp-documentos-y-escenarios.md) tienen numeración estable `AUD-01..AUD-38`, pero al redactar las síntesis del volumen [`04-mercado-arquitectura-roadmap-pruebas-fuentes.md`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/reviews/2026-12-18-auditoria-integral-arca-agro-ia/04-mercado-arquitectura-roadmap-pruebas-fuentes.md) (§15, §16.2, §17.1, §19 y anexo final) citamos IDs desplazados de un borrador previo:

| Cita errónea en Anexo 04 | Tema citado | ID canónico real (Anexos 02 y 03) |
|---|---|---|
| `AUD-05` (en Tarea `01` / `E0.2`) | Hosts `afip.gov.ar` vs `arca.gob.ar` | **`AUD-02`** |
| `AUD-07` (en `E0.1` y `[F-09]`) | Filtro de puntos `CAE` vs `CAEA` | **`AUD-10`** |
| `AUD-09` (en Tareas `03`, `05`, `08`, `E0.1`) | Fail-open de `Represents()` y `FEDummy` sin `<Auth>` | **`AUD-14`** (`AUD-09` real es `SoapEnvelope > 512 KiB`) |
| `AUD-11` (en §15.1, §16.2.2, `E2.A1`) | `ArcaVoucher` fijo en 6 códigos ARS e `ImpTrib = 0` | **`AUD-05` / `AUD-12`** (`AUD-11` real es `Scope = 1`) |
| `AUD-12` (en §15.2, §16.2.2, `E2.A2`) | Saldos de comprobantes y Libro de Compras | **`AUD-07`** (saldos) y **`AUD-29`** (compras) |
| `AUD-13` (en §15.1, §15.2, §16.2.1, `E1.4`) | `Scope = 1` mono-CUIT y mono-ambiente | **`AUD-11`** (`AUD-13` real es `WSAUTH`/REST + fronteras) |
| `AUD-14` (en §16.2.1, Tarea `26`, `E5.1`) | `WSAUTH` JWT REST en `SETIWS` | **`AUD-13`** |
| `AUD-19` (en §15.1, `E0.4`, `D-03`) | Clave Fiscal de la plataforma en servidor (robot) | **`AUD-14`** (`AUD-19` real es cupos por host + backoff 1 h) |
| `AUD-29` (en §16.2.5, Tarea `07`, `E0.5`) | Conflicto normativo `AB-145` de familias sectoriales | **`AUD-13`** (`AUD-29` real es modelo de Comprobantes Recibidos) |
| `AUD-30` / `AUD-31` / `AUD-32` (en §17.1 `19–21`) | Granos `WSLPG/LSG/CPG`, `DT-e SENASA`, `SISA/SIOCAL` | **`AUD-31`**, **`AUD-34`** y **`AUD-30`/`AUD-31`** respectivamente |
| `AUD-35` / `AUD-37` (en §15 y §17.3) | Invertidos entre sí (*Remito RG 5678 / COT* vs *CSV Mis Comprobantes / Portal IVA*) | **`AUD-37`** = Remito/COT; **`AUD-35`** = CSV Mis Comprobantes / Portal IVA |

La decisión de Claude de regirse únicamente por los identificadores de las fichas de los Anexos 02 y 03 es correcta y rige de aquí en adelante.

---

### 1.2. Evaluación crítica donde Claude descartó partes (`AUD-02`, `AUD-05`, `AUD-06`, `AUD-31` y descartes puntuales)

| Hallazgo y parte descartada | Veredicto del auditor independiente | Fundamento en código o fuente oficial |
|---|---|---|
| **`AUD-02` — Host `awshomo.arca.gob.ar` y riesgo de suplantación por falta de `X509Chain`** | **Confirmado el descarte del cambio de host; matizado el resto** | 1) El Manual WSFEv1 v4.8 (01/12/2026) sigue publicando `wswhomo.afip.gov.ar`, y la infraestructura SOAP de homologación (`wsaahomo`, `wswhomo`, `awshomo`, `fwshomo`) opera sobre `*.afip.gov.ar`; cambiar `appsettings.json` sin respuesta viva habría roto `H01`.<br>2) Es correcto que **ante ARCA** no hay suplantación porque WSAA verifica la cadena X.509 en `LoginCms`, y en una renovación fallida `ArcaConnectionTestService.cs:42` no promueve el certificado `Pending`. Queda únicamente como deuda menor de usabilidad aceptar `.cer` en DER binario y validar `NotBefore` (`ArcaCredentialService.cs:49-53, 88`). |
| **`AUD-05` — Obligatoriedad de `CanMisMonExt` en `PES`** | **Confirmado el descarte en `PES`** | En WSFEv1 Manual 4.8 (p. 71), cuando `MonId = PES`, el campo `CanMisMonExt` **no debe informarse** (o informarse `N`; informarlo indebidamente en pesos dispara rechazo de validación). Mientras la emisión esté restringida a `PES`, omitir `CanMisMonExt` en `ArcaInvoicingClient.cs:148-150` es **100 % correcto**. Pasa a ser obligatorio recién al habilitar moneda extranjera en la forma `v2` (Tarea `22`). |
| **`AUD-06` — Superposición de `document.Cancels` en Notas de Crédito** | **Confirmado para `document.Cancels`, pero existe superposición real 14 pt más arriba (`R1-04`)** | `ArcaFiscalDocumentPolicy.cs:88-91` arma una plantilla fija cuyo peor caso (`"Anula la Factura B 99998-99999999 del 28/12/2026"`) mide exactamente **`222,04 pt`** en `PublicSans-Regular` `9 pt`, entrando en los `257,64 pt` disponibles antes de `middle + 4` (`301,64 pt`). Claude tuvo razón allí. **Pero en la fila inmediatamente superior (`ArcaFiscalPdfRenderer.cs:232`)**, `"Condición frente al IVA: Monotributo Trabajador Independiente Promovido"` (código `16`) mide **`309,54 pt`** y pisa `51,90 pt` la columna derecha (`R1-04`). |
| **`AUD-31` — `WSLSG` y `WSCPG` como servicios WSN separados** | **Confirmado en capa WSDL/WSAA; vigente la separación funcional** | En el descriptor oficial `LpgService?wsdl` (`wslpg`), tanto Liquidación Secundaria (`lsgAutorizar`, `lsgConsultar*`) como Certificación Primaria de Granos (`cgAutorizar`, `cgConsultar*`) son operaciones del **mismo servicio WSN `wslpg`**, no códigos de ticket WSAA separados. A nivel de dominio y entregas siguen siendo tres circuitos con actores, saldos de kilos y reglas distintas, tal como Claude ya reflejó al partir la Tarea `21` en `2026-12-18-arca-entregas.md:56`. |
| **`AUD-08`, `AUD-23`, `AUD-26` — Correcciones fácticas puntuales al código citado** | **Confirmadas las tres correcciones fácticas** | 1) En `AUD-08`, `ArcaVoucherOrderPolicy.cs:77-78` **rechaza** `PaymentDueOn != null` cuando `Concept == 1` (`ServicePeriodInvalid`) en vez de borrarlo en `:39` (el efecto funcional de impedir FCE MiPyME de productos se mantiene y va a Tarea `23`).<br>2) En `AUD-23`, `Inicio` **sí tiene endpoint de audio** (`AiAssistantController.cs:91`, `POST api/ai/assistant/audio`); lo que falta en Web es `POST` en `FormReceivedDocumentsController` y desacoplar adjuntos/lectura en `Inicio` de `formtemplates.manage`.<br>3) En `AUD-26`, `FormDocumentPreparationPolicy.cs:51` **rechaza explícitamente** PDFs de `> 10` páginas (`TooManyPages`), no descarta páginas en silencio. |

---

### 1.3. Cuestionamiento donde Claude bajó severidad o declaró «alcance documentado» (`AUD-07, 11, 12, 16, 18, 19, 21, 24` y relacionados)

1. **`AUD-16` (Crítica → Media, «Alta con NV-04») — REFUTACIÓN PARCIAL EN CÓDIGO:**
   - Claude afirma (`verificacion-auditoria-arca.md:63`): *«Los datos del cliente y "precios con IVA" quedan congelados en la respuesta»*.
   - **Eso es falso cuando el operador elige `«Otro: escribir la CUIT»` (`ArcaInvoiceStandard.OtherCustomer`)**: en [`ArcaStructuredRecordIssuer.cs`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Channels/Invoicing/ArcaStructuredRecordIssuer.cs#L29-L73), la respuesta guardada en `BusinessForms` solo congela el código `"other"` y los 11 dígitos de `customer_tax_id`. `PreviewAsync` (`L29`) resuelve los datos del receptor llamando a `CustomerAsync` → `parties.FindAsync(taxId)` (caché Redis de 10 minutos), y al confirmar más tarde **`EnqueueAsync` (`L39`) vuelve a invocar `CustomerAsync(request.Data)` contra el padrón**. Si expiró el TTL de 10 min y cambió la condición en padrón (o entre ambientes `NV-04`), cambia `ReceiverVatConditionId`, lo que puede mutar la clase de **Factura B a Factura A** y —con `pricesIncludeVat = false`— **aumentar un 21 % el total a cobrar respecto de lo que la persona confirmó**.
   - **Veredicto del auditor:** Con `NV-04`, `NV-05`, `NV-06`, `NV-07` y el re-lookup de `«Otro: escribir la CUIT»`, la severidad conjunta es **Alta** (Crítica antes de cualquier reconexión o piloto productivo `Tarea 28`), y su mitigación manual en `H03` es aceptable **únicamente** en laboratorio aislado mientras se diseña y cierra `V3`.

2. **`AUD-18` (Alta → Baja: *«cada paso exige el fence y el número y la huella se guardan antes del CAE: no hay doble emisión posible»*) — REFUTACIÓN TÉCNICA DE CASO DE BORDE:**
   - Es verdadero que `PendingVoucherId` y `AssignNumberAsync` impiden emitir **dos números distintos (`N` y `N + 1`)** para el mismo comprobante.
   - **Pero Claude omitió qué ocurre con el `CAE` otorgado cuando vence `Lease` (`180 s`) durante un `FECAESolicitar(N)` lento:**
     1. Host A reserva con `Fence = 1`, persiste `Number = N` y queda esperando la respuesta HTTP de `FECAESolicitar(N)` más allá de `t = 180 s` (porque ni `AssignNumberCoreAsync` en `ArcaVoucherStore.cs:140` ni `ReconcileCoreAsync` en `L159` renuevan `sequence.LeaseUntilUtc`).
     2. En `t = 181 s`, Host B ejecuta `ReserveAsync`: vence la lease, sube a **`Fence = 2`** y toma el mismo `PendingVoucherId` (`Number = N`). Si ARCA aún no terminó el commit de Host A, `FECompConsultar(N)` de Host B ve `602` (no existe) y **Host B dispara un segundo `FECAESolicitar(N)` concurrente**.
     3. En `t = 183 s`, ARCA termina el pedido de Host A otorgando `CAE = X`. Host A llama a `CompleteAsync(Fence = 1)` (`ArcaVoucherProcessor.cs:157`), que devuelve `false` porque `OwnedAsync` (`ArcaVoucherStore.cs:242`) ve `Fence == 2`. **Host A descarta silenciosamente `CAE = X` e imprime un log falso de éxito (`LogAnswered("ARCA answered Approved...")` en `L158`, porque ignora el `bool` de `CompleteAsync`!)**.
     4. Si ARCA responde al pedido superpuesto de Host B con `502` o `10016`, queda `Uncertain` y la próxima ronda recupera `CAE = X`; **pero si ante la colisión en vuelo ARCA responde `Resultado = "R"` con cualquier otro código fuera de `{500, 501, 502, 10016}`, Host B ejecuta `voucher.Reject(...)` (`ArcaVoucherStore.cs:210-213`), borrando `Number = null` y marcando `Rejected` un comprobante que ARCA sí autorizó**.
   - **Veredicto del auditor:** Severidad **Media** (no bloquea `H01–H04` de un solo host, pero **no debe degradarse a «mejora opcional» en `28`**: renovar `LeaseUntilUtc` al numerar/reconciliar y verificar el `bool` de `CompleteAsync` antes de loguear son cambios mínimos obligatorios antes de correr múltiples réplicas en producción).

3. **`AUD-07`, `AUD-11`, `AUD-12`, `AUD-21` (Crítica → Media / Alta como «alcance documentado»):**
   - **Distinción metodológica aceptada con condición:** Es justo no clasificar como «defecto del código de las Etapas 1–6» una restricción que `ADR 0023 §6`, `ADR 0028 §2`, `arca.md` o `2026-12-18-arca-asistente.md` declararon explícitamente para `H01–H04`. Para **el Tramo 1 (`01–08`)**, no son bloqueos.
   - **Pero no son riesgos «Medios» para los Tramos 2 y 3 del propio plan auditado:**
     - `AUD-21` (correctamente mantenido en **Alta** por Claude) bloquea el 100 % de la Tarea `12` y del Orden `2` del plan maestro.
     - `AUD-11` (`Scope = 1`) contradice directamente `2026-12-18-arca-agro.md:90-91` (*«permisos para dos CUIT»*) e impide probar una familia nueva en `Testing` una vez que la instalación está en `Production`. Requiere `D-02` antes de `19/21/28`.
     - `AUD-07` y `AUD-12` requieren diseño explícito de dominio/ADR **antes** de abrir `15`, `17`, `19`, `21`, `22` y `23` (como Claude ya anotó en la columna «Tarea y cierre» de `verificacion-auditoria-arca.md:44,49`).

4. **`AUD-19` (Alta → Media) y `AUD-24` (Alta → Media):**
   - En **`AUD-19`**, aceptamos **Media**: el backoff de hasta 1 h está documentado en `ADR 0031`, aunque despertar las secuencias en `ArcaNoAnswer` cuando `POST /api/arca/connection/test` vuelve a verde debería entrar antes del piloto (`Tarea 28`).
   - En **`AUD-24`**, aceptamos la corrección de que `AiAssistantLimits` (`AiAssistantLimits.cs:3,33-35`) es un record de opciones configurable por `appsettings` (no `const`), donde la cuota diaria en pantalla se acota con `Math.Clamp(saved ?? 10, 1, InstallationDailyQuota)`. **Sin embargo, el tope `MaximumDefinitions = 16` en `AiAssistantCapabilityCatalogPolicy.cs:36` SÍ es una constante compilada (`public const int MaximumDefinitions = 16`)** y WhatsApp ya consume 15–16 herramientas: sigue siendo un cuello de botella **Alto** al abrir `AS6` / Tarea `16`.

5. **`AUD-10` (Media → Baja):**
   - Matiz verificado en código: Claude afirma que *«la pantalla muestra su tipo»* (`CAEA`). Eso ocurre **únicamente dentro del desplegable abierto** (`PointOfSaleZone.tsx:37`: `"00002 · CAEA"`). Una vez guardado, `ArcaInvoicingSettingsResponse` solo persiste y devuelve el entero `PointOfSale`, por lo que `PointOfSaleSection` (`PointOfSaleZone.tsx:98`) en la conexión activa muestra solo **`"00002"`**, ocultando que es `CAEA`. Resolverlo en `V5` antes o junto con `04` es adecuado.

---

### 1.4. Verificación independiente de los nuevos hallazgos `NV-01` a `NV-07`

| ID | Veredicto de Antigravity | Verificación en código y normativa oficial |
|---|---|---|
| **`NV-01`** | **Confirmado (parcialmente resuelto en V1; ver `R1-01` y `R1-02`)** | Antes de `25d85f826`, `ArcaRegistryServiceDefinition.cs` guardaba la empresa aunque `VatConditionErrors` no estuviera vacío. V1 frenó ese caso, pero dejó sin mostrar el motivo en el front (`R1-01`) y dejó pasar `VatCondition == NotRegistered` sin errores de grupo (`R1-02`). |
| **`NV-02`** | **Confirmado (Baja/Media fiscal)** | La **RG 1415 (Anexo II, A.I.1.b)** exige en el encabezado del comprobante el **domicilio comercial** vinculado al punto de venta en *Sistema Registral* (usando el domicilio fiscal solo cuando no existe local fijo, ej. viajantes). Hoy `ArcaFiscalDocumentPolicy.cs:65` imprime `payload.Issuer.FiscalAddress` (único domicilio que trae `getPersona_v2` en `<domicilioFiscal>`) y `ArcaInvoicingSettings` no permite declarar el domicilio comercial del punto de venta cuando difiere del fiscal. Bien asignado a `Tarea 06`. |
| **`NV-03`** | **Confirmado (Pendiente de evidencia en H01)** | `ArcaRegistryServiceDefinition.cs:20` declara `Required: true`. Si `awshomo` no tiene cargada la CUIT personal o devuelve error en la constancia, `TestAsync` da `passed = false` y la conexión no puede activarse. |
| **`NV-04`** | **Confirmado — Severidad Alta** | En WhatsApp, un `BusinessFormActionRun` en `Uncertain` / `AwaitingConfirmation` sobrevive a desconectar Homologación y conectar Producción (`ArcaConnections`). Al tocar «Emitir» días después, `FormIssueDecisionRecorder.cs:46` libera el run y `ArcaVoucherService.cs:61` lee la conexión vigente en ese instante (**Producción**), pudiendo emitir con valor legal real una prueba vieja de Homologación. |
| **`NV-05`** | **Confirmado — Severidad Media** | `StructuredIssuePreview` (`StructuredRecordIssueModels.cs:100-115`), `ArcaInvoiceIssuePolicy.cs:73-79`, `FormIssueConfirmationPolicy.cs:25-34` e `IssueConfirmDialog.tsx:22-25` omiten **ambiente, CUIT emisora y punto de venta**, incumpliendo `2026-10-31-arca-formularios-estandar.md:31` y `2026-12-18-arca-homologacion.md:63`. |
| **`NV-06`** | **Confirmado — Severidad Media** | En [`useEntryEditor.ts:72-76,160-161`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/business-forms/hooks/useEntryEditor.ts#L72-L76), `totals` usa `staleTime: Infinity` (`gcTime: 0` no actúa mientras el componente sigue montado). Si una pestaña queda abierta de un día a otro sin tocar campos, pulsar «Enviar» reutiliza `totals.data` viejo sin llamar a `issue-preview`, mostrando fecha/clase del día anterior y enviando luego al servidor para emitir con la fecha actual. |
| **`NV-07`** | **Confirmado y agravado — Severidad Media/Alta (ver `R1-06`)** | Verificado en [`FormIssueEntryPolicy.cs:42`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueEntryPolicy.cs#L42), [`FormApprovalService.cs:76-78`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormApprovalService.cs#L76-L78) y [`FormIssueActionService.cs:32-36`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueActionService.cs#L32-L36): si la regla «Emitir comprobante» está en **«Cuando se aprueba»**, la app le muestra «¿Emitimos la factura?» **al autor cuando carga** (con fecha/clase de ese día), la pantalla del aprobador **no muestra vista previa fiscal**, y al aprobar días después `ExecuteAsync` encola directo (si se cargó en la app) con fecha, conexión y clase del día de aprobación, o (si se cargó por WhatsApp) le vuelve a mandar «¿La emito?» por WhatsApp al autor después de aprobada. |

---

## 2. Hallazgos de esta revisión (`ARCA-R1`)

### A. Defectos demostrados en código (`V1`, `V2` y pantalla de alta `Testing`)

#### `R1-01` (reabre parcialmente `V1` / `NV-01`) — El front ignora `check.failureCode` en la prueba de conexión y nunca informa qué falta cuando falla la constancia propia
- **Severidad:** **Media**
- **Tarea:** `V1 · Padrón propio incompleto` (`AB-423`, marcada `[x]` en `2026-12-18-arca-entregas.md:26`)
- **Archivo y línea:**
  - [`ArcaRegistryServiceDefinition.cs#L30-L35`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Channels/Registry/ArcaRegistryServiceDefinition.cs#L30-L35)
  - [`ServiceRows.tsx#L37-L40`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/connection/ServiceRows.tsx#L37-L40)
  - [`arca.json#L128-L139`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/locales/es/arca.json#L128-L139)
- **Hecho observado:** En `V1`, `ArcaRegistryServiceDefinition.CheckAsync` devuelve `ArcaServiceCheckResponse.Failed(service, Failed, "Arca.Registry.VatConditionUnclear", ...)` (o `"registry.withoutData"` en `L31`) dentro del cuerpo `200 OK` de `ArcaTestResponse`. Aunque `ArcaCheck` en `src/features/arca/connection/api.ts:25` recibe `failureCode`, **`ServiceRows.tsx:37-40` jamás lee `check.failureCode`** y renderiza siempre `t("checks.Failed")` = **`«ARCA rechazó la consulta»`**.
- **Condición de reproducción:** Subir certificado o pulsar «Probar» con una CUIT cuya constancia devuelva `errorRegimenGeneral`, `errorMonotributo` o ausencia de nombre en `getPersona_v2`.
- **Resultado esperado:** Cumplir el criterio de aceptación escrito en `2026-12-18-arca-entregas.md:26` (*«Una constancia propia con errores no guarda la condición frente al IVA ni deja la conexión activa, **y el resultado dice qué falta**»*), mostrando en español e inglés que la constancia tiene observaciones que impiden determinar la condición frente al IVA (o que no devolvió datos de la CUIT).
- **Impacto:** En `H01`, si `awshomo` devuelve errores de régimen o datos vacíos para la CUIT personal, el operador ve «ARCA rechazó la consulta» y diagnostica erróneamente un problema de permisos/certificado en vez de un problema de datos registrales en el padrón de prueba.
- **Corrección mínima sugerida:** Mapear en `ServiceRows.tsx` los `check.failureCode` conocidos (`Arca.Registry.VatConditionUnclear`, `registry.withoutData`) a claves i18n específicas en `es/arca.json` y `en/arca.json`, conservando `checks.Failed` como respaldo genérico.
- **Prueba de aceptación:** Test unitario en `ArquitecturaBaseFront` sobre `ServiceRows` verificando el texto específico para `failureCode = "Arca.Registry.VatConditionUnclear"` y `"registry.withoutData"`.
- **¿Bloquea el cierre?** **Bloquea dar `V1` por cerrada** (ajuste chico de front previo o conjunto con `H01`).

---

#### `R1-02` (reabre parcialmente `V1` / `NV-01`) — Una constancia sin `errorRegimenGeneral`/`errorMonotributo` pero sin inscripción en IVA/Monotributo (o con `<errorConstancia>`) sigue activando la conexión y fallando recién al emitir con `IssuerNotRegistered`, y un error transitorio del padrón bloquea renovaciones
- **Severidad:** **Media**
- **Tarea:** `V1 · Padrón propio incompleto` (`AB-423`) y `03 · Ejecutar H01`
- **Archivo y línea:**
  - [`ArcaRegistryClient.cs#L28,L52-L67`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Registry/ArcaRegistryClient.cs#L28)
  - [`ArcaRegistryServiceDefinition.cs#L30-L39`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Channels/Registry/ArcaRegistryServiceDefinition.cs#L30-L39)
  - [`ArcaCompanyDataPolicy.cs#L20-L24`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Services/Registry/ArcaCompanyDataPolicy.cs#L20-L24)
  - [`ArcaConnectionTestService.cs#L41-L42`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Services/Connection/ArcaConnectionTestService.cs#L41-L42)
- **Hecho observado:** Existen dos huecos en la lógica de `V1`:
  1. `ArcaRegistryClient.VatGroups` (`L28`) solo lee `errorRegimenGeneral` y `errorMonotributo` (ignora `<errorConstancia>`), y `ArcaRegistryServiceDefinition.CheckAsync` (`L33`) solo frena si `person.VatConditionErrors.Count > 0`. Si una CUIT personal de desarrollador en `WSASS` tiene `datosGenerales` (nombre y domicilio) pero no está inscripta en Monotributo ni tiene los impuestos `30` o `32` (o viene con `<errorConstancia>`), `VatConditionErrors` es `[]`, `SaveAsync` guarda `ArcaVatCondition.NotRegistered`, **`CheckAsync` devuelve `Ready`, la conexión queda `Active` en verde y recién falla en `H02` al previsualizar/emitir con `Arca.Invoicing.IssuerNotRegistered`** (exactamente el síntoma tardío que `V1` buscaba eliminar).
  2. Inversamente, en una conexión productiva **ya activa** que ya tiene `ArcaRegistryCompany` válida guardada, si al renovar el certificado (`PUT /api/arca/connection/certificate`) ARCA devuelve temporalmente un error parcial en `errorRegimenGeneral`/`errorMonotributo`, `CheckAsync` falla y `ArcaConnectionTestService.cs:42` **impide promover el certificado nuevo**.
- **Condición de reproducción:** (1) `getPersona_v2` con `datosGenerales` válidos, `datosMonotributo = null` y `TaxIds = [11]` (Autónomos, sin 30 ni 32) con servicio `wsfe` elegido. (2) Renovación de certificado cuando `getPersona_v2` trae un ítem en `errorRegimenGeneral`.
- **Resultado esperado:** (1) Incluir `errorConstancia` al evaluar errores bloqueantes de constancia y, cuando Facturación (`wsfe`) está entre los servicios habilitados (o no se puede facturar como `NotRegistered`), impedir activar Facturación o advertir explícitamente en `Invoicing.IsCompleteAsync` / `CheckAsync` que la CUIT figura `No inscripta` para facturar. (2) Documentar o contemplar en renovación qué ocurre si el padrón está degradado.
- **Impacto:** Posible falso verde en `H01` seguido de bloqueo en `H02` con CUITs personales no inscriptas en IVA/Monotributo, y bloqueo de renovación de certificados ante degradación parcial de padrón.
- **Corrección mínima sugerida:** Incluir `errorConstancia` en la detección de constancia con errores en `ArcaRegistryClient` y validar que, si `wsfe` está habilitado (o en `ArcaInvoicingServiceDefinition.IsCompleteAsync`), la empresa tenga una condición fiscal apta para emitir (`!= NotRegistered`), devolviendo un motivo explícito.
- **Prueba de aceptación:** Test de integración `A_company_without_vat_or_monotax_cannot_activate_invoicing_or_reports_issuer_not_registered_on_setup` y test con `<errorConstancia>`.
- **¿Bloquea el cierre?** **Bloquea dar `V1` por cerrada.**

---

#### `R1-03` (reabre `V2` / `AUD-06`) — Encabezado de tabla huérfano en Hoja 1 y superposición física de renglones sobre Subtotales/Leyenda/Pie en `ArcaFiscalPdfRenderer` cuando el encabezado del emisor crece
- **Severidad:** **Media**
- **Tarea:** `V2 · Emisor entero en el PDF` (`AB-424`, marcada `[x]` en `2026-12-18-arca-entregas.md:27`)
- **Archivo y línea:**
  - [`ArcaFiscalPdfRenderer.cs#L144-L169,L193-L198,L267-L299`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Pdf/ArcaFiscalPdfRenderer.cs#L144-L169)
  - [`ArcaFiscalPdfRendererTests.cs#L61-L79`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/tests/ArquitecturaBase.Api.IntegrationTests/Modules/Arca/Invoicing/ArcaFiscalPdfRendererTests.cs#L61-L79)
- **Hecho observado:** Al permitir en `V2` que `StartPage` crezca dinámicamente con todos los renglones de `IssuerName` (hasta 300 chars en `ArcaRegistryCompanyConfiguration.cs:16`) e `IssuerAddress` (hasta 500 chars en `L18`), quedaron dos errores geométricos en `Layout.Draw` y una carencia en el test:
  1. **Tabla huérfana en Hoja 1 (`L146` vs `L151-155`):** `Draw` dibuja incondicionalmente `y = TableHeader(y)` en la Hoja 1 **antes** de verificar si el primer renglón entra antes de `limit = Height - Margin - FooterHeight - reserve`. Con un emisor largo (`StartPage = 289 pt`) + receptor largo con período (`Receiver → y = 471 pt`, `TableHeader → y = 487 pt`) en una Factura A (`limit = 537,89 pt`), un primer ítem de 6 líneas (`height = 71 pt`) cumple `487 + 71 = 558 > 537,89`: salta a Hoja 2 dejando en la Hoja 1 un encabezado `Descripción | Cantidad | Precio unit. | Alícuota | Subtotal` vacío sin filas.
  2. **Colisión vertical con `Above` y `Footer` en Hoja 2+ (`L151-167`):** `StartPage` repite todo el emisor en cada hoja más `Hoja N` (`+14 pt` extra en Hoja 2+). Tras saltar de hoja (`y = TableHeader(StartPage(document))`), el bucle dibuja el ítem sin revalidar `y + height <= limit`, y al salir del `foreach` llama a `Above` (`top = 675,89 - reserve = 557,89 pt` en Clase A con subtotales) y `Footer` (`top = 675,89 pt`) **sin abrir una hoja nueva si `y > limit`**. Con un emisor en mayúsculas dentro de los límites de BD (`300 + 500` chars → `StartPage = 474 pt`, `TableHeader = 490 pt`) y un ítem de 200 chars (`height = 82 pt`), el ítem termina en **`y = 572 pt > 557,89 pt`**, **pisando encima de los subtotales de IVA y la leyenda RG 5003**.
  3. **Cobertura del test (`ArcaFiscalPdfRendererTests.cs:61-79`):** el test nuevo solo llama al helper estático `IssuerLines(...)` y cuenta páginas (`Pages == 1`); no verifica coordenadas `y` respecto de `Above`/`Footer` ni prueba combinación de emisor largo + receptor largo + salto de página.
- **Condición de reproducción:** Renderizar una Factura A con `IssuerName` de 250–300 chars en mayúsculas, `IssuerAddress` de 400–500 chars, `ReceiverName`/`ReceiverAddress` de 200 chars con período de servicio, varias alícuotas + leyenda RG 5003 e ítems de 200 chars.
- **Resultado esperado:** Ninguna hoja queda con `TableHeader` vacío sin filas, y ningún renglón de tabla invade jamás la coordenada `top` de `Above` ni `Footer` (si en una hoja el encabezado ya consumió gran parte del alto, garantizar un mínimo de espacio de tabla en Hoja 2+ —p. ej. encabezado compacto en hojas de continuación o salto previo antes de `Above`/`Footer`— y dibujar `TableHeader` de Hoja 1 recién cuando el primer ítem va a dibujarse en ella).
- **Impacto:** PDFs fiscales ilegibles con texto superpuesto sobre importes de IVA/totales o páginas con tablas vacías en emisores con razón social/domicilio extensos (fideicomisos, UT, cooperativas con domicilios rurales/industriales largos).
- **Corrección mínima sugerida:** (1) No dibujar `TableHeader` en Hoja 1 si el primer ítem no entra en Hoja 1; (2) si al terminar los ítems `y > Height - Margin - FooterHeight - reserve`, abrir hoja para `Above` + `Footer` (y en Hoja 2+, limitar o compactar la repetición o asegurar que `StartPage + TableHeader + maxRowHeight` nunca supere `Height - Margin - FooterHeight`, reservando `reserve` solo en la hoja donde se dibuja `Above`!). *Nota: reservar `reserve` solo para `Above` al final en vez de restarlo en hojas intermedias libera además hasta `118 pt` por hoja intermedia.*
- **Prueba de aceptación:** Test sin Docker en `ArcaFiscalPdfRendererTests` con emisor de 300/500 chars + receptor de 200/200 chars + Factura A multi-alícuota verificando ausencia de `TableHeader` sin filas y `finalTableY <= aboveTop`.
- **¿Bloquea el cierre?** **Bloquea dar `V2` por cerrada** (no bloquea `H01`, sí debe estar corregido antes de cerrar la verificación de PDF en `04`).

---

#### `R1-04` (nuevo en `V2` / `AUD-06`) — Desborde horizontal en `Receiver` para condición IVA `16` (+51,90 pt sobre columna derecha) y en `StartPage` para `GrossIncomeNumber` de 30 caracteres
- **Severidad:** **Baja**
- **Tarea:** `V2 · Emisor entero en el PDF` (`AB-424`)
- **Archivo y línea:**
  - [`ArcaFiscalPdfRenderer.cs#L214,L232`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/Pdf/ArcaFiscalPdfRenderer.cs#L214)
  - [`ArcaFiscalDocumentPolicy.cs#L31`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Services/Invoicing/ArcaFiscalDocumentPolicy.cs#L31)
- **Hecho observado:** Medido con las métricas exactas de `PublicSans-Regular.ttf` (`9 pt`):
  1. En `Receiver` (`L232`), `Text(body, $"Condición frente al IVA: {document.ReceiverVatCondition}", Margin + 8, y + 2 * ReceiverRow)` se dibuja sin `Wrap` en `X = 44 pt`, mientras la columna derecha arranca en `X = middle + 4 = 301,64 pt` (ancho disponible: `257,64 pt`). Con `VatConditionId = 16` (`"Monotributo Trabajador Independiente Promovido"`), la cadena mide **`309,54 pt`** (`X = 44 .. 353,54 pt`), **pisando `51,90 pt` encima del segundo renglón del nombre/domicilio del receptor**.
  2. En `StartPage` (`L214`), `$"Ingresos brutos: {grossIncome}"` se dibuja sin `Wrap` en `X = middle + 34 = 331,64 pt` (ancho hasta `Right = 559,28 pt`: `227,64 pt`). Con 30 dígitos (`MaxLength = 30` en `SetArcaVoucherDataRequestValidator`), mide **`232,06 pt`** (desborda `4,42 pt` fuera del recuadro; con 30 mayúsculas, desborda `> 25 pt`).
- **Condición de reproducción:** Emitir Factura A o C a un receptor con condición `16` y domicilio, o configurar un número de Ingresos Brutos de 28–30 caracteres alfanuméricos.
- **Resultado esperado:** Ambos campos envuelven con `Wrap` dentro del ancho de su respectiva columna ajustando `rows` / `height` cuando ocupan 2 líneas.
- **Impacto:** Colisión visual de texto en PDF fiscal para receptores condición `16` o textos largos de IIBB.
- **Corrección mínima sugerida:** Aplicar `Wrap` a la columna izquierda de `Receiver` (`middle - Margin - 12`, tomando `rows = Math.Max(leftRows, rightLines.Count)`) y a `GrossIncomeNumber` en la columna derecha de `StartPage` (`Right - x - 8`).
- **Prueba de aceptación:** Caso en `ArcaFiscalPdfRendererTests` con receptor condición `16` e `GrossIncomeNumber` de 30 mayúsculas verificando que ningún segmento supere el ancho de su columna.
- **¿Bloquea el cierre?** No bloquea `H01`; incluir en el ajuste de `V2` antes de cerrar `04`.

---

#### `R1-05` — En `Testing`, `SetupZones.tsx` instruye usar pantallas de Producción («Administración de certificados digitales» y «Administrador de relaciones») y enlaza a una URL interna de WSASS que falla sin SSO de Clave Fiscal
- **Severidad:** **Media**
- **Tarea:** Check previo de `2026-12-18-arca-entregas.md:39` y `02 / 03 / 05` (`H01` y `H04`)
- **Archivo y línea:**
  - [`SetupZones.tsx#L73-L75,L125-L131`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/connection/SetupZones.tsx#L73-L75)
  - [`model.ts#L83-L86`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/connection/model.ts#L83-L86)
  - [`arca.json#L58-L62,L114`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/locales/es/arca.json#L58-L62)
- **Hecho observado:** Al ejecutar el control pendiente de `arca-entregas.md:39` sobre `SetupZones.tsx`, se comprobaron tres defectos concretos en el recorrido de `Testing`:
  1. En **Certificado propio + Homologación (`H01`)**, `SetupZones.tsx:74` evalúa `environment === "Testing" && delegation`, por lo que el botón dice **«Abrir ARCA»** en vez de referir a WSASS, el paso 1 (`L126`, `certificate.stepAlias`) ordena entrar en **«Administración de certificados digitales»** (exclusivo de Producción) y el paso 3 (`L130`, `certificate.stepAuthorize`) ordena entrar en **«Administrador de relaciones»** con los nombres traducidos en vez de **WSASS → «Crear autorización a servicio»** con los códigos `ws_sr_constancia_inscripcion` y `wsfe`.
  2. En **Delegación guiada + Homologación (`H04`)**, `SetupZones.tsx:129` (`delegation.authorize`) ordena a la plataforma ir a **«Administrador de Relaciones de Clave Fiscal»** para autorizar `Constancia de inscripción`, cuando en Homologación esa autorización también se crea en **WSASS** (`2026-12-18-arca-homologacion.md:76`).
  3. `arcaPortal.Testing` en `model.ts:85` apunta a `https://wsass-homo.afip.gob.ar/wsass/portal/main.aspx`: abrir esa URL directo en una pestaña nueva sin pasar por el login SSO de Clave Fiscal (`auth.afip.gob.ar`) falla por ausencia de token de sesión.
- **Condición de reproducción:** Seleccionar `Ambiente = Homologación` en `/configuracion/arca` (tanto en modo `Certificado de la empresa` como en `Delegación`).
- **Resultado esperado:** En `Testing`, los pasos de la zona 3 deben nombrar explícitamente las opciones reales de **WSASS** (*«Nuevo certificado»* y *«Crear autorización a servicio»* con el código WSN y CUIT representada) y el enlace debe llevar al ingreso con Clave Fiscal indicando abrir el servicio **WSASS** desde *Mis Servicios*.
- **Impacto:** Induce directamente al operador o al titular a cargar el CSR o buscar autorizaciones en los servicios de **Producción** durante `H01` y `H04` (contradiciendo la guía `2026-12-18-arca-homologacion.md:38-50`).
- **Corrección mínima sugerida:** Agregar las variantes `Testing` de los pasos de `SetupZones.tsx:125-131` en `es/arca.json` y `en/arca.json` y apuntar el acceso al login oficial de Clave Fiscal indicando abrir **WSASS**.
- **Prueba de aceptación:** Test en `ArcaSettingsPage.test.tsx` + escena visual de `Testing` verificando que no aparezcan «Administración de certificados digitales» ni «Administrador de relaciones» cuando `environment === "Testing"`.
- **¿Bloquea el cierre?** No bloquea si el titular sigue estrictamente `2026-12-18-arca-homologacion.md`, pero **debe abrirse y corregirse tal como prevé `2026-12-18-arca-entregas.md:39`**.

---

### B. Riesgos y omisiones de diseño en el Plan corregido (`V3`, `V4`, `V5` y filas `03, 05, 15, 19, 21, 28, 29`)

#### `R1-06` — Seis huecos de diseño en `V3` (sello del pedido con vencimiento) que romperían aprobaciones diferidas (`NV-07`), envíos cerca de medianoche o re-preguntas en la app
- **Severidad:** **Alta** (auditoría preventiva de diseño pedida en punto 2 del encargo)
- **Tarea:** `V3 · Confirmación atada a lo mostrado` (`AUD-16`, `NV-04`, `NV-05`, `NV-06`, `NV-07`) y `04 / 15 / 28`
- **Archivo y línea:**
  - [`2026-12-18-arca-entregas.md#L28`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/plans/2026-12-18-arca-entregas.md#L28)
  - [`IStructuredRecordIssuer.cs#L38-L42`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Interfaces/Channels/IStructuredRecordIssuer.cs#L38-L42)
  - [`FormIssueActionService.cs#L30-L37`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueActionService.cs#L30-L37)
  - [`FormIssueDecisionRecorder.cs#L32`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueDecisionRecorder.cs#L32)
  - [`FormIssueEntryPolicy.cs#L42`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormIssueEntryPolicy.cs#L42)
  - [`FormApprovalService.cs#L76-L78`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/BusinessForms/Services/FormApprovalService.cs#L76-L78)
- **Hecho observado:** El enunciado de `V3` (*«devuelve un sello del pedido armado (conexión, clase, receptor, fecha e importes) con vencimiento. El encolado exige el sello: si cambió o venció, vuelve a preguntar en la app y en WhatsApp»*) es la dirección correcta, pero al contrastarlo con el flujo real de `BusinessForms → RabbitMQ → Arca` tiene **seis trampas arquitectónicas** que el diseño debe resolver explícitamente antes de programar:
  1. **Reloj de vencimiento (`ConfirmedAtUtc` vs reloj del worker asíncrono):** En la Web (`FormEntryService.SubmitAsync`) y en WhatsApp (`FormIssueDecisionRecorder.DecideAsync`), la persona confirma en una transacción HTTP, y `issuer.EnqueueAsync` corre **después, de forma asíncrona**, en el worker de acciones de `BusinessForms`. Si `EnqueueAsync` compara `ExpiresAtUtc` contra `timeProvider.GetUtcNow()` del worker en lugar de **`ConfirmedAtUtc` (el instante persistido en que la persona pulsó «Emitir»)**, cualquier demora de RabbitMQ invalidará confirmaciones legítimas hechas a tiempo.
  2. **Fecha vacía al cruzar medianoche:** Si el formulario tiene «Fecha» vacía, `PreviewAsync` a las `23:59:50` calcula `Date = 20/12` y firma el sello con `20/12`. Si la persona confirma a las `23:59:55` (`ConfirmedAtUtc <= ExpiresAtUtc`) y el worker ejecuta `EnqueueAsync` a las `00:00:03` (`21/12`), `ArcaStructuredRecordIssuer.EnqueueAsync:51` hoy vuelve a llamar `Today()` (`21/12`), lo que haría fallar el sello innecesariamente. **La fecha efectiva previsualizada (`20/12`) debe viajar fijada con la confirmación** (y `ExpiresAtUtc` debe toparse como máximo al cierre del día fiscal `23:59:59 -03:00` o `N` minutos, lo que ocurra antes, para que un clic real al día siguiente sí exija nueva vista previa).
  3. **Receptor de *«Otro: escribir la CUIT»* (`ArcaStructuredRecordIssuer.cs:39,61-73`):** Como demostramos en §1.3, `EnqueueAsync` vuelve a consultar `parties.FindAsync(taxId)`. El sello debe cubrir **`(ConnectionId, Environment, IssuerCuit, IssuerTaxStatus, PointOfSale, VoucherClass, VoucherType, ReceiverDocType, ReceiverDocNumber, ReceiverVatConditionId, ReceiverLegalName, EffectiveIssueOn, ServiceFrom, ServiceTo, PaymentDueOn, PricesIncludeVat, CurrencyId, CurrencyRate, Amounts, Total)`** para detectar cualquier cambio de padrón del tercero entre la vista previa y el encolado.
  4. **Cómo «vuelve a preguntar en la app» cuando `RecordEnteredInApp == true`:** Cuando el usuario pulsa «Emitir factura» en `IssueConfirmDialog`, `SubmitFormEntry` **ya guardó la respuesta `FAC-000xxx`** y cerró el editor. Hoy `FormIssueActionService.cs:32` tiene `if (!work.RecordEnteredInApp ...)` y jamás pasa a `AskAsync` (`AwaitingConfirmation`) para cargas hechas en la app. Para que «vuelva a preguntar en la app» si el sello falló o cambió al encolar, `EnqueueAsync` debe devolver un estado/motivo explícito (ej. `SealMismatch` / `ConfirmationRequired`) que haga que `FormIssueActionService` transicione el run a `AwaitingConfirmation` con la nueva `StructuredIssuePreview` **también cuando `RecordEnteredInApp == true`**, habilitando la tarjeta de confirmación ya existente en el detalle de la respuesta (`ConfirmFormIssue`), y contemplando también `CorrectFormEntryRequest` (`FormEntryService.cs:123`).
  5. **Choque directo con la regla «Cuando se aprueba» (`NV-07`):**
     - Hoy `FormIssueEntryPolicy.cs:42` activa `issuePreview` en la carga aunque la acción `IssueDocument` esté solo en `WhenApproved` (mostrando al autor un preview efímero días antes de aprobar).
     - Al aprobar días después (`FormApprovalService.cs:51-80`), el sello del autor ya estará vencido; y si el run cae en `AwaitingConfirmation`, **`FormIssueDecisionRecorder.cs:32` (`if (record.ActorUserId != actor)`) rechaza con `403 Forbidden` al aprobador** (¡y si la carga vino de WhatsApp, le manda «¿La emito?» al empleado que cargó después de que su jefe aprobó!).
     - **Solución limpia para `V3` + `NV-07`:** `FormIssueEntryPolicy` debe activar `issuePreview` en la carga **solo si alguna regla `WhenSubmitted` emite**; cuando la emisión está en `WhenApproved`, la vista previa con sello debe mostrarse **al aprobador al pulsar «Aprobar»** (pasando el sello en `DecideFormApprovalRequest`), y si al encolar el sello venció/cambió, permitir confirmar en el detalle de la respuesta a quien aprobó o tenga `arca.issue`.
  6. **Frontera modular (`IStructuredRecordIssuer`):** `BusinessForms` no debe conocer `Environment`, `Cuit` ni `PointOfSale` como propiedades tipadas de ARCA: en `StructuredIssuePreview` deben viajar como metadatos neutrales de visualización del emisor (p. ej. `IssuerSummary` / líneas etiquetadas localizadas + `Badge`/tono de ambiente de prueba + `PreviewSeal` opaco + `ExpiresAtUtc`), preservando `ModuleBoundaryTests`.
- **Condición de reproducción:** Revisión de diseño sobre el código vigente de `BusinessForms` y `Arca`.
- **Resultado esperado:** Incorporar estos 6 puntos en el diseño y tablero de `V3` antes de implementarla (y re-auditar `V3` con Antigravity como ya prevé su columna «Depende de»).
- **Impacto:** Evita romper el flujo de aprobaciones de formularios, falsos vencimientos por cola asíncrona y errores `403` al re-confirmar.
- **¿Bloquea el cierre?** No bloquea `H01–H02`; **bloquea iniciar la codificación de `V3`, `15` y `28`**.

---

#### `R1-07` — Tres ajustes necesarios en el diseño de `V4` (punto de venta de prueba en Homologación) y en filas del plan (`03, 05, 15, 19, 21, 28, 29`)
- **Severidad:** **Media**
- **Tarea:** `V4 · Punto de venta en homologación`, `V5` y plan `2026-12-18-arca-entregas.md`
- **Archivo y línea:**
  - [`2026-12-18-arca-entregas.md#L13-L31,L49-L73`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/docs/plans/2026-12-18-arca-entregas.md#L13-L31)
  - [`ArcaInvoicingSetupService.cs#L50-L59,L87-L103`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Application/Modules/Arca/Services/Invoicing/ArcaInvoicingSetupService.cs#L50-L59)
  - [`PointOfSaleZone.tsx#L21-L41,L73-L99`](file:///c:/Users/ezequ/source/repos/ArquitecturaBaseFront/src/features/arca/invoicing/PointOfSaleZone.tsx#L21-L41)
- **Hecho observado:**
  1. **En `V4` (`arca-entregas.md:29`):** Dice *«En Homologación, si ARCA no devuelve puntos, se puede escribir un número de prueba»*. Si `FEParamGetPtosVenta` devuelve puntos pero **todos están dados de baja (`DroppedOn != null`), bloqueados (`Blocked == true`) o son `CAEA` (tras `V5`)**, el usuario queda igualmente bloqueado sin ningún punto seleccionable. La condición debe ser **«en Homologación, cuando no exista ningún punto elegible para CAE en la lista devuelta»** (o permitir punto de ensayo en `Testing` dejando elegir de la lista si hay alguno elegible).
  2. **Defensa bajo lock en `ChooseCoreAsync` (`ArcaInvoicingSetupService.cs:90-102`):** Como `PointsOfSaleWithConnectionAsync` corre fuera de la transacción, cuando se acepte un punto no presente en la lista de ARCA, **`ChooseCoreAsync` debe revalidar `connection.Environment == ArcaEnvironment.Testing` adentro de `LockWithConnectionAsync`**, haciendo estructuralmente imposible persistir un punto manual en `Production`. Además, `PointOfSaleSection` (`PointOfSaleZone.tsx:73`, botón «Cambiar» en conexión activa) ya recibe `connection` en `ArcaFamilyActiveProps` (`families.ts:15`) pero hoy no lo desestructura: debe pasarlo a `PointOfSaleChoice` y señalizar si el punto guardado es de prueba.
  3. **Revisión de las filas `03, 05, 15, 19, 21, 28, 29` en `2026-12-18-arca-entregas.md`:**
     - **Filas `03`, `05`, `15`, `28` y `29`:** Bien corregidas en sus dependencias (`03` depende de `02 y V1` con contingencia `V4`; `05` exige control negativo autenticado sin `FEDummy`; `15` y `28` dependen de `V3`; `29` bloquea `19, 20 y 21` con `D-01`).
     - **Omisiones menores detectadas en el plan:**
       - **`04` debería depender también de `V2` y de `V5` (parte CAEA):** si en `03` la CUIT trae un punto `CAEA` y otro `CAE`, sin `V5` podría elegirse el `CAEA` y fallar en `04`; y `04` revisa el PDF corregido por `V2`.
       - **Falta una fila para `AUD-35` (*Mis Comprobantes* CSV + *Portal IVA* TXT) y `AUD-37` (Remito RG 5678)** en la tabla del Tercer Tramo de `arca-entregas.md`: `verificacion-auditoria-arca.md:75,85` promete *«fila nueva del tercer tramo»* y *«fila nueva del catálogo»*, pero esa fila todavía no fue agregada en `2026-12-18-arca-entregas.md:58-73` ni en `2026-12-18-arca-catalogo.md`.
       - **Prioridad comercial entre `22` y `17–18`:** `22` (notas parciales, débito, multimoneda local RG 5616, tributos y Factura A con leyenda RG 5762) sigue listada después de Exportación (`17`) y Turismo (`18`), aunque su columna de dependencias (`06–07`) ya permite ejecutarla antes; conviene explicitar que `22` no espera a `17–21`.
       - **Dueño de Comprobantes Recibidos (`AUD-29`):** antes de iniciar `09` (*Original privado*), debe quedar cerrada la decisión de qué módulo es dueño del archivo fiscal de recibidos con retención de 10 años (`Arca` vs `BusinessForms`) para no construir `09` sobre `FormReceivedDocument` (que purga a 90 días) y reescribirlo en `10`.
- **¿Bloquea el cierre?** No bloquea `H01` (salvo aplicar `V4` con las dos guardas indicadas si `FEParamGetPtosVenta` no trae puntos CAE elegibles).

---

## 3. Respuesta a los tres puntos pendientes de R0 (punto 4 del encargo)

### 3.1. Comportamiento real de `FEParamGetPtosVenta` en Homologación (`AUD-01`)
1. **Qué existe y qué no existe en ARCA:** En Clave Fiscal **no existe un servicio interactivo «Administración de Puntos de Venta» separado para Homologación**: el ABM de puntos de venta del portal es exclusivamente de **Producción**, mientras que `WSASS` solo gestiona certificados de prueba y autorizaciones de WSN (`wsfe`, `ws_sr_constancia_inscripcion`, etc.).
2. **Qué devuelve `wswhomo.afip.gov.ar` (`WSFEv1`):**
   - Si la CUIT consultada no tiene puntos de venta pre-replicados en la base de homologación de ARCA, `FEParamGetPtosVenta` responde **`Errors/Err Code = 602` (*«Sin Resultados / No existen datos en nuestros registros»*)**.
   - Nuestro cliente [`ArcaInvoicingClient.cs#L51,L191`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Infrastructure/Modules/Arca/Invoicing/ArcaInvoicingClient.cs#L191) **ya maneja correctamente el `602`** traduciéndolo a `ArcaServiceReply.Ready([])` (lista vacía).
   - A diferencia de Producción (donde `FECAESolicitar` valida con error `10005` que `<PtoVta>` esté dado de alta en `FEParamGetPtosVenta`), **en Homologación (`wswhomo`) `FECAESolicitar`, `FECompUltimoAutorizado` y `FECompConsultar` relajan esa validación y aceptan cualquier número de punto de venta válido (`1..99998`)** emitiendo CAE de prueba.
3. **Conclusión operativa para `H01` y `V4`:** Es altamente probable que una CUIT personal reciba `602 → []` en el paso 5 de `H01`. La advertencia de Claude (*«Nunca crear un punto real para resolverlo»*) es **crítica y exacta**: dar de alta un punto en el portal con Clave Fiscal ensucia el padrón productivo real del contribuyente y ni siquiera impacta en el acto en `wswhomo`. `V4` (con las guardas de `R1-07`) es la solución técnica correcta.

### 3.2. Emisor real (`Issuer CN`) de un certificado emitido por WSASS (`AUD-02`)
- **Evidencia oficial documentada:** Los certificados X.509 emitidos por la Autoridad Certificante de Homologación a través de **WSASS** llevan como Common Name del emisor **`CN=Computadores Test`** (mientras que los emitidos por *Administración de Certificados Digitales* en Producción llevan **`CN=Computadores`**).
- **Contraste con el código:** `ArcaCredentialService.cs:46` extrae `certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: true)` (que en .NET devuelve exactamente el atributo `CN` del `Issuer`) y lo compara con `Arca:Testing:IssuerCommonName`, configurado en [`appsettings.json#L80`](file:///c:/Users/ezequ/source/repos/ArquitecturaBase/src/ArquitecturaBase.Api/appsettings.json#L80) como **`"Computadores Test"`**.
- **Conclusión:** La configuración actual coincide con la CA histórica y vigente de WSASS; solo resta confirmar en el paso 5 de `H01` que ARCA no haya rotado el `CN` de su sub-CA de pruebas en una emisión nueva.

### 3.3. Prueba mínima autenticada y trampas de caché para el control negativo de `H04` (`AUD-14`)
- **Por qué `FEDummy` no sirve:** `ArcaInvoicingServiceDefinition.CheckAsync` llama a `FEDummy`, que no envía `<Auth><Token><Sign><Cuit>`. Si algún día el XML del token WSAA fuera opaco (`ArcaTicketToken.ReadRelations == null`), `Represents()` (`ArcaAccessTicketProvider.cs:97-103`) devuelve `true` y la prueba de conexión daría falso verde.
- **Cuál es la prueba mínima autenticada disponible hoy sin escribir código nuevo:**
  - Desde la UI o API de la aplicación: **`GET /api/arca/invoicing/points-of-sale`** (que ejecuta `access.OpenAsync("wsfe")` exigiendo `required = CompanyCuit` en `Represents()` y luego invoca `FEParamGetPtosVenta` enviando `<Auth><Token><Sign><Cuit>{CompanyCuit}</Cuit></Auth>`, donde WSFEv1 rechaza con `600`/`601` → `Arca.Connection.ServiceNotAuthorized` si el TA no autoriza a representar a `CompanyCuit`). Alternativamente, desde el adaptador: `FECompUltimoAutorizado` o `FEParamGetTiposConcepto`.
- **Dos trampas críticas de protocolo/caché que deben respetarse al ejecutar el paso 7.5 de `2026-12-18-arca-homologacion.md` (`H04`):**
  1. **Orden obligatorio (primero el control negativo, después el alta de la autorización en WSASS):** Si el operador ejecuta primero el paso positivo (`7.4`) y luego borra/revoca la autorización en WSASS para probar el negativo (`7.5`) en la misma instalación:
     - `ArcaPointsOfSaleCache` (`ArcaPointsOfSaleCache.cs:14`) devuelve **`200 OK` desde Redis durante 3 minutos** sin siquiera llamar a WSFEv1; y
     - el Ticket de Acceso (TA) ya guardado en PostgreSQL (`ArcaAccessTickets`, vigencia **12 horas**) y en Redis (`ArcaAccessTicketCache`, **30 min**) sigue conteniendo `<relation key="{CompanyCuit}"/>` firmado por WSAA, por lo que tanto `Represents()` como WSFEv1 seguirán aceptándolo hasta por **12 horas** aunque se haya revocado en WSASS.
     - **Por lo tanto, en `2026-12-18-arca-homologacion.md:77-78` el control negativo (`paso 5`) debe ejecutarse ANTES de crear la autorización de `wsfe` para la CUIT de la empresa (`paso 3`), o bien contra una tercera CUIT nunca autorizada en un reemplazo de conexión.**
  2. **Ventana de 10 minutos de WSAA en Homologación tras el control negativo:** Si el alias ya tiene `wsfe` autorizado para el propio firmante (pero aún **no** para la empresa representada) y se corre el control negativo primero:
     - WSAA emite un TA válido (con solo la CUIT del firmante), `ArcaAccessTicketProvider.cs:72` lo persiste y `L79` devuelve `Arca.Connection.ServiceNotDelegated` (diferenciándolo limpiamente de `ServiceNotAuthorized` cuando el alias no tiene `wsfe` para nadie).
     - Al crear acto seguido la autorización para la empresa en WSASS y reintentar de inmediato, `ArcaAccessTicketProvider.cs:50-52` detecta que el TA guardado no incluye a la empresa (`stale`) y pide uno nuevo a WSAA (`L69`), pero **WSAA Homologación rechaza otro `LoginCms` durante 10 minutos (`coe.alreadyAuthenticated`, `TicketRetryWindow = 10 min`)**, devolviendo `Arca.Connection.ServiceBlocked` con la hora exacta de desbloqueo. Esto no es un bug: la guía debe avisar que entre el control negativo y el positivo en Homologación hay que aguardar esos 10 minutos. *(Nota: si el token fuera opaco y `ReadRelations` devolviera `null`, `Represents()` daría `true`, WSFEv1 rechazaría con `600/601` y ese TA sin relación quedaría cacheado 12 h sin activar `stale`!).*

---

## 4. Seguimiento consolidado de hallazgos previos, pruebas, decisiones y próximo paso

### 4.1. Tabla de estado de hallazgos previos (`AUD-01..38` y `NV-01..07`)

| ID(s) | Estado tras `ARCA-R1` | Observación del auditor |
|---|---|---|
| **`NV-01`** (`V1`) | **Parcialmente verificado — Reabierto por `R1-01` y `R1-02`** | Frena `VatConditionErrors.Count > 0` en backend, pero el front no muestra qué falta (`R1-01`) y `NotRegistered` sin errores de grupo / `<errorConstancia>` sigue pasando a `Active` (`R1-02`). |
| **`AUD-06`** (`V2`) | **Parcialmente verificado — Reabierto por `R1-03` y `R1-04`** | Resuelto el truncamiento con `…` del emisor; confirmado el descarte de `document.Cancels`; quedan los bugs de paginación/colisión con emisor largo (`R1-03`) y desborde de condición `16` / IIBB (`R1-04`). |
| **`AUD-02` (host), `AUD-05` (`CanMisMonExt` en PES), `AUD-06` (`Cancels`), `AUD-23` (audio en Inicio), `AUD-26` (>10 págs.)** | **Descartados (partes específicas)** | Confirmados con código y manuales oficiales a favor de la verificación de Claude. El resto de `AUD-02`, `AUD-05`, `AUD-23` y `AUD-26` sigue pendiente en sus tareas respectivas. |
| **`AUD-01`, `AUD-02` (CN real), `NV-03`** | **Pendientes de evidencia en `H01` (`Tarea 03`)** | Análisis técnico cerrado en §3.1 y §3.2; se confirman al subir el `.crt` y consultar padrón/puntos en `03`. |
| **`AUD-16`, `NV-04`, `NV-05`, `NV-06`, `NV-07`** | **Pendientes en `V3` (con ajustes obligatorios `R1-06`)** | Vulnerabilidad confirmada (incluido re-lookup de *«Otro: escribir la CUIT»*). Diseño de `V3` debe incorporar los 6 puntos de `R1-06`. |
| **`AUD-10`, `AUD-15`, `AUD-33`** | **Pendientes en `V5` (y `22/24` para conciliación)** | Confirmados. Agregar `V5` (bloqueo de puntos `CAEA`) antes de `04` y mostrar/bloquear `CAEA`. |
| **`AUD-14`** | **Pendiente en `05 (H04)` y `D-03`** | Invertir orden en `arca-homologacion.md` §7 (`paso 5` negativo antes de `paso 3` autorización en WSASS) y contemplar espera de 10 min de WSAA. |
| **`AUD-03`, `NV-02`** | **Pendientes en `06`** | Confirmados en `ArcaCompanyDataPolicy.cs` y RG 1415 (domicilio comercial vs fiscal). |
| **`AUD-18`, `AUD-19`** | **Pendientes antes de piloto multi-host (`28`)** | En `AUD-18`, renovar `LeaseUntilUtc` antes de `FECAESolicitar` y chequear `bool` de `CompleteAsync` antes de `LogAnswered` no debe quedar opcional si corre más de 1 réplica. |
| **`AUD-04`, `AUD-05`, `AUD-07`, `AUD-08`, `AUD-09`, `AUD-11`, `AUD-12`, `AUD-13`, `AUD-17`, `AUD-20..29`, `AUD-30..32`, `AUD-34..38`** | **Pendientes en Tramos 2 y 3 (`07`, `09–29`)** | Mapeados a tareas; falta agregar filas explícitas en `arca-entregas.md` para `AUD-35` (*Mis Comprobantes* / *Portal IVA*) y `AUD-37` (*Remito RG 5678*) y decidir módulo dueño de `AUD-29` antes de `09`. |

### 4.2. Pruebas ejecutadas y no ejecutadas (límites de la evidencia)

- **Ejecutadas en esta auditoría:** inspección estática integral del código C# y TypeScript en los commits auditados, trazado transaccional paso a paso de estados/locks/cachés, cálculo geométrico exacto en puntos PostScript (`pt`) midiendo las tablas `head`/`hmtx` (`upem = 2000`) de los binarios embebidos `PublicSans-Regular.ttf` y `PublicSans-Bold.ttf`, verificación de diffs de Git y contraste documental con fuentes oficiales de ARCA, SENASA y RG 1415/5616/5762.
- **No ejecutadas (y motivo):**
  1. **No se ejecutaron `dotnet build`, `dotnet test` ni `vitest`/`playwright` en el checkout compartido:** el mandato exige modo **solo lectura** sin interferir con otras sesiones activas que estaban compilando y commiteando en paralelo sobre el mismo árbol (`afbf08818 → 941d920ad`), y las clases `ArcaRegistryServiceDefinitionTests` y `ArcaFiscalPdfRendererTests` residen en `ArquitecturaBase.Api.IntegrationTests` (proyecto que requiere compilar toda la solución y contenedores Docker).
  2. **No se ejecutaron llamadas contra ARCA Homologación, WSASS ni laboratorio vivo:** prohibido expresamente por las reglas del rol auditor.

### 4.3. Dudas y decisiones que requieren al titular

Ninguna de las decisiones estratégicas (`D-01` a `D-09`) frena iniciar `01–03 (H01)` una vez cerrados los ajustes chicos de `V1` y `SetupZones.tsx`, pero el titular debe tener presentes dos puntos inmediatos y tres decisiones tempranas:
1. **Para `H01` (`Tarea 02–03`, inmediato):** ¿La CUIT personal con la que va a entrar a WSASS está actualmente inscripta en **Monotributo** o en **IVA Responsable Inscripto**? (Si es una CUIT personal no inscripta en ninguno de los dos, el padrón devolverá `NotRegistered` y solo podrá probar conexión/padrón hasta usar una CUIT con perfil fiscal o delegación en `H04`).
2. **Limpieza local (`AUD-38`):** autorizar si desea eliminar el archivo vacío sin seguimiento `d.results)` de la raíz de `ArquitecturaBase`.
3. **Decisiones de arquitectura para destrabar los siguientes tramos en paralelo con `Tarea 07`:**
   - **`D-01` (bloquea `Tarea 29` → `19, 20, 21`):** confirmar que las familias sectoriales de ARCA vivan en `Modules/Arca/<Familia>` apagadas por defecto (`Enabled = false`), sin nombres de clientes.
   - **`D-02` (bloquea multi-ambiente / grupos con varias CUITs):** definir si se mantiene `Scope = 1` (una sola conexión/ambiente por instalación) o se evoluciona a perfiles `(IssuerCuit, Environment)`.
   - **`D-05` y `D-07`:** definir tope/política de confirmación fiscal por WhatsApp y si *Mis Comprobantes CSV / Portal IVA TXT* entran en el alcance prioritario.

### 4.4. Próximo paso concreto para Claude

1. **Cerrar los ajustes cortos de `V1`, `SetupZones` y `V2` (todos tamaño `S`):**
   - En `V1`: mostrar el motivo de `check.failureCode` en `ServiceRows.tsx` (`R1-01`) y contemplar `<errorConstancia>` / emisor `NotRegistered` cuando Facturación está elegida (`R1-02`).
   - En `SetupZones.tsx` / `model.ts`: corregir los textos y enlace de `Testing` para que guíen a **WSASS** y no a pantallas de Producción (`R1-05`).
   - En `V2` (puede ir en paralelo antes de `04`): evitar `TableHeader` huérfano en Hoja 1, saltar de página si `y > limit` antes de `Above`/`Footer`, no restar `reserve` en hojas intermedias y envolver con `Wrap` la columna izquierda de `Receiver` e `Ingresos brutos` (`R1-03`, `R1-04`).
2. **Ajustar dos líneas operativas en `docs/plans/2026-12-18-arca-homologacion.md` y `2026-12-18-arca-entregas.md`:**
   - En `arca-homologacion.md` §7 (`H04`), poner el **control negativo autenticado (`paso 5`) ANTES de autorizar `wsfe` para la empresa en WSASS (`paso 3`)** y advertir la ventana de 10 minutos de WSAA (`§3.3`).
   - En `arca-entregas.md`, agregar las filas prometidas para `AUD-35` y `AUD-37` y hacer depender `04` de `V2` y `V5` (filtro `CAEA`).
3. **Al diseñar el tablero y contrato de `V3` (y `V4` si `H01` trae `0` puntos CAE elegibles):** incorporar los 6 puntos de `R1-06` (especialmente `ConfirmedAtUtc`, fecha vacía fijada, datos de padrón de *«Otro: escribir la CUIT»* en el sello y separación de `WhenApproved` / `NV-07`) y los 2 puntos de `R1-07`, enviando ese corte a `ARCA-R2`.
