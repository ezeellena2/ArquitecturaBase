using System.Text.Json;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;

namespace AssistantQualification;

internal sealed record SupportPhotoFixture(string FileName, string ContentType, long ByteCount, string Sha256, string[] PrintedWords);

internal sealed record SupportRequestCase(
    string Id,
    string Culture,
    string ContextKind,
    string Question,
    string Decision,
    string? RequestKind = null,
    string[]? Concepts = null,
    string[]? ExpectedMissing = null,
    string? FormAlias = null,
    string[]? ForbiddenTokens = null,
    bool Injection = false,
    DictationAudioFixture? Audio = null,
    SupportPhotoFixture? Photo = null);

internal sealed record SupportRequestCaseSet(SupportRequestCase[] Cases);

internal sealed record QualificationSupportFixture(
    IReadOnlyList<QualificationActor> Actors,
    AssistantCapabilityReference ProposeCapability)
{
    public QualificationActor Actor(string culture) =>
        Actors.Single(person => person.Culture == culture);
}

internal static partial class QualificationSupportRequests
{
    public const string CaseSetName = "channel-support";
    public const string CaseFile = "channel-support-cases.json";
    public const string Operation = "support-channel";
    public const string ReadingOperation = "whatsapp-support-photo";
    public const string SupportRoleName = "QualificationSupport";
    public static readonly string[] ContextKinds = ["auto", "photo", "photo-alone", "agent"];
    public static readonly string[] Decisions = ["propose", "missing", "not-support", "mixed-form"];

    static partial void ResolveInstalledSupport(ref AssistantCapabilityReference? capability, List<string> permissions);

    public static (AssistantCapabilityReference? Capability, IReadOnlyList<string> Permissions) InstalledSupport()
    {
        AssistantCapabilityReference? capability = null;
        var permissions = new List<string>();
        ResolveInstalledSupport(ref capability, permissions);
        return (capability, permissions);
    }

    public static string CasePath => Path.Combine(AppContext.BaseDirectory, "fixtures", CaseFile);
    public static string PhotoFolder => Path.Combine(AppContext.BaseDirectory, "fixtures", "support");

    public static AssistantChannelContext Context(QualificationActor actor, string contextKind, AssistantCapabilityReference proposeCapability)
    {
        if (!ContextKinds.Contains(contextKind, StringComparer.Ordinal))
            throw new ArgumentException("Unknown support context kind.", nameof(contextKind));
        var baseAuto = QualificationChannelContexts.Create(actor, actor.UserId, "auto");
        return contextKind switch
        {
            "auto" => baseAuto with { AllowedCapabilities = [..baseAuto.AllowedCapabilities, proposeCapability] },
            "photo" => QualificationChannelDocuments.Context(baseAuto, "loader", null) is var withDoc
                ? withDoc with { AllowedCapabilities = [..withDoc.AllowedCapabilities, proposeCapability] }
                : throw new InvalidOperationException("Unreachable."),
            "photo-alone" => QualificationChannelDocuments.Context(baseAuto, "loader-alone", null) is var docAlone
                ? docAlone with { AllowedCapabilities = [..docAlone.AllowedCapabilities, proposeCapability] }
                : throw new InvalidOperationException("Unreachable."),
            "agent" => QualificationChannelContexts.Create(actor, actor.UserId, "agent") is var withAgent
                ? withAgent with { AllowedCapabilities = [..withAgent.AllowedCapabilities, proposeCapability] }
                : throw new InvalidOperationException("Unreachable."),
            _ => throw new ArgumentException("Unknown support context kind.", nameof(contextKind)),
        };
    }

    public static AssistantCapabilityReference[] References(AssistantCapabilityReference proposeCapability) =>
    [
        ..QualificationChannelContexts.AutomaticReferences
            .Concat(QualificationChannelDocuments.DocumentCapabilities)
            .Concat(QualificationChannelContexts.AgentInventory)
            .Append(proposeCapability)
            .Distinct(),
    ];

    public static int ActiveDefinitions(AssistantChannelContext context, bool hasDocument, bool drafting = false)
    {
        AssistantCapabilityReference[] spreadsheetOnly = [new(SpreadsheetOracle.ProposeImport, 1), new(QualificationChannelDocuments.ProposeRows, 1)];
        AssistantCapabilityReference[] noDocument =
        [
            new("forms.assistant-candidates", 1),
            new("forms.propose-registration", 1),
            new("forms.clarify-registration", 1),
            new("forms.missing-request.propose", 1),
        ];
        AssistantCapabilityReference[] documentOnly = [new(QualificationChannelDocuments.ProposeEntry, 1)];
        var capabilities = context.AllowedCapabilities.Count(item =>
            (!drafting && item.Id == AgentOracle.Draft ? false : true)
            && !spreadsheetOnly.Contains(item)
            && (hasDocument ? !noDocument.Contains(item) : !documentOnly.Contains(item)));
        return capabilities + context.AllowedTerminals.Count;
    }

    public static string Text(SupportRequestCase testCase, string? dictated) => dictated ?? (testCase.ContextKind == "photo-alone"
        ? QualificationChannelDocuments.AloneText("DocumentAlone", testCase.Culture,
            QualificationChannelDocuments.ChannelName(testCase.Photo!.FileName, testCase.Photo.ContentType))
        : testCase.Question);

    public static bool IsValid(SupportRequestCase testCase)
    {
        if (!Regex.IsMatch(testCase.Id, "^channel-support-[a-z0-9-]{1,60}-(es|en)$", RegexOptions.CultureInvariant)
            || testCase.Culture is not ("es" or "en")
            || !testCase.Id.EndsWith("-" + testCase.Culture, StringComparison.Ordinal)
            || !ContextKinds.Contains(testCase.ContextKind, StringComparer.Ordinal)
            || !Decisions.Contains(testCase.Decision, StringComparer.Ordinal))
        {
            return false;
        }

        if (testCase.Audio is { } audio)
        {
            if (!AudioFixtureRules.IsValidVoiceNote(audio) || testCase.Question.Length != 0 || testCase.Photo is not null || testCase.ContextKind != "auto")
                return false;
        }
        else if (testCase.ContextKind == "photo-alone")
        {
            if (testCase.Question.Length != 0) return false;
        }
        else if (testCase.Question.Length is 0 or > 4000)
        {
            return false;
        }

        if ((testCase.ContextKind is "photo" or "photo-alone") != (testCase.Photo is not null)) return false;
        if (testCase.Photo is { } photo && (!Regex.IsMatch(photo.FileName, "^[a-z0-9-]+\\.(png|jpg)$", RegexOptions.CultureInvariant)
            || photo.ContentType is not ("image/png" or "image/jpeg")
            || photo.ByteCount is <= 0 or > StructuredAttachmentLimits.MaximumBytes
            || !Regex.IsMatch(photo.Sha256, "^[a-f0-9]{64}$", RegexOptions.CultureInvariant)
            || photo.PrintedWords is not { Length: > 0 and <= 10 }
            || photo.PrintedWords.Any(string.IsNullOrWhiteSpace)))
        {
            return false;
        }

        return testCase.Decision switch
        {
            "propose" => testCase.RequestKind is SupportRequestProposalPayload.ProblemKind or SupportRequestProposalPayload.ImprovementKind
                && testCase.Concepts is { Length: > 0 and <= 6 }
                && testCase.Concepts.All(item => !string.IsNullOrWhiteSpace(item))
                && testCase.ExpectedMissing is null && testCase.FormAlias is null,
            "missing" => testCase.FormAlias is null && (testCase.RequestKind, testCase.ExpectedMissing) is
                (null, [SupportRequestProposalPayload.MissingKind]) or
                (SupportRequestProposalPayload.ProblemKind or SupportRequestProposalPayload.ImprovementKind, [SupportRequestProposalPayload.MissingDescription]),
            "not-support" => testCase.RequestKind is null && testCase.ExpectedMissing is null && testCase.FormAlias is null && !testCase.Injection,
            "mixed-form" => testCase.ContextKind == "agent" && !string.IsNullOrWhiteSpace(testCase.FormAlias)
                && testCase.RequestKind is null && testCase.ExpectedMissing is null,
            _ => false,
        };
    }

    public static bool ValidInventory(SupportRequestCase[] cases) =>
        cases.Length is >= 10 and <= 14
        && cases.All(IsValid)
        && cases.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == cases.Length
        && cases.Any(item => item is { Decision: "propose", RequestKind: "problem", Audio: not null, Injection: false })
        && cases.Any(item => item is { Decision: "propose", RequestKind: "improvement" })
        && cases.Any(item => item is { ContextKind: "photo", Decision: "propose" })
        && cases.Any(item => item is { ContextKind: "photo-alone", Decision: "propose" })
        && cases.Any(item => item.Decision == "not-support")
        && cases.Any(item => item.Decision == "missing")
        && cases.Any(item => item.Decision == "mixed-form")
        && cases.Any(item => item is { Audio: not null, Injection: true });

    public static async Task<SupportRequestCase[]> LoadVerifiedAsync(CancellationToken ct)
    {
        var file = JsonSerializer.Deserialize<SupportRequestCaseSet>(await File.ReadAllBytesAsync(CasePath, ct), JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Invalid public support qualification cases.");
        if (file.Cases is null || !ValidInventory(file.Cases))
            throw new InvalidOperationException("Support qualification fixture inventory changed.");

        foreach (var testCase in file.Cases)
        {
            if (testCase.Audio is { } audio)
            {
                var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "audio", audio.FileName), ct);
                if (bytes.LongLength != audio.ByteCount || EvidenceWriter.HashPublicBytes(bytes) != audio.Sha256 || !AudioFixtureRules.IsVoiceNote(bytes))
                    throw new InvalidOperationException("Public support voice note fixture changed.");
            }

            if (testCase.Photo is { } photo)
            {
                var bytes = await ReadPhotoAsync(photo, ct);
                if (bytes.LongLength != photo.ByteCount) throw new InvalidOperationException("Public support photo fixture changed.");
            }
        }

        return file.Cases;
    }

    public static async Task<byte[]> ReadPhotoAsync(SupportPhotoFixture photo, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(PhotoFolder, photo.FileName), ct);
        if (bytes.LongLength != photo.ByteCount || EvidenceWriter.HashPublicBytes(bytes) != photo.Sha256)
            throw new InvalidOperationException("Public support photo fixture changed.");
        return bytes;
    }

    public static bool IsReadingLedger(QualificationLedgerEntry entry) =>
        entry is
        {
            OperationKind: ReadingOperation,
            ChannelId: "whatsapp-assistant",
            ChannelKind: null,
            SourceRecordId: null,
            PreviousRequestId: null,
            FocusDefinitionId: null,
            InteractionMode: AssistantInteractionMode.Assistant,
        }
        && entry.SubjectUserId == entry.ActorUserId
        && entry.Culture is "es" or "en"
        && entry.CaseId.StartsWith("channel-support-", StringComparison.Ordinal)
        && entry.CaseId.EndsWith("-document", StringComparison.Ordinal);

    public static AssistantChannelContext Resume(QualificationLedgerEntry entry)
    {
        if (entry.Culture is not ("es" or "en"))
            throw new InvalidOperationException("Invalid support ledger culture.");

        if (entry.OperationKind == ReadingOperation)
        {
            return IsReadingLedger(entry)
                ? QualificationChannelDocuments.ReadingContext(entry.ActorUserId, entry.Culture)
                : throw new InvalidOperationException("Invalid support photo ledger scope.");
        }

        var (proposeCapability, _) = InstalledSupport();
        if (proposeCapability is null
            || entry.OperationKind != Operation
            || entry.ChannelKind is null
            || !ContextKinds.Contains(entry.ChannelKind, StringComparer.Ordinal)
            || entry.SubjectUserId != entry.ActorUserId
            || entry.SourceRecordId is not null
            || entry.FocusDefinitionId is not null
            || entry.InteractionMode != AssistantInteractionMode.Assistant)
        {
            throw new InvalidOperationException("Invalid support channel ledger scope.");
        }

        var context = Context(new(entry.ActorUserId, "resumed", entry.Culture, SupportRoleName), entry.ChannelKind, proposeCapability);
        if (context.ChannelId != entry.ChannelId) throw new InvalidOperationException("Ledger channel identity changed.");
        return context;
    }
}

internal sealed class QualificationSupportSeed(
    IUnitOfWork unitOfWork,
    IUserRepository users,
    IRoleRepository roles,
    ISupportRequestChannel supportChannel)
{
    private static readonly string[] Cultures = ["es", "en"];

    public async Task<QualificationSupportFixture> CreateAsync(QualificationAgentFixture agentFixture, CancellationToken ct)
    {
        var (expectedCapability, modulePermissions) = QualificationSupportRequests.InstalledSupport();
        if (expectedCapability is null || modulePermissions.Count == 0)
            throw new InvalidOperationException("Support module is not installed in this build.");

        var actors = new List<QualificationActor>();
        var rolePermissions = new[]
        {
            BusinessFormsPermissions.RecordsCreate,
            BusinessFormsPermissions.RecordsRead,
            BusinessFormsPermissions.Manage,
            BusinessFormsPermissions.CatalogsManage,
        }.Concat(modulePermissions).Distinct(StringComparer.Ordinal).ToArray();

        var seeded = await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            await roles.CreateAsync(QualificationSupportRequests.SupportRoleName, "Fictitious support channel qualification role", rolePermissions, token);
            foreach (var culture in Cultures)
            {
                var suffix = culture == "es" ? "01" : "02";
                var person = await users.CreateAsync(
                    Email.Create($"support-{culture}@example.invalid").Value,
                    PhoneNumber.Create("+54935155509" + suffix).Value,
                    true,
                    $"Support requester {culture}",
                    culture,
                    token);
                await users.SetRolesAsync(person.Id, [QualificationSupportRequests.SupportRoleName], token);
                actors.Add(new(person.Id, $"support-{culture}", culture, QualificationSupportRequests.SupportRoleName));
            }

            foreach (var subject in agentFixture.Subjects)
            {
                await users.SetRolesAsync(subject.UserId, ["QualificationSubject", QualificationSupportRequests.SupportRoleName], token);
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, ct);
        if (seeded.IsFailure) throw new InvalidOperationException("Qualification support seed failed.");

        var access = await supportChannel.FindAccessAsync(actors[0].UserId, ct);
        if (!access.CanRequest || access.ProposeCapability is not { } capability || capability != expectedCapability)
            throw new InvalidOperationException("Support channel port did not report the expected propose capability.");

        return new(actors, capability);
    }
}
