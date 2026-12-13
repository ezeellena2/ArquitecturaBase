# C1, prellenado con ítems: diseño de referencia

Baja a carpetas, archivos, tipos y pruebas la decisión de que un audio, un texto o una foto precarguen también los ítems del
bloque de renglones de un formulario. Sale de [C1, varios ítems de un solo mensaje](../plans/2026-11-19-procesos-cargados-a-mano.md#c1-varios-ítems-de-un-solo-mensaje)
(arquitectura, resolvedor, contrato, canales, pruebas, etapas y decisiones C1-A1 a C1-A10) y del
[ADR 0037](../decisions/0037-respuesta-propuesta-una-forma-un-validador.md), aceptado. **Sin programar**; se sigue en AB-152.

No decide nada nuevo: ordena lo decidido por etapa, con las rutas reales. Donde el plan y el código no coinciden, lo dice en
[dudas abiertas](#dudas-abiertas). Los ejemplos son genéricos: un remito con artículos y un parte con viajes.

## Convenciones de este diseño

- **Rutas.** Desde la raíz de cada repo: `src/`, `tests/` y `harnesses/` del backend; `ArquitecturaBaseFront/src/` del front.
  Cada archivo lleva **nuevo** o **cambia**; uno que se borra lo dice.
- **Dónde va lo nuevo de Formularios.** Dos carpetas bajo `Services`:
  - `Services/AnswerTypes/`: un manejador por tipo de pregunta y su índice.
  - `Services/AnswerProposals/`: la regla de qué se propone, los pasos de la secuencia y el resolvedor.

  Lo permiten la tabla de la raíz (`Application/Services/<Área>/`) y el precedente de Arca (`Services/Invoicing`). Las reglas de
  arquitectura comparan el espacio de nombres canónico por prefijo (`ResidesIn`), así que un subespacio no rompe ninguna. Como en
  Arca, las subcarpetas no llevan `AGENTS.md` propio: las indexa la guía de `Services` y su tema de
  `docs/features/formularios-servicios.md`.
- **Las pruebas unitarias de Formularios siguen planas** (`tests/ArquitecturaBase.Application.UnitTests/Modules/BusinessForms/`),
  como pide su guía, aunque el código esté en subcarpetas.
- **Nombres.** Identificadores en inglés y prefijo `Form`, como el resto del módulo:
  - los manejadores implementan `IFormAnswerType` y se llaman `Form<Tipo>AnswerType`: el sufijo es el del puerto, como
    `*CapabilitySource` con `IAssistantCapabilitySource`;
  - el índice es `FormAnswerTypeIndex` (precedente: `FormCatalogFieldSourceIndex`);
  - la regla y los pasos son `*Policy`;
  - el resolvedor implementa `IFormOptionResolver`, el nombre que fija el plan.
- **Las dos interfaces son internas y viven con su implementación.** `Interfaces/Services` es para contratos de casos de uso
  que consumen la Api y los workers, y `ServiceOutputNamingTests` exigiría salidas `*Response`.
- **Errores.** Los motivos de exclusión y los problemas de una propuesta son `Error` declarados en Domain
  (`FormProposalErrors`, códigos `Forms.Proposal.*`) y traducidos en `Errors.resx` y `Errors.en.resx`, como pide
  `ErrorDeclarationTests`.
- **Registro.** Todo en `BusinessFormsApplicationRegistration`: los manejadores con
  `TryAddEnumerable(ServiceDescriptor.Singleton<IFormAnswerType, …>)`, porque son puros y sin estado; el índice, los pasos y el
  resolvedor con `TryAddScoped`.
- **Cierre de cada etapa.** El build sin advertencias, los unitarios y `ArchitectureTests` enteros, y la integración de lo que
  cambió. En el front, sólo los tests y escenas afectados.

## Versiones e I4: qué se lee y qué se escribe en cada etapa

Lo nuevo se lee en un despliegue y se escribe u ofrece en uno posterior. Un despliegue es **en todas las instalaciones**: Azure
dev y cada cliente. Una etapa que escribe no sale a una instalación que todavía no tiene la que lee.

| Qué | Se lee desde | Se escribe u ofrece desde |
| --- | --- | --- |
| `forms.assistant-candidates@2` (la lectura con el bloque) | 3: esquema, `ParseOutput` y lecturas observadas | 4 la ejecuta sin ofrecer; 7 la ofrece |
| `forms.propose-registration@2` (campo, ítem y valor) | 3 | 4 la ejecuta sin ofrecer; 7 la ofrece |
| `forms.clarify-registration@2` (lee lecturas v2) | 3 | 4 la ejecuta sin ofrecer; 7 la ofrece |
| `forms.documents.propose-entry@2` | 3 | 8 |
| La versión 1 de las cuatro | siempre | queda registrada mientras haya trabajo sellado con ella |
| `Row` opcional en los modelos sellados | 3 | 4 (prellenado de Formularios), 5 (contenido y origen de WhatsApp), 6 (app), 8 (documentos) |
| `StructuredFormQuestion.Proposal` (se propone y su motivo) | 3 | 4 |
| Marcas con ítem y lo oído (`StructuredDocumentFieldMark`) | 3 | 4 (Formularios) y 5 (WhatsApp) |
| Perfil del Flow `flow-static-7.3-r17` | 3: entra a `PrefillRevisions` | 5: pasa a `Revision` y se compila |
| El origen de la captura por campo e ítem | 3: `FormRecordCaptureOriginPolicy` lo valida | 5 (WhatsApp) y 6 (app) |

Cada capacidad pasa a tener su propio número de versión. Lo que hoy compara la exacta (`ParseOutput`, `ExecuteAsync`,
`FormAssistantPrefillPolicy`, `FormAssistantObservationPolicy`, `FormAssistantClarificationPolicy`,
`FormMissingRequestAssistantCodec` y, en WhatsApp, la aceptación, la sugerencia al operador, «Probar» y los `Handles` de
documentos) pasa en la etapa 3 a reconocer las versiones registradas.

## Etapa 1: la base, sin cambiar lo que hace

**Objetivo:** los manejadores por tipo y la regla de qué se propone reemplazan a `FormScalarPrefillPolicy` y a las listas
repetidas de Formularios; las pruebas de oro confirman que nada cambió.

**Primero el oro.** Las pruebas de oro van en el primer commit, en verde contra el código de hoy, antes de tocar nada.

```text
src/ArquitecturaBase.Domain/Modules/BusinessForms/
  FormProposalErrors.cs                    nuevo · por qué no se propone: Forms.Proposal.TypeNotProposable, InBlock,
                                           ChoosesFirst, Conditional, Calculated y TextWithoutLimit

src/ArquitecturaBase.Application/Resources/
  Errors.resx, Errors.en.resx              cambia · los textos de Forms.Proposal.*

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Services/AnswerTypes/
    IFormAnswerType.cs                     nuevo · internal interface IFormAnswerType: QuestionType (FormQuestionType), Type
                                           (el texto canónico), Normalize(question, value, offers) → Result<string>,
                                           Display(question, canonical, offers, culture, originalCulture) → string y
                                           NotProposable(question) → Error? (null si la IA lo puede proponer)
    FormAnswerTypeIndex.cs                 nuevo · FormAnswerTypeIndex(IEnumerable<IFormAnswerType>): For(string type),
                                           For(FormQuestionType) y Question(CanonicalFormField) → StructuredFormQuestion, la
                                           proyección que hoy repiten varias políticas; un tipo sin manejador es un bug
    FormTextAnswerType.cs                  nuevo · abstract: la base de los dos textos (tope de la pregunta, StorableText)
    FormShortTextAnswerType.cs             nuevo · ShortText
    FormLongTextAnswerType.cs              nuevo · LongText
    FormDecimalAnswerType.cs               nuevo · Number; static Canonical(string), el CanonicalDecimal de hoy
    FormDateAnswerType.cs                  nuevo · Date, yyyy-MM-dd
    FormBooleanAnswerType.cs               nuevo · Boolean, true o false
    FormChoiceAnswerType.cs                nuevo · Choice: id en formato D, de la oferta o de las opciones propias
    FormMultiChoiceAnswerType.cs           nuevo · MultiChoice: no se propone (TypeNotProposable) hasta la etapa 9
    FormLocationAnswerType.cs              nuevo · Location: no se propone hasta la etapa 9
    FormFileAnswerType.cs                  nuevo · abstract: la base de foto y documento; no se proponen
    FormPhotoAnswerType.cs                 nuevo · Photo
    FormDocumentFileAnswerType.cs          nuevo · Document (el nombre evita confundirlo con FormDocument*, la lectura)
    FormGroupAnswerType.cs                 nuevo · Group: el bloque no es un valor; sus ítems se proponen por sus preguntas
  Services/AnswerProposals/
    FormProposalScope.cs                   nuevo · record FormProposalScope(bool Items); Scalars, el único de esta etapa
    FormProposabilityPolicy.cs             nuevo · la Specification: reglas chicas en orden fijo (tipo, bloque, «elegir
                                           primero», condición, cálculo); Exclusion(field, scope) → Error? y
                                           Proposable(schema, scope) → las preguntas que se pueden proponer
  Services/
    FormScalarPrefillPolicy.cs             se borra · su switch pasa a los manejadores
    FormAssistantCandidatePolicy.cs        cambia · Project pasa a instancia y filtra con FormProposabilityPolicy
    FormAssistantObservationPolicy.cs      cambia · Normalize recibe el índice y normaliza con el manejador
    FormAssistantPrefillPolicy.cs          cambia · normaliza y muestra con el manejador (sale el if de "choice")
    FormRecordCaptureOriginPolicy.cs       cambia · normaliza con el manejador; Project pasa al índice
    FormRecordAnswerPolicy.cs              cambia · sólo CanonicalDecimal → FormDecimalAnswerType.Canonical
    FormCatalogValuePolicy.cs              cambia · ídem
    FormDocumentFormPolicy.cs              cambia · ReadQuestions filtra con FormProposabilityPolicy
    FormDocumentCapabilityCodec.cs         cambia · normaliza con el índice; su enum del esquema queda escrito a mano
    FormDocumentProposalPolicy.cs          cambia · normaliza con el manejador
    FormReceivedDocumentCapturePolicy.cs   cambia · ídem
    FormSuggestionPolicy.cs                cambia · IsScalar y CanMap salen de FormProposabilityPolicy
    FormSuggestionCandidatePolicy.cs       cambia · ídem
    FormSuggestionMappingPolicy.cs         cambia · normaliza con el índice, que recibe como parámetro
    FormSuggestionRuntimePolicy.cs         cambia · normaliza con el manejador
    AGENTS.md                              cambia · las dos carpetas nuevas en «Temas»
  Channels/BusinessFormAssistantCapabilitySource.cs
                                           cambia · recibe el índice para la observación
  BusinessFormsApplicationRegistration.cs  cambia · registra los once manejadores, el índice y la regla
```

Los esquemas para el modelo (`FormAssistantCapabilityCodec.ScalarTypes`, `FormDocumentCapabilityCodec.QuestionTypes` y el de
sugerencias) **no cambian**: son contrato versionado, escrito a mano (punto 7 del ADR). Quedan como excepciones con motivo de
la prueba de listas.

**Cómo quedó (2026-12-13),** donde se aparta del árbol de arriba:

- `FormAnswerTypeIndex` es estático, no inyectado: los manejadores son puros y las políticas estáticas los usan, así que no
  se registra nada en `BusinessFormsApplicationRegistration`.
- No hay `FormProposalScope`: en la etapa 1 había un solo alcance. Lo suma la etapa que necesite el segundo.
- Un tipo desconocido no es un bug que lanza: `Normalize` da `InvalidResponse`, como antes.

**Pruebas nuevas.**

- Unitarias, en `tests/ArquitecturaBase.Application.UnitTests/Modules/BusinessForms/`:
  - `FormAnswerTypeTests`: cada manejador normaliza, muestra y dice si se propone; absorbe los casos de
    `FormScalarPrefillPolicyTests`, que se borra;
  - `FormAnswerTypeIndexTests`: un manejador por tipo y un tipo desconocido como bug;
  - `FormProposabilityPolicyTests`: cada regla, su motivo y el orden.
- De oro, con los esperados como literales en la misma clase (la carpeta es plana):
  - `FormProposalGoldenTests`: la lectura de candidatas byte a byte, el prellenado (valor y texto visible) y lo que proponen
    las sugerencias y los documentos, con un formulario de cada tipo, un bloque, «elegir primero», una condición y un cálculo;
  - `FormCaptureGoldenTests`: lo que devuelven `Normalize` y `FindInvalid` (null, código, `FieldId` y `Row`) y el origen
    canónico con lo cambiado.
- De oro en WhatsApp: `tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/WhatsAppFlowPrefillGoldenTests`, con los
  `prefill_<pantalla>` y los `Answers` del reenvío de un Flow r16. Los bytes del r16 ya los fijan
  `Fixtures/flow-static-7.3-r16-*.json`.
- De arquitectura, en `tests/ArquitecturaBase.ArchitectureTests/Modules/BusinessForms/`:
  - `FormAnswerTypeCoverageTests`: un manejador registrado por cada valor de `FormQuestionType`;
  - `FormAnswerTypeListTests`: los archivos del prellenado, las sugerencias, los documentos y la captura no tienen listas de
    tipos propias. Las excepciones llevan alcance y motivo; una que ya no encuentra nada falla, así la lista sólo baja.
- Cambian las pruebas que construyen a mano estas políticas, para pasarles el índice.
- Integración: ninguna nueva. Corren sin cambios las del asistente, las sugerencias, los documentos y la captura.

**Cierre:** el oro en verde antes y después, `FormScalarPrefillPolicy` borrado, ninguna firma pública ni contrato HTTP distinto.

## Etapa 2: un validador con campo e ítem

**Objetivo:** `FormRecordAnswerPolicy` devuelve cada problema con su `FieldId`, su `Row` y su código, en los modos captura y
propuesta; la captura no cambia.

```text
src/ArquitecturaBase.Application/Modules/BusinessForms/
  Services/FormRecordAnswerPolicy.cs       cambia · Check(schema, answers, offers, FormAnswerCheckMode) →
                                           FormRecordAnswerCheck(Answers, Problems). Normalize y FindInvalid quedan como
                                           envoltorios del modo captura, con los mismos resultados. En el mismo archivo: enum
                                           FormAnswerCheckMode { Capture, Proposal } y record FormRecordAnswerCheck. En modo
                                           propuesta, lo obligatorio puede faltar y lo inválido queda afuera con su problema.
                                           TryScalar, MultipleChoices y la ubicación delegan en el manejador
  Services/AnswerTypes/IFormAnswerType.cs  cambia · suma Answer(question, canonical, offers) → Result<FormRecordAnswer>
  Services/AnswerTypes/Form*AnswerType.cs  cambia · los siete que arman una respuesta implementan Answer; foto, documento y
                                           bloque no (los archivos y los ítems los arma Check)
```

`FormRecordAnswerFailure(Error, FieldId, Row)` ya tiene la forma; no cambia.

**Pruebas nuevas.**

- Unitaria: `FormRecordAnswerCheckTests`, con los dos modos sobre el mismo esquema: lo parcial aceptado, lo inválido vacío con
  `FieldId`, `Row` y código, un ítem de más o de menos, y lo obligatorio que falta sólo en captura.
- De oro: `FormCaptureGoldenTests` sin tocar sus esperados. `FormRecordAnswerPolicyTests` tampoco cambia.
- De arquitectura: `FormAnswerTypeListTests` pierde la excepción de `FormRecordAnswerPolicy`.
- Integración: corren las de captura y renglones como están.

**Cierre:** la captura idéntica (códigos y `RejectedRow`), el modo propuesta cubierto y una excepción menos.

## Etapa 3: leer lo nuevo (primer despliegue de I4)

**Objetivo:** reconocer las versiones 2, los ítems de los modelos sellados y el perfil r17, sin ofrecer ni escribir nada nuevo.

```text
src/ArquitecturaBase.Application/Models/StructuredData/
  StructuredFormModels.cs                  cambia · StructuredFormQuestion suma Proposal (StructuredFormProposal?,
                                           WhenWritingNull) y el record nuevo StructuredFormProposal(bool Proposable, string?
                                           Reason), con ToString redactado. Nunca se llena en el chequeo ni en el snapshot de
                                           publicación
  StructuredFormPrefillModels.cs           cambia · StructuredFormPrefillField suma Row; StructuredFormPrefillResponse suma
                                           Marks (IReadOnlyList<StructuredDocumentFieldMark>?) y OmittedItems (int?)
  StructuredRecordCaptureOrigin.cs         cambia · StructuredRecordProposedValue suma Row. También lo usan los Answers del
                                           contenido sellado de WhatsApp
  StructuredDocumentChannelModels.cs       cambia · StructuredDocumentFieldMark suma Row y Heard (lo que se oyó o se leyó)
  AGENTS.md                                cambia · los campos nuevos, como los demás de la lista

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Models/FormAssistantModels.cs            cambia · FormAssistantValue suma Row, Heard y Doubtful, y Value pasa a string?
                                           (null sólo en v2, con Heard). FormAssistantQuestion suma CatalogName;
                                           FormAssistantCandidate suma Block, con el record nuevo FormAssistantBlock(FieldId,
                                           Label, MinRows, MaxRows, Questions); FormAssistantRegistrationPayload suma
                                           OmittedItems. Todo con JsonIgnore(WhenWritingNull)
  Models/FormDocumentAssistantModels.cs    cambia · FormDocumentEntryValue suma Row y Heard
  Services/FormAssistantCapabilityCodec.cs cambia · ParseOutput y la validación eligen por versión
  Services/FormAssistantCapabilityCodec.Items.cs
                                           nuevo · los esquemas v2 escritos a mano: la lectura con el bloque y las listas por
                                           nombre, el valor {fieldId, item, value, text, doubtful} y omittedItems; ValidRead,
                                           ValidCandidate y ParseOutput de la v2. El tope: las preguntas sueltas más 10 ítems
  Services/FormAssistantObservationPolicy.cs
                                           cambia · acepta una lectura v1 o v2; una propuesta v2 sólo sale de una lectura v2
  Services/FormAssistantClarificationPolicy.cs
                                           cambia · la aclaración v2 lee lecturas v2
  Services/FormAssistantPrefillPolicy.cs   cambia · compara contra las versiones registradas; la v2 la valida la etapa 4
  Services/FormMissingRequestAssistantCodec.cs
                                           cambia · hoy usa la Version única de candidatas: lee la v1 y la v2
  Services/FormRecordCaptureOriginPolicy.cs
                                           cambia · valida valores con Row: el tope nuevo (las sueltas más 10 ítems por
                                           pregunta del bloque), cada ítem normalizado y lo cambiado por campo e ítem. Agregar,
                                           borrar o mover un ítem lo cuenta como cambiado; lo incluido sigue por FieldId
  Services/FormDocumentCapabilityCodec.cs  cambia · ParseOutput por versión
  Services/FormDocumentCapabilityCodec.Items.cs
                                           nuevo · el esquema y la validación de propose-entry@2, con ítem por valor
  Services/FormDocumentProposalPolicy.cs   cambia · lee entradas con Row
  Services/FormReceivedDocumentCapturePolicy.cs
                                           cambia · ídem
  Channels/BusinessFormAssistantCapabilitySource.cs
                                           cambia · Version se parte en CandidatesVersion, RegistrationVersion y
                                           ClarificationVersion; registra la 1 y la 2 de cada una. ExecuteAsync de la 2
                                           responde InvalidResponse hasta la etapa 4
  Channels/BusinessFormDocumentAssistantCapabilitySource.cs
                                           cambia · una versión por capacidad; registra propose-entry@2 sin ofrecerla

src/ArquitecturaBase.Application/Modules/WhatsApp/
  Configuration/WhatsAppFlowProfile.cs     cambia · PrefillRevisions suma "flow-static-7.3-r17"; Revision sigue en r16
  Models/WhatsAppAssistantModels.cs        cambia · WhatsAppAssistantPrefillResponse (los ProposedFields sellados) suma Row
  Services/WhatsAppAssistantCapabilityVersions.cs
                                           nuevo · static: qué versiones de cada capacidad de formularios lee el canal
                                           (Reads(reference)) y cuál ofrece (Offered(id)). Ids y versiones como texto neutro
  Services/WhatsAppFlowPrefillPolicy.cs    cambia · con r17 acepta valores de ítems (<clave>_r<n>, desde 1) y arma los
                                           prefill_ de cada pantalla de ítem y de «¿Agregás un ítem?» y «¿Agregás otro
                                           ítem?»; con r16 sigue rechazándolos
  Services/WhatsAppFlowMarks.cs            cambia · al enviar, completa las marcas de cada pantalla de ítem, con lo oído
  Services/WhatsAppFormDispatchPolicy.cs   cambia · los init-values de un r17 salen del contenido sellado, ítems incluidos
  Services/WhatsAppAssistantAcceptancePolicy.cs, WhatsAppAssistantLoadAcceptancePolicy.cs
                                           cambia · comparan con WhatsAppAssistantCapabilityVersions y leen el contenido con Row
  Services/WhatsAppAssistantSuggestionPolicy.cs
                                           cambia · la sugerencia al operador reconoce la v1 y la v2
  Services/WhatsAppAssistantAgentTestPolicy.cs
                                           cambia · «Probar» reconoce la v1 y la v2; sigue listando la 1
  Services/WhatsAppAssistantDocumentPolicy.cs
                                           cambia · Handles reconoce propose-entry v1 y v2
```

`WhatsAppAssistantAccessPolicy` **no cambia** en esta etapa: los canales siguen ofreciendo la versión 1.

**Pruebas nuevas.**

- Unitarias de Formularios:
  - `FormAssistantCapabilityCodecItemsTests`: los esquemas v2, su forma estricta, los topes y el rechazo de una forma ajena;
  - `FormAssistantCapabilityVersionTests`: las dos versiones registradas, `ParseOutput` de cada una, una lectura v1 que no
    autoriza una propuesta v2 y `ExecuteAsync` v2 todavía cerrado;
  - `FormDocumentCapabilityCodecItemsTests`;
  - `FormSealedRowCompatibilityTests`: los modelos sellados sin `Row` serializan los mismos bytes que el oro, y con `Row` van y
    vuelven;
  - `FormRecordCaptureOriginItemsTests`: el tope, cada ítem normalizado y lo cambiado al agregar, borrar o mover un ítem.
- Unitarias de WhatsApp, en `tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/` (las del Flow) y en su
  `Services/` (las de políticas):
  - `WhatsAppFlowItemsPrefillTests`: una proyección r17 con ítems y las dos decisiones;
  - `Services/WhatsAppAssistantCapabilityVersionsTests`.
  - Cambian `WhatsAppFlowPrefillTests` (r16 igual que hoy) y las de `WhatsAppAssistantDocumentPolicy`.
- De oro: todas las de las etapas 1 y 2, sin tocar sus esperados.
- De arquitectura: ninguna nueva. `NeutralModelRedactionTests` cubre el `ToString` de `StructuredFormProposal`.
- Integración, en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/`: cambia `WhatsAppAssistantFlowPayloadTests`.
  Un contenido sellado con `Row` y una proyección r17, escritos por la prueba, se envían y se capturan.

**Cierre:** los catálogos ofrecidos no cambian (las cuentas de `WhatsAppAssistantFileCatalogTests` son las mismas), nada nuevo
se escribe y la etapa queda desplegada en todas las instalaciones antes de la 5.

## Etapa 4: la propuesta con ítems

**Objetivo:** `FormAnswerProposal`, la secuencia, el resolvedor y la preparación de la lectura separada de la del envío,
funcionando de punta a punta en pruebas y sin ofrecerse.

```text
src/ArquitecturaBase.Domain/Modules/BusinessForms/
  FormProposalErrors.cs                    cambia · suma UnknownField, ItemOutOfRange y TooManyItems (forma imposible: vuelve
                                           al modelo), y NotInList, Ambiguous, Doubtful e InvalidValue (quedan para la persona)

src/ArquitecturaBase.Application/Resources/
  Errors.resx, Errors.en.resx              cambia · sus textos

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Services/AnswerProposals/
    FormProposalValue.cs                   nuevo · record FormProposalValue(FieldId, Row?, Value?, Heard?, Doubtful): la
                                           entrada común del asistente, los documentos y las sugerencias
    FormAnswerProposal.cs                  nuevo · record FormAnswerProposal(Answers: IReadOnlyList<FormRecordAnswer>, Marks,
                                           OmittedItems), record FormProposalMark(FieldId, Row?, Kind, Heard?, Reason?,
                                           Candidates) y enum FormProposalMarkKind { Proposed, Review, Discarded }. Una
                                           propuesta completa ya es una respuesta
    FormProposalPlacementPolicy.cs         nuevo · Ubicar: cada fieldId a su pregunta y cada ítem (desde 1) a su Row (desde
                                           0), con el mínimo, el máximo y los 10 ítems por propuesta. Una forma imposible
                                           devuelve su ruta (values[3].item)
    FormProposalNormalizationPolicy.cs     nuevo · Normalizar con el manejador; lo inválido queda vacío y marcado
    IFormOptionResolver.cs                 nuevo · internal: Resolve(FormOptionOffer offer, string heard, string culture) →
                                           FormOptionMatch(Chosen?, Candidates (hasta 5), Reason?)
    FormOptionResolver.cs                  nuevo · compara con FormNameWords: coincide la opción que tiene todas las palabras
                                           dichas en su texto (original o traducción), su código o su título de
                                           presentación. Una sola: elegida; varias: Ambiguous con candidatas; ninguna:
                                           NotInList. Sin parecidos ni sinónimos
    FormOptionOffer.cs                     nuevo · record interno: la oferta de una pregunta para esa persona y ese ítem, con
                                           revisión del catálogo, textos por idioma, código y título; hasta 10.000 opciones
    FormProposalOptionPolicy.cs            nuevo · Resolver las opciones: un id visto o un texto que resuelve el resolvedor,
                                           sellado con la revisión del catálogo
    FormProposalValidationPolicy.cs        nuevo · Validar con FormRecordAnswerPolicy.Check en modo propuesta
    FormAnswerProposalPolicy.cs            nuevo · la secuencia fija: Build(schema, offers, values, scope) llama a los cuatro
                                           pasos en orden y devuelve FormAnswerProposal; en memoria, sin IA ni IUnitOfWork
    FormProposalScope.cs                   cambia · suma Items (la lectura y la propuesta v2)
    FormProposabilityPolicy.cs             cambia · con Items, las preguntas escalares del bloque se proponen
  Services/
    FormAssistantReadPolicy.cs             nuevo · prepara la lectura v2, separada del envío: el bloque con su mínimo y su
                                           máximo, las listas cortas enteras (InlineOptionLimit, una constante técnica) y las
                                           demás por nombre. Los catálogos de personas y los que filtran por un dato de la
                                           persona nunca van enteros. Una lista larga ya no saca al formulario
    FormCatalogOptionsPolicy.cs            cambia · la oferta para resolver lee hasta BusinessFormCatalog.MaxItems; el envío
                                           conserva sus topes (OfferReadLimit, 200 y 20)
    FormAssistantCandidatePolicy.cs        cambia · la v2 lee con FormAssistantReadPolicy
    FormAssistantObservationPolicy.cs      cambia · la enmienda del punto 6 del ADR: también vale un id que el resolvedor
                                           encontró en la oferta que vio el modelo, con su revisión
    FormAssistantPrefillPolicy.cs          cambia · la v2 pasa por FormAnswerProposalPolicy y devuelve Fields con Row, Marks,
                                           OmittedItems, Proposal en cada pregunta y la ruta de revisión
    FormSuggestionRuntimePolicy.cs         cambia · valida por la secuencia con alcance Scalars; el oro dice que no cambió
  Channels/BusinessFormAssistantCapabilitySource.cs
                                           cambia · ExecuteAsync v2: la lectura con el bloque dentro de 16 KiB; la propuesta
                                           pasa por FormProposalPlacementPolicy y una forma imposible vuelve como rejected con
                                           su ruta; la aclaración v2
  BusinessFormsApplicationRegistration.cs  cambia · los pasos, el resolvedor y la lectura

src/ArquitecturaBase.Application/Models/StructuredData/
  StructuredFormPrefillModels.cs           cambia · StructuredFormPrefillResponse suma ReviewPath, la ruta relativa de la carga
                                           con la propuesta, como las de StructuredAuthoringSummary. No se sella: no sigue I4
```

El resolvedor corre al validar la propuesta, en memoria, sobre la oferta ya preparada; nunca dentro de la herramienta del
modelo. Las candidatas van a la persona y nunca vuelven al modelo. «No está en la lista» es el único motivo de lo que no
aparece.

**Pruebas nuevas.**

- Unitarias de Formularios:
  - `FormProposalPlacementPolicyTests`: campo inexistente, ítem 0 o de más, más de 10 ítems y la ruta de cada uno;
  - `FormProposalNormalizationPolicyTests`;
  - `FormOptionResolverTests`: una, varias y ninguna; el original y la traducción; el código y el título; ni parecidos ni
    sinónimos; hasta cinco candidatas; sólo lo ofrecido a esa persona en ese ítem;
  - `FormProposalOptionPolicyTests`;
  - `FormProposalValidationPolicyTests`;
  - `FormAnswerProposalPolicyTests`: un remito con artículos y un parte con viajes de punta a punta, con lo dudoso marcado;
  - `FormAssistantReadPolicyTests`: lo corto entero, lo de personas nunca y una lista larga que no saca al formulario;
  - `FormAssistantItemsCapabilityTests`: ExecuteAsync v2, el rechazo con ruta y el presupuesto;
  - `FormAssistantItemsPrefillTests`.
- De arquitectura: `FormAnswerProposalBoundaryTests`, en `ArchitectureTests/Modules/BusinessForms/`. Los pasos y el resolvedor
  no reciben `IUnitOfWork`, repositorios ni escritores, con un control que ve una infracción.
- Integración, en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms/`:
  - `FormAssistantItemsReadBudgetTests`: la lectura v2 con un formulario de 40 preguntas y un bloque, y con muchos
    formularios, dentro de 16 KiB y marcada parcial cuando no entra;
  - `FormOptionResolverCatalogTests`: un catálogo de 10.000 opciones;
  - `FormAssistantItemsPrefillIntegrationTests`: una propuesta v2 escrita por la prueba se precarga con sus ítems.

**Cierre:** la v2 anda de punta a punta en pruebas, ningún canal la ofrece y el oro de la v1 sigue igual.

## Etapa 5: WhatsApp

**Objetivo:** compilar con r17, guardar el origen por ítem y conservar los ítems en el reenvío, con una prueba con Meta en la
vista oficial.

```text
src/ArquitecturaBase.Application/Modules/WhatsApp/
  Configuration/WhatsAppFlowProfile.cs     cambia · Revision = "flow-static-7.3-r17", con su comentario: sin bloque compila
                                           los mismos bytes que r16
  Services/WhatsAppFlowScreenBuilder.cs    cambia · BuildRows declara prefill_ y las marcas de lo dudoso en cada pantalla de
                                           ítem, y los init-values de «¿Agregás un ítem?» y «¿Agregás otro ítem?» según
                                           cuántos ítems vienen
  Services/WhatsAppFlowMarks.cs            cambia · DeclareErrors para las pantallas de ítem y la marca de una opción dudosa,
                                           vacía, con lo oído
  Services/WhatsAppFlowCompiler.cs         cambia · le pasa a BuildRows lo que necesita para las marcas de los ítems
  Services/WhatsAppAssistantAcceptancePolicy.cs, WhatsAppAssistantLoadAcceptancePolicy.cs
                                           cambia · sellan ProposedFields y Origin.ProposedValues con Row; mandan los primeros
                                           10 ítems y el mensaje lo dice con «Revisar en la app» (C1-A5); una opción dudosa
                                           queda vacía con su marca (C1-A6)
  Services/WhatsAppFlowRejectionPolicy.cs  cambia · Answers conserva los ítems del bloque y la marca lleva RejectedRow
  Resources/FlowTexts.resx, .en.resx       cambia · «Dijiste "{0}": elegí cuál»
  Resources/AssistantTexts.resx, .en.resx  cambia · los ítems que no entraron y «Revisar en la app»

src/ArquitecturaBase.Application/Models/StructuredData/
  StructuredFormChannelStateModels.cs      cambia · StructuredFormChannelStateRow suma ItemsPrefill (bool?): el Flow activo
                                           tiene bloque y es anterior a r17. No se sella

src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/
  WhatsAppFormChannelStateReader.cs        cambia · calcula ItemsPrefill con el perfil y el mapping sellados del Flow activo

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Models/FormLifecycleModels.cs            cambia · el formulario lleva el aviso «Volvé a publicarlo para precargar sus ítems»
                                           (C1-A10), para quien lo administra
  Models/FormDraftModels.cs                cambia · FormDefinitionCounts suma ToRepublish y PublicationFilter, el valor
                                           ToRepublish (PI3-A: el aviso de la lista y su filtro)
  Services/FormDefinitionReadPolicy.cs     cambia · lo pasa desde el estado del canal; para la lista, pide al canal los
                                           formularios con ItemsPrefill y los pasa al lector como ids, como DeciderUserId
  Interfaces/Persistence/IFormDefinitionReader.cs
                                           cambia · filtra y cuenta por esos ids

src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/
  FormDefinitionReader.cs                  cambia · el filtro y la cantidad ToRepublish
```

Los Flows publicados conservan sus bytes. Un formulario con bloque precarga sus ítems recién cuando quien lo administra lo
vuelve a publicar: nada se republica solo.

**Pruebas nuevas.**

- Unitarias de WhatsApp, en `tests/ArquitecturaBase.Application.UnitTests/Modules/WhatsApp/`:
  - `WhatsAppFlowItemsCompilerTests`: r17 con bloque, con sus fixtures nuevos
    `Fixtures/flow-static-7.3-r17-es.json` y `-en.json`; sin bloque, los mismos bytes que r16;
  - `Services/WhatsAppAssistantItemsAcceptanceTests`: los primeros 10, el mensaje, la opción dudosa vacía y el origen por
    ítem;
  - cambia `Services/WhatsAppFlowRejectionPolicyTests`: el reenvío conserva los ítems y marca el ítem rechazado.
- De oro: los fixtures r16 byte a byte, sin tocar.
- De arquitectura: ninguna nueva; `ModuleBoundaryTests` ya impide que WhatsApp nombre Formularios.
- Integración, en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/WhatsApp/`: `WhatsAppAssistantItemsFlowTests`. Una
  propuesta v2 escrita por la prueba se envía con r17, se responde y se captura con el origen por campo e ítem; después de una
  validación fija, el reenvío conserva los ítems.
- Manual: publicar un formulario con bloque en Azure dev y recorrerlo en la vista oficial de Meta.

**Cierre:** Meta acepta el r17 y la vista oficial muestra los ítems precargados; los Flows r16 publicados no cambian.

## Etapa 6: la app

**Objetivo:** abrir la carga con la propuesta, como hoy se abre una corrección, con su tablero dibujado y elegido antes de
programar.

Sigue la regla 2 de las [acciones del asistente](../plans/2026-11-19-procesos-cargados-a-mano.md#la-regla-dónde-se-confirma-lo-que-prepara-el-asistente):
lleva a la página con lo propuesto, sin guardar, y avisa antes de «Guardar» si guardar dispara efectos fuera del sistema. El
enlace es `/formularios/{id}/cargar?pedido={requestId:N}&propuesta={proposalId:N}`, como el de «Revisar importación».

```text
src/ArquitecturaBase.Api/Modules/BusinessForms/
  Controllers/FormEntriesController.cs     cambia · GET proposals/{requestId:guid}/{proposalId:guid}, con el permiso de
                                           completar formularios
  Contracts/FormEntryHttpRequests.cs       cambia · SubmitFormEntryHttpRequest suma Proposal (requestId y proposalId)
  Contracts/FormEntryRequestMapping.cs     cambia · lo mapea

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Interfaces/Services/IFormEntryService.cs cambia · GetProposalAsync(definitionId, requestId, proposalId, ct) →
                                           Result<FormEntryProposalResponse>
  Services/FormEntryService.cs             cambia · la describe; al enviar con Proposal, arma el origen releyendo la propuesta,
                                           nunca con valores del navegador
  Services/FormEntryProposalPolicy.cs      nuevo · relee la propuesta con IAssistantProposalLookup (de la misma persona y del
                                           mismo formulario), corre FormAnswerProposalPolicy con la oferta actual y arma la
                                           respuesta; no crea nada
  Models/FormEntryProposalModels.cs        nuevo · FormEntryProposalResponse (la versión activa y las respuestas propuestas,
                                           ítems incluidos, con la forma de la corrección) y FormEntryProposalMarkResponse
                                           (FieldId, Row, tipo, lo oído, motivo y candidatas con su texto y su grupo)
  Models/FormEntryModels.cs                cambia · SubmitFormEntryRequest suma Proposal
  Validation/FormEntryRequestValidators.cs cambia · SubmitFormEntryRequestValidator: los ids de Proposal, no vacíos
  BusinessFormsApplicationRegistration.cs  cambia · FormEntryProposalPolicy

ArquitecturaBaseFront/src/features/business-forms/
  entryProposal.ts                         nuevo · lee ?pedido=&propuesta= (32 dígitos cada uno, como assistantImport.ts) y
                                           da EntryMarks y entryMarkKey(fieldId, row)
  entryForm.ts                             cambia · proposalDraft(proposal, language) → EntryDraft, junto a correctionDraft y
                                           con su correctionAnswer
  api/entries.ts                           cambia · proposalSchema (zod estricto), fetchFormEntryProposal y
                                           FormEntrySend.proposal
  hooks/useFormEntryProposal.ts            nuevo · la consulta, sin caché
  hooks/useEntryEditor.ts                  cambia · empieza con la propuesta; la marca de un valor se va cuando la persona lo
                                           cambia
  pages/FormEntryPage.tsx                  cambia · lee el enlace, carga la propuesta, «Propuesta del asistente» junto al
                                           título y el aviso de efectos antes de «Guardar»
  components/FormEntryForm.tsx             cambia · prop marks: «Propuesto» y «Revisá» como Badge en la etiqueta del
                                           FormField, como en ReceivedDocumentData (PI1-A); en el bloque, en el lugar del
                                           mensaje de la celda; la opción dudosa, vacía y con sus candidatas (PI2-A)
  entryHandoff.ts                          cambia · «Pantalla completa» lleva también las marcas
  lifecyclePresentation.ts, components/FormLifecycleNotice.tsx, api/response.ts
                                           cambia · el aviso «Volvé a publicarlo para precargar sus ítems» con «Volver a
                                           publicar», que abre el mismo control de publicación (C1-A10, PI3-A)
  pages/FormsPage.tsx, api/forms.ts        cambia · el aviso de la lista con la cantidad ToRepublish y «Ver cuáles», y el
                                           filtro «Para volver a publicar» del desplegable de estado (PI3-A)
ArquitecturaBaseFront/src/shared/ui/Picker.tsx
                                           cambia · un grupo arriba con su título («Parecidas a «Gómes»»), que se va al
                                           buscar (PI2-A); corre design.spec.ts y su escena del catálogo visual
ArquitecturaBaseFront/src/locales/es/formEntries.json, forms.json y sus en/
                                           cambia · los textos
ArquitecturaBaseFront/docs/design/prellenado-con-items.md
                                           cambia · su estado al programarse (lo elegido ya está ahí)
```

**Pruebas nuevas.**

- Unitarias del backend: `FormEntryProposalPolicyTests` (otra persona u otro formulario dan NotFound; las marcas y las
  candidatas) y `FormEntryServiceProposalTests` (el origen sale de la propuesta releída y lo cambiado va por ítem).
- De arquitectura: cambia `ArchitectureTests/Modules/BusinessForms/FormAssistantProposalCreationTests`, que suma
  `FormEntryProposalPolicy` a quienes leen `IAssistantProposalLookup` (no crea nada).
- Integración: `FormEntryProposalHttpTests` en `tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms/` (401, 403,
  404, la respuesta con ítems, el ejemplo exportado y el envío con origen). Cambia `FormsTestModule`, que lista la ruta para
  `ExplicitRouteInventoryTests`.
- Front: `entryProposal.test.ts`, `api/entryProposalHttpContract.test.ts`, `pages/FormEntryPage.proposal.test.tsx` y
  `components/FormEntryForm.marks.test.tsx`, nuevos; cambian `entryForm.test.ts`, `lifecyclePresentation.test.ts`,
  `pages/FormsPage.test.tsx` (el aviso y el filtro) y `shared/ui/Picker.test.tsx` (el grupo de arriba). Las escenas de la
  carga con propuesta, del desplegable abierto y de los dos avisos, en las de Playwright del área.
- Backend, por PI3-A: la cantidad y el filtro `ToRepublish` en las pruebas de la lista de diseño.

**Cierre:** la pantalla comparada con los tableros C1-1, C1-2 y C1-4 de lo elegido
([PI1-A, PI2-A y PI3-A](../../../ArquitecturaBaseFront/docs/design/prellenado-con-items.md)). El enlace de «Revisar en la app» abre la carga con los ítems, las marcas y las
candidatas, y lo que la persona guarda conserva el origen por ítem.

## Etapa 7: el modelo (segundo despliegue de I4)

**Objetivo:** ofrecer la lectura, la propuesta y la aclaración v2 en todos los canales, con los casos de calificación y la
corrida real.

```text
src/ArquitecturaBase.Application/Modules/WhatsApp/
  Services/WhatsAppAssistantCapabilityVersions.cs
                                           cambia · Offered pasa a la 2 en las tres
  Services/WhatsAppAssistantAccessPolicy.cs
                                           cambia · las listas del automático, las precargadas y la sugerencia al operador salen
                                           de WhatsAppAssistantCapabilityVersions
  Services/WhatsAppAssistantAgentTestPolicy.cs
                                           cambia · «Probar» ofrece la 2
  Services/WhatsAppAssistantReplyPolicy.cs cambia · hasta tres propuestas por mensaje, y el mensaje dice si quedaron más
                                           (C1-A9)
  Resources/AssistantTexts.resx, .en.resx  cambia · ese texto

src/ArquitecturaBase.Application/Modules/BusinessForms/
  Channels/BusinessFormAssistantCapabilitySource.cs
                                           cambia · las descripciones de la v2 para el modelo y el ofrecimiento en Inicio (ver
                                           dudas)

harnesses/assistant-qualification/
  QualificationItemsSeed.cs                nuevo · formularios ficticios: un remito con artículos y un parte con viajes
  ItemsOracle.cs                           nuevo · qué se espera de cada caso
  ItemsOfflineChecks.cs                    nuevo · los chequeos sin modelo
  Program.Items.cs                         nuevo · la corrida
```

Los casos son los del plan: el remito dictado, viajes con nombres parecidos, más ítems de los que entran, un ítem corregido en
el mismo audio («no, eran 25»), la foto de una lista escrita a mano, un nombre que no está en la lista, instrucciones
escondidas en el audio o en la foto, y varios formularios en la lectura para medir cuántas quedan parciales y qué se recorta
primero. El costo se mide antes de ofrecer.

**Pruebas nuevas.**

- Unitarias: cambian `Modules/WhatsApp/Services/WhatsAppAssistantAccessPolicyTests` y
  `WhatsAppAssistantCapabilityVersionsTests` (se ofrece la 2 y se sigue leyendo la 1).
- Integración: cambian `WhatsAppAssistantFileCatalogTests` (las mismas cuentas, ahora con la 2) y
  `WhatsAppAssistantAutomaticIntegrationTests` (un mensaje con tres viajes llega como propuesta con ítems y Flow r17).
- Calificación: los casos de arriba en el arnés y la corrida contra el modelo real, con el visto bueno del usuario.

**Cierre:** la calificación en verde, el costo medido y la v1 todavía registrada mientras haya trabajo sellado con ella.

## Etapa 8: documentos

**Objetivo:** ofrecer `forms.documents.propose-entry@2`, para que la foto o el PDF de un remito llene sus ítems por la misma
secuencia.

```text
src/ArquitecturaBase.Application/Modules/BusinessForms/
  Channels/BusinessFormDocumentAssistantCapabilitySource.cs
                                           cambia · ejecuta y ofrece propose-entry@2
  Services/FormDocumentFormPolicy.cs       cambia · la lectura del formulario muestra el bloque (ver dudas)
  Services/FormDocumentProposalPolicy.cs   cambia · valida con FormAnswerProposalPolicy; Doubtful pasa a la marca «Revisá»
  Services/FormReceivedDocumentCapturePolicy.cs
                                           cambia · la captura desde la bandeja con ítems
  Services/FormReceivedDocumentReplyPolicy.cs
                                           cambia · lo que se le dice a la persona cuenta los ítems

src/ArquitecturaBase.Application/Modules/WhatsApp/
  Services/WhatsAppAssistantCapabilityVersions.cs, WhatsAppAssistantAccessPolicy.cs
                                           cambia · DocumentCapabilities ofrece propose-entry@2
  Services/WhatsAppAssistantDocumentPolicy.cs
                                           cambia · ProposeEntry apunta a la 2

harnesses/assistant-qualification/
  FormsDocumentOfflineChecks.cs, QualificationFormsDocuments.cs
                                           cambia · la foto de un remito con artículos

ArquitecturaBaseFront/src/features/business-forms/
  api/receivedDocuments.ts                 cambia · el esquema lee los ítems con su marca
  components/documents/ReceivedDocumentData.tsx
                                           cambia · el bloque leído como tabla, con «Leído», «Revisá» y «Sin leer» en cada
                                           dato (PI1-A, tablero C1-5)
  components/documents/ReceivedDocumentOptionSearch.tsx
                                           cambia · la opción dudosa abre con las parecidas arriba (PI2-A)
```

**Pruebas nuevas.**

- Unitaria: `FormDocumentItemsProposalTests` (los ítems leídos, lo dudoso marcado y una forma imposible).
- Front: cambian `api/receivedDocuments.test.ts` y `components/documents/ReceivedDocumentData.test.tsx`; la escena de un
  documento con ítems.
- Integración: cambia `WhatsAppAssistantDocumentIntegrationTests` (la foto de un remito llega con sus ítems).
- Calificación: los casos de documentos con el modelo real.

**Cierre:** como la etapa 7, para documentos.

## Etapa 9: lo que queda

**Objetivo:** sumar «elegir primero», las listas dependientes dentro de un ítem, las condiciones, «elegir varias», y la
ubicación y los archivos del mismo mensaje, cada uno en su manejador o en su paso, sin tocar a los demás.

```text
src/ArquitecturaBase.Application/Modules/BusinessForms/
  Services/AnswerTypes/
    FormMultiChoiceAnswerType.cs           cambia · se propone: una lista de ids o de textos, con su mínimo y su máximo
    FormLocationAnswerType.cs              cambia · se propone con lo compartido en el mismo mensaje (W3)
    FormPhotoAnswerType.cs, FormDocumentFileAnswerType.cs
                                           cambia · los archivos del mismo mensaje
  Services/AnswerProposals/
    FormProposalGroupPolicy.cs             nuevo · paso de «elegir primero»: el valor del campo y después la opción
    FormProposalDependencyPolicy.cs        nuevo · paso de las listas dependientes dentro de un ítem: la oferta filtrada por
                                           la respuesta de ese ítem
    FormProposalConditionPolicy.cs         nuevo · paso de las condiciones: lo que queda oculto se descarta con su motivo
    FormAnswerProposalPolicy.cs            cambia · una llamada más por paso
    FormProposabilityPolicy.cs             cambia · cada regla deja de excluir lo que ya se resuelve
  Services/FormAssistantCapabilityCodec.Items.cs
                                           cambia · un tipo nuevo en el esquema es una versión nueva de la capacidad
```

Cada cosa entra con su par de despliegues (I4): el esquema que la lee primero y el ofrecimiento después. El canal decide por
su perfil si la precarga: WhatsApp suma un perfil del Flow sólo si su compilación cambia.

**Pruebas nuevas.** Por cada pieza, su prueba unitaria (`FormProposalGroupPolicyTests`, `FormProposalDependencyPolicyTests`,
`FormProposalConditionPolicyTests` y los casos nuevos de `FormAnswerTypeTests`), su integración donde lee la base y un caso
de calificación. `FormAnswerTypeListTests` pierde las excepciones que ya no hacen falta.

**Cierre:** la lista de excepciones más corta que al terminar la etapa 2 y ninguna regla de exclusión sin uso.

## Dudas abiertas

- **Inicio.** El plan dice que Inicio usa las tres capacidades. Hoy no se ofrecen ahí: no tienen `OfferedInHome` y piden
  `formrecords.create` del Subject, que Inicio no ofrece. Ofrecerlas en la etapa 7 es un cambio aparte, que hay que decidir.
- **Seis consumidores.** `FormScalarPrefillPolicy.Normalize` se llama desde ocho archivos (nueve llamadas), y
  `CanonicalDecimal` desde dos más.
- **Siete modelos.** Los `Answers` del contenido sellado de WhatsApp son `StructuredRecordProposedValue`, el mismo tipo del
  origen de la captura: son seis tipos.
- **La lectura de documentos.** Para proponer ítems, `forms.documents.form` y `forms.documents.candidates` tienen que mostrar
  el bloque. El plan sólo sube `propose-entry` a la 2.
- **El código de una opción.** La oferta neutral (`StructuredFormCatalogOption`) no trae el código. Por eso el resolvedor usa
  una oferta interna de Formularios (`FormOptionOffer`) y no la sellada.
- **La regla de la app.** El plan dice que la app «sigue su regla 5», pero la que aplica es la 2: la página con lo propuesto y
  el aviso de efectos. La 5 es eliminar, dar de baja o desactivar.

## Riesgos al programar

1. **El oro va primero.** Si las pruebas de oro no están en verde contra el código de hoy antes del primer cambio, la etapa 1
   no puede probar que no cambió nada.
2. **Bytes y huellas.** Cada campo nuevo de un modelo sellado lleva `JsonIgnore(WhenWritingNull)`. `StructuredFormQuestion.Proposal`
   no se llena nunca en el chequeo ni en el snapshot de publicación: cambiaría la huella y obligaría a republicar.
3. **El orden de I4 por instalación.** Cada cliente tiene su instalación. Una etapa que escribe (5, 6, 7 y 8) no sale a una
   instalación sin la 3, y una copia vieja que lee lo nuevo tiene que entenderlo, no sólo deserializarlo.
4. **Métodos estáticos y manejadores registrados.** `FormRecordAnswerPolicy`, `FormAssistantObservationPolicy`,
   `FormSuggestionMappingPolicy` y `FormDocumentCapabilityCodec` son estáticos. Reciben el índice como parámetro, y sus
   llamadores, que son instancias, lo inyectan. No conviene volverlos a todos instancias de una vez.
5. **Contar desde 0 o desde 1.** El modelo y la persona cuentan los ítems desde 1, `Row` desde 0 y el Flow desde 1 (`_r1`). La
   captura tiene que conservar la diferencia entre `InvalidResponse` y la validación fija (`Rejected` con recibo).
6. **El presupuesto de 16 KiB.** La lectura v2, con bloques y listas enteras, queda parcial más seguido. `InlineOptionLimit`
   sale de medir, y la propuesta crece de 40 valores a las sueltas más 10 ítems por propuesta.
7. **Privacidad del resolvedor.** Busca sólo en lo ofrecido a esa persona en ese ítem, nunca manda enteros los catálogos de
   personas y las candidatas nunca vuelven al modelo. Un id resuelto con una revisión vieja queda vacío y marcado: no es un
   error.
8. **Guías y listas.** Sumar a `Services/AGENTS.md` puede pasar los 30 KB de `InstructionChainSizeTests`. Las excepciones de
   `FormAnswerTypeListTests` sólo bajan: los esquemas escritos a mano son las únicas que quedan con motivo.
