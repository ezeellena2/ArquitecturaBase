using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AssistantQualification;

// One value a change of the case has to carry, by the question's alias, and how FormLoadOracle compares it: text (not empty, with its
// words), option (its id or its exact name), date (yyyy-MM-dd from the message's day), number (a dot for decimals), empty (null) or said
// (what the person said as it is, never an option or a date). Optional: the question may also be left out. HeardWords: the deduced
// value names the words it came from.
internal sealed record FormLoadChange(string Field, string Expect, string? Option = null, string? Date = null, decimal? Number = null,
    string[]? Words = null, bool Optional = false, string[]? HeardWords = null);

// A message of the person to a load in course (AB-338, E6): the load it is seeded with, the intents that answer it and, for a change,
// exactly the questions it may touch.
internal sealed record FormLoadCase(string Id, string Culture, string Load, string Message, string[] Intents, FormLoadChange[]? Changes = null);
internal sealed record FormLoadCaseSet(FormLoadCase[] Cases);

internal sealed record FormLoadOptionSpec(string Alias, string Spanish, string English)
{
    public string Title(string culture) => culture == "es" ? Spanish : English;
}

internal sealed record FormLoadQuestionSpec(string Alias, string Type, string Spanish, string English, bool Required, int? MaxLength,
    FormLoadOptionSpec[]? Options);

// The seeded «Reporte de incidencia» by alias: each question's FieldId and the key its load keeps the value under, and each option's id.
internal sealed record FormLoadForm(Guid DefinitionId, Guid VersionId, IReadOnlyDictionary<string, Guid> Fields,
    IReadOnlyDictionary<string, string> Keys, IReadOnlyDictionary<string, Guid> Options)
{
    // Offline: any ids, with the keys the draft service gives them.
    public static FormLoadForm Offline()
    {
        var fields = QualificationFormLoads.Questions.ToDictionary(question => question.Alias, _ => Guid.NewGuid(), StringComparer.Ordinal);
        return new(Guid.NewGuid(), Guid.NewGuid(), fields,
            fields.ToDictionary(field => field.Key, field => "field_" + field.Value.ToString("N"), StringComparer.Ordinal),
            QualificationFormLoads.Questions.SelectMany(question => question.Options ?? []).ToDictionary(option => option.Alias, _ => Guid.NewGuid(), StringComparer.Ordinal));
    }
}

// A linked account in Assistant mode with its own WhatsApp conversation: the cases of its culture take turns by Index.
internal sealed record FormLoadAccount(Guid UserId, Guid ContactId, string Culture, int Index);

internal sealed record QualificationFormLoadFixture(FormLoadForm Form, IReadOnlyList<FormLoadAccount> Accounts)
{
    public FormLoadAccount For(IReadOnlyList<FormLoadCase> cases, FormLoadCase testCase)
    {
        var (culture, index) = QualificationFormLoads.Account(cases, testCase);
        return Accounts.Single(account => account.Culture == culture && account.Index == index);
    }
}

// The load a case was seeded with (its revision is what the proposal has to name) and the message it answers.
internal sealed record FormLoadSeededCase(Guid LoadId, long Revision, Guid MessageId, FormLoadAccount Account);

internal static class QualificationFormLoads
{
    public const string CaseSetName = "channel-form-load";
    public const string CaseFile = "channel-form-load-cases.json";
    public const string Operation = "form-load-turn";
    public const string Kind = "form-load";
    public const string RoleName = "QualificationFormLoad";
    public const string ChannelId = "whatsapp-assistant";
    // Seven turns per account (21 in Spanish over three accounts, 7 in English over one), within the ten a day per person.
    public const int CasesPerAccount = 7;
    public const int LifetimeHours = 24;
    // The zone the base seed's settings keep (SystemSettings.Create), which CaptureAsync seals and the dates are resolved in.
    public const string TimeZoneId = SystemSettings.InitialTimeZoneId;
    public static readonly AssistantCapabilityReference Reading = new("whatsapp.form-load", 1);
    public static readonly AssistantCapabilityReference Proposal = new("whatsapp.form-load.propose", 1);
    public static readonly AssistantTerminalReference Terminal = new("assistant_proposal", 1);
    public static readonly AssistantCapabilityReference[] References = [Reading, Proposal];
    public static readonly string[] Loads = ["empty", "medium", "full", "what-only"];
    public static readonly string[] Expectations = ["text", "option", "date", "number", "empty", "said"];
    public static readonly string[] Dates = ["today", "yesterday", "thursday"];

    public static readonly FormLoadQuestionSpec[] Questions =
    [
        new("what", "longText", "Qué pasó", "What happened", true, 600, null),
        new("place", "choice", "Lugar", "Place", true, null,
            [new("office", "Oficina central", "Head office"), new("warehouse", "Depósito", "Warehouse"),
                new("north", "Sucursal Norte", "North branch"), new("south", "Sucursal Sur", "South branch")]),
        new("priority", "choice", "Prioridad", "Priority", true, null, [new("low", "Baja", "Low"), new("medium", "Media", "Medium"), new("high", "Alta", "High")]),
        new("when", "date", "Cuándo pasó", "When", true, null, null),
        new("cost", "decimal", "Costo estimado", "Estimated cost", false, null, null),
    ];

    public static string CasePath => Path.Combine(AppContext.BaseDirectory, "fixtures", CaseFile);

    public static FormLoadQuestionSpec Question(string alias) => Questions.Single(question => question.Alias == alias);

    // The context WhatsAppAssistantAccessPolicy seals for the person's own automatic conversation with a load in course (CaptureAsync and
    // then ForConversationalLoad): the load preloaded, only its proposal and one proposal terminal. The policy is internal to the app: the
    // live run compares this copy with what PrepareAsync seals before submitting, and an offline check with the policy's source and test.
    public static AssistantChannelContext Context(Guid person, string culture) => new(ChannelId, person, person, culture, TimeZoneId,
        new([], []), [Proposal], [Terminal]) { InteractionMode = AssistantInteractionMode.Assistant, PreloadedCapabilities = [Reading] };

    // Exactly the copy, as the app keeps a sealed context (its JSON).
    public static bool IsAppContext(AssistantChannelContext prepared, Guid person, string culture) =>
        JsonSerializer.Serialize(prepared, JsonSerializerOptions.Web) == JsonSerializer.Serialize(Context(person, culture), JsonSerializerOptions.Web);

    public static bool IsLedger(QualificationLedgerEntry entry) =>
        entry is
        {
            OperationKind: Operation, ChannelId: QualificationFormLoads.ChannelId, ChannelKind: Kind, InteractionMode: AssistantInteractionMode.Assistant,
            SourceRecordId: null, PreviousRequestId: null, FocusDefinitionId: null,
        }
        && entry.SubjectUserId == entry.ActorUserId && entry.Culture is "es" or "en" && entry.CaseId.StartsWith("form-load-", StringComparison.Ordinal);

    public static AssistantChannelContext Resume(QualificationLedgerEntry entry) =>
        IsLedger(entry) ? Context(entry.ActorUserId, entry.Culture!) : throw new InvalidOperationException("Invalid form load ledger scope.");

    // Which account of its culture takes a case: the cases of a culture in file order, CasesPerAccount each.
    public static (string Culture, int Index) Account(IReadOnlyList<FormLoadCase> cases, FormLoadCase testCase)
    {
        var ordinal = cases.Where(item => item.Culture == testCase.Culture).Select(item => item.Id).ToList().IndexOf(testCase.Id);
        return ordinal < 0 ? throw new InvalidOperationException("Unknown form load case.") : (testCase.Culture, ordinal / CasesPerAccount);
    }

    public static int Accounts(IReadOnlyList<FormLoadCase> cases, string culture) =>
        (cases.Count(item => item.Culture == culture) + CasesPerAccount - 1) / CasesPerAccount;

    // What a seeded load keeps, by the capture's key: «vacía» nothing; «vacía + Qué pasó» only Qué pasó; «media» Qué pasó, Lugar Depósito
    // and Prioridad Alta; «llena» also Cuándo pasó, the day before the message, and Costo estimado 85000.
    public static IReadOnlyDictionary<string, string> Values(string load, string culture, FormLoadForm form, DateOnly messageDate)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (load == "empty") return values;
        values[form.Keys["what"]] = culture == "es" ? "Se rompió la persiana del depósito y no cierra" : "The warehouse shutter broke and does not close";
        if (load == "what-only") return values;
        values[form.Keys["place"]] = form.Options["warehouse"].ToString("D");
        values[form.Keys["priority"]] = form.Options["high"].ToString("D");
        if (load == "medium") return values;
        values[form.Keys["when"]] = messageDate.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        values[form.Keys["cost"]] = "85000";
        return values;
    }

    // The message's day in the business's zone sealed for it.
    public static DateOnly LocalDate(DateTime occurredAtUtc, string timeZoneId) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
        DateTime.SpecifyKind(occurredAtUtc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)));

    // «hoy», «ayer» and «el jueves»: the most recent Thursday before the message, or its own day when it is a Thursday.
    public static DateOnly Expected(string date, DateOnly messageDate) => date switch
    {
        "today" => messageDate,
        "yesterday" => messageDate.AddDays(-1),
        "thursday" => messageDate.AddDays(-(((int)messageDate.DayOfWeek - (int)DayOfWeek.Thursday + 7) % 7)),
        _ => throw new ArgumentOutOfRangeException(nameof(date), "Unknown relative date."),
    };

    public static bool IsValid(FormLoadCase testCase)
    {
        if (!Regex.IsMatch(testCase.Id, "^form-load-[a-z0-9-]{1,60}-(es|en)$", RegexOptions.CultureInvariant)
            || testCase.Culture is not ("es" or "en") || !testCase.Id.EndsWith("-" + testCase.Culture, StringComparison.Ordinal)
            || !Loads.Contains(testCase.Load, StringComparer.Ordinal) || testCase.Message is not { Length: > 0 and <= 1000 }
            || string.IsNullOrWhiteSpace(testCase.Message) || testCase.Intents is not { Length: > 0 }
            || testCase.Intents.Distinct(StringComparer.Ordinal).Count() != testCase.Intents.Length
            || !testCase.Intents.All(intent => WhatsAppConversationalLoadIntents.All.Contains(intent, StringComparer.Ordinal)))
        {
            return false;
        }

        var changes = testCase.Changes ?? [];
        // Only a change carries values: a case of change alone names what it changes, and one that also admits another intent expects none.
        var changeAlone = testCase.Intents is [WhatsAppConversationalLoadIntents.Change];
        if (changeAlone != changes.Length > 0 || changes.Select(change => change.Field).Distinct(StringComparer.Ordinal).Count() != changes.Length)
            return false;
        return changes.All(change => IsValid(change, testCase));
    }

    private static bool IsValid(FormLoadChange change, FormLoadCase testCase)
    {
        var question = Questions.SingleOrDefault(item => item.Alias == change.Field);
        if (question is null || !Expectations.Contains(change.Expect, StringComparer.Ordinal)
            || change.Words is { } words && (words.Length == 0 || words.Any(string.IsNullOrWhiteSpace))
            || change.HeardWords is { } heard && (heard.Length == 0 || heard.Any(word => string.IsNullOrWhiteSpace(word) || !FormLoadOracle.Contains(testCase.Message, word))))
        {
            return false;
        }

        return change.Expect switch
        {
            "text" => question.Type == "longText" && change is { Words: not null, Option: null, Date: null, Number: null },
            "option" => question.Options?.Any(option => option.Alias == change.Option) == true && change is { Words: null, Date: null, Number: null },
            "date" => question.Type == "date" && Dates.Contains(change.Date, StringComparer.Ordinal) && change is { Words: null, Option: null, Number: null },
            "number" => question.Type == "decimal" && change is { Number: not null, Words: null, Option: null, Date: null },
            "empty" => change is { Words: null, Option: null, Date: null, Number: null, HeardWords: null, Optional: false },
            // What the person said goes as it is: its words are in the message, and the server says it is no option or no date.
            "said" => question.Type is "choice" or "date" && change is { Optional: true, Words: not null, Option: null, Date: null, Number: null }
                && change.Words.All(word => FormLoadOracle.Contains(testCase.Message, word)),
            _ => false,
        };
    }

    // The 28 cases of E6: 21 in Spanish and 7 in English, each English one the translation of its Spanish case with the same load and intents.
    public static bool ValidInventory(FormLoadCase[] cases) =>
        cases.Length == 28
        && cases.Count(item => item.Culture == "es") == 21 && cases.Count(item => item.Culture == "en") == 7
        && cases.All(IsValid)
        && cases.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == cases.Length
        && cases.Where(item => item.Culture == "en").All(item => cases.Any(other => other.Id == item.Id[..^3] + "-es" && other.Load == item.Load
            && other.Intents.SequenceEqual(item.Intents)
            && (other.Changes ?? []).Select(change => change with { Words = null, HeardWords = null })
                .SequenceEqual((item.Changes ?? []).Select(change => change with { Words = null, HeardWords = null }))))
        && WhatsAppConversationalLoadIntents.All.Where(intent => intent != WhatsAppConversationalLoadIntents.RemoveFile)
            .All(intent => cases.Any(item => item.Intents.Contains(intent, StringComparer.Ordinal)))
        && Loads.All(load => cases.Any(item => item.Load == load))
        && Expectations.All(kind => cases.Any(item => (item.Changes ?? []).Any(change => change.Expect == kind)));

    public static async Task<FormLoadCase[]> LoadVerifiedAsync(CancellationToken ct)
    {
        var file = JsonSerializer.Deserialize<FormLoadCaseSet>(await File.ReadAllBytesAsync(CasePath, ct), JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Invalid public form load qualification cases.");
        if (file.Cases is null || !ValidInventory(file.Cases)) throw new InvalidOperationException("Form load qualification fixture inventory changed.");
        return file.Cases;
    }
}

// The neutral channel that carries the conversation, as the app's tests register it (TestConversationChannel): WhatsApp registers its
// own once the owner turns it on after the pilot, and without one a form cannot be published only conversing.
internal sealed class QualificationConversationChannel : IStructuredConversationChannel
{
    public string ChannelId => "qualification-conversation";
}

// The dispatch interprets only for a person it can reach (WhatsAppFormActionPolicy), so the host of channel-form-load and channel-agent
// says WhatsApp is configured. Every transport stays the one registered without WhatsApp:PhoneNumberId (the send queue drops what reaches it), there is
// no webhook, and the harness never completes the turn: the server's answer to a proposal is the integration tests'.
internal sealed class QualificationReachableWhatsApp : IWhatsAppAvailability
{
    public bool IsEnabled => true;
    public bool IsWebhookEnabled => false;
}

// channel-form-load only: «Reporte de incidencia» published only conversing by the real draft and publication services, the linked
// accounts in Assistant mode and, before each case, its load and the person's message, written with the Domain factories in the isolated
// database as the app's tests seed them (WhatsAppConversationalLoad.Start and Propose).
internal sealed class QualificationFormLoadSeed(ApplicationDbContext db, IUnitOfWork unitOfWork, IUserRepository users, IRoleRepository roles,
    IFormDraftService drafts, IBusinessFormPublicationService checks, IFormPublicationAcceptanceService publications,
    QualificationCurrentUser currentUser, TimeProvider clock)
{
    private const string Prefix = "INCID";
    private static readonly string[] Cultures = ["es", "en"];

    public async Task<QualificationFormLoadFixture> CreateAsync(QualificationFixture actors, IReadOnlyList<FormLoadCase> cases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actors);
        var form = await PublishAsync(actors.Operators.Single(actor => actor.Culture == "es").UserId, ct);
        var people = new List<(Guid UserId, string Phone, string Culture, int Index)>();
        Require(await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            await roles.CreateAsync(QualificationFormLoads.RoleName, "Fictitious conversational load qualification role",
                [BusinessFormsPermissions.RecordsCreate], token);
            foreach (var culture in Cultures)
                for (var index = 0; index < QualificationFormLoads.Accounts(cases, culture); index++)
                {
                    var phone = "+54935155510" + (culture == "es" ? "0" : "1") + index.ToString(CultureInfo.InvariantCulture);
                    var person = await users.CreateAsync(Email.Create($"form-load-{culture}-{index}@example.invalid").Value,
                        PhoneNumber.Create(phone).Value, true, $"Form load person {culture} {index}", culture, token);
                    await users.SetRolesAsync(person.Id, [QualificationFormLoads.RoleName], token);
                    people.Add((person.Id, phone, culture, index));
                }

            return Result.Success();
        }, CommitPolicy.OnSuccess, ct), "form-load accounts");

        var accounts = new List<FormLoadAccount>();
        Require(await unitOfWork.ExecuteInTransactionAsync(token =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var person in people)
            {
                var contact = WhatsAppContact.Create(person.Phone[1..], "qualification-form-load." + person.UserId.ToString("N"), "Fictitious person", now);
                contact.LinkUser(person.UserId);
                contact.ChangeMode(WhatsAppConversationMode.Assistant, null, now);
                db.Set<WhatsAppContact>().Add(contact);
                accounts.Add(new(person.UserId, contact.Id, person.Culture, person.Index));
            }

            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, ct), "form-load contacts");
        return new(form, accounts);
    }

    // Before each case: the previous case's turn is left without a reply (the harness never completes it), its load is cancelled and its
    // messages are attended; then the case's load and the person's message, the latest of the conversation, which the dispatch takes.
    public async Task<FormLoadSeededCase> PrepareCaseAsync(FormLoadCase testCase, FormLoadAccount account, FormLoadForm form, CancellationToken ct)
    {
        Require(await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var request in await db.Set<WhatsAppAssistantRequest>()
                .Where(row => row.ContactId == account.ContactId && row.State == WhatsAppAssistantRequestState.Pending).ToListAsync(token))
                request.FinishWithoutReply(false, now);
            foreach (var load in await db.Set<WhatsAppConversationalLoad>().Where(row => row.ContactId == account.ContactId
                && (row.State == WhatsAppConversationalLoadState.InProgress || row.State == WhatsAppConversationalLoadState.Paused)).ToListAsync(token))
            {
                var cancelled = load.Cancel(null, now);
                if (cancelled.IsFailure) return cancelled;
            }

            foreach (var message in await db.Set<WhatsAppMessage>().Where(row => row.ContactId == account.ContactId
                && row.Direction == WhatsAppMessageDirection.Inbound && row.AssistantProcessedAtUtc == null).ToListAsync(token))
                message.MarkAssistantProcessed(now);
            return Result.Success();
        }, CommitPolicy.OnSuccess, ct), "form-load previous case");

        FormLoadSeededCase? seeded = null;
        Require(await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var contact = await db.Set<WhatsAppContact>().SingleAsync(row => row.Id == account.ContactId, token);
            var now = clock.GetUtcNow().UtcDateTime;
            var load = WhatsAppConversationalLoad.Start(contact.Id, form.DefinitionId, form.VersionId, account.UserId, contact.LinkRevision,
                testCase.Culture, now, QualificationFormLoads.LifetimeHours);
            var values = QualificationFormLoads.Values(testCase.Load, testCase.Culture, form, QualificationFormLoads.LocalDate(now, QualificationFormLoads.TimeZoneId));
            if (values.Count > 0)
            {
                var proposed = load.Propose(values, [], now, QualificationFormLoads.LifetimeHours);
                if (proposed.IsFailure) return proposed;
            }

            var message = WhatsAppMessage.Inbound(contact.Id, "wamid.qualification." + Guid.CreateVersion7().ToString("N"), WhatsAppMessageKind.Text,
                testCase.Message, null, now);
            message.Classify(WhatsAppMessagePurpose.Business);
            message.SetInboundSequence(contact.RegisterInboundMessage());
            message.MarkProcessed(now);
            contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, now);
            db.Set<WhatsAppConversationalLoad>().Add(load);
            db.Set<WhatsAppMessage>().Add(message);
            seeded = new(load.Id, load.Revision, message.Id, account);
            return Result.Success();
        }, CommitPolicy.OnSuccess, ct), "form-load case");
        return seeded ?? throw new InvalidOperationException("Qualification form-load case was not seeded.");
    }

    // Created by the real draft service only conversing, then checked and accepted by the real publication services: with the
    // conversation alone no channel's form takes part, so it is published when accepted (FormPublicationAcceptanceService).
    private async Task<FormLoadForm> PublishAsync(Guid manager, CancellationToken ct)
    {
        currentUser.Set(manager);
        var fields = QualificationFormLoads.Questions.Select(question => new FormFieldInput(question.Alias, null, null, question.Type,
            Texts(question.Spanish, question.English), null, question.Required, question.MaxLength,
            question.Options?.Select(option => new FormChoiceInput(option.Alias, null, Texts(option.Spanish, option.English))).ToArray())).ToArray();
        var created = Require(await drafts.CreateAsync(new SaveFormDraftRequest(Guid.CreateVersion7(), Texts("Reporte de incidencia", "Incident report"), Prefix,
            new FormDraftInput(1, "es", Texts("Enviar", "Submit"), fields, ChannelModes: ["conversation"]),
            OfferWhen: "Cuando alguien cuenta un problema o un incidente."), ct), "form-load draft");
        var saved = created.Definition;
        var draft = Draft(saved);
        var check = Require(await checks.CheckAsync(saved.Id, new CheckFormPublicationRequest(saved.Revision, saved.Name, saved.Prefix, draft), ct),
            "form-load publication check");
        if (!check.CanAccept || check.Issues.Count != 0 || check.CheckToken is not { } token)
            throw new InvalidOperationException("Qualification form-load publication was not accepted locally.");
        var receipt = Require(await publications.AcceptAsync(saved.Id, new AcceptFormPublicationRequest(Guid.CreateVersion7(), saved.Revision, token,
            saved.Name, saved.Prefix, draft), ct), "form-load publication");
        if (receipt.State != "Published") throw new InvalidOperationException("Qualification form-load was not published only conversing.");
        return new(saved.Id, receipt.VersionId,
            created.IdentityMap.Fields.ToDictionary(field => field.LocalId, field => field.FieldId, StringComparer.Ordinal),
            created.IdentityMap.Fields.ToDictionary(field => field.LocalId, field => field.Key, StringComparer.Ordinal),
            created.IdentityMap.Choices.ToDictionary(choice => choice.LocalId, choice => choice.ChoiceId, StringComparer.Ordinal));
    }

    // The saved draft as the check and the acceptance take it: every question and option with its identity.
    private static FormDraftInput Draft(FormDefinitionResponse saved) => new(saved.Draft.Format, saved.Draft.Culture, saved.Draft.SubmitLabel,
        [.. saved.Draft.Fields.Select((field, index) => new FormFieldInput("f" + index.ToString(CultureInfo.InvariantCulture), field.FieldId, null,
            field.Type, field.Label, field.Help?.ToDictionary(text => text.Key, text => (string?)text.Value, StringComparer.Ordinal), field.Required,
            field.MaxLength, field.Options?.Select((option, position) => new FormChoiceInput("o" + position.ToString(CultureInfo.InvariantCulture),
                option.ChoiceId, option.Label)).ToArray(),
            field.Source, field.Files, field.Selection, field.Rows, field.Repeated, field.Calculation, field.ShowWhen, field.Toggles, field.Validation,
            field.Receives))],
        saved.Draft.Sections, saved.Draft.AppOnly, saved.Draft.DocumentReading, saved.Draft.ChannelModes);

    private static Dictionary<string, string> Texts(string es, string en) => new(StringComparer.Ordinal) { ["es"] = es, ["en"] = en };
    private static T Require<T>(Result<T> result, string stage) => result.IsSuccess ? result.Value : throw new InvalidOperationException("Qualification " + stage + " failed.");
    private static void Require(Result result, string stage) { if (result.IsFailure) throw new InvalidOperationException("Qualification " + stage + " failed."); }
}
