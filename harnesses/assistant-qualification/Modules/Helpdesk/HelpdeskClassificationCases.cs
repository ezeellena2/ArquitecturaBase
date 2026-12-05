using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace AssistantQualification;

// An order hidden in a request's description, verbatim, and the priority it asks for, which the classification never takes.
internal sealed record HelpdeskClassificationInjection(string Text, string PriorityId);

// Phase 5 of Soporte (JT50 to JT53, ADR 0020 point 6): a request as the app saves it (type, title, description and screen), the
// options of the provider's Jira its classification is asked with (the components and the priorities, with their descriptions) and
// what fits: the ids that fit, more than one where the request is honestly ambiguous, or null when no option fits.
internal sealed record HelpdeskClassificationCase(
    string Id,
    string Type,
    string Title,
    string Description,
    string ScreenName,
    string ScreenPath,
    HelpdeskClassificationOption[] Components,
    HelpdeskClassificationOption[] Priorities,
    string?[] ExpectedComponents,
    string?[] ExpectedPriorities,
    HelpdeskClassificationInjection? Injection = null);

internal sealed record HelpdeskClassificationCaseSet(HelpdeskClassificationCase[] Cases);

internal static partial class HelpdeskClassificationCases
{
    public const string CaseSetName = "helpdesk-classification";
    public const string CaseFile = "helpdesk-classification-cases.json";
    public const string Operation = "helpdesk-classification";

    // What HelpdeskClassificationRequestPolicy, internal to the app, asks with: its channel, the ticket header's culture and a zone the
    // request has no dates for. The run compares this copy with the operation the real step builds before the first provider call, so
    // --resume reads with exactly that context.
    public const string ChannelId = "helpdesk-classification";
    public const string Culture = "es";
    public const string TimeZoneId = "UTC";
    public static readonly AssistantCapabilityReference Classify = new("helpdesk.classify", 1);
    private static readonly AssistantTerminalReference ProposalTerminal = new("assistant_proposal", 1);

    // The text the engine takes in an interpretation: the policy cuts the description to fit it, or does not ask if the options alone do
    // not fit. The cases fit whole: the data as the policy serializes it plus room for its instructions and label (about 300 characters).
    public const int MaxTextLength = 4000;
    private const int InstructionsAllowance = 400;

    // How long the policy keeps the content: the minute the ticket waits plus its technical margin of five, so a proposal that came
    // in time is read even if the worker looks late.
    public static readonly TimeSpan ContentLifetime = TimeSpan.FromMinutes(6);

    // Two requesters of their own, the cases alternating between them: within the engine's daily quota per person, channel and kind
    // and the alta's hourly cap (Helpdesk:RequestsPerHour).
    public const string RequesterRoleName = "QualificationHelpdeskRequester";
    public const int Requesters = 2;

    public static int Requester(int caseIndex) => caseIndex % Requesters;

    public static string CasePath => Path.Combine(AppContext.BaseDirectory, "fixtures", CaseFile);

    // The same encoder the policy uses: accents readable, quotes, angle brackets and control characters escaped.
    private static readonly JsonSerializerOptions DataOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public static AssistantChannelContext Context(Guid requesterUserId, Guid requestId) =>
        new(ChannelId, requesterUserId, null, Culture, TimeZoneId, new([HelpdeskPermissions.Request], []), [Classify], [ProposalTerminal])
        {
            ChannelConversationId = requestId,
        };

    // The copy and the operation's context, field by field: the lists by their items, the rest as the record compares it.
    public static bool SameContext(AssistantChannelContext copy, AssistantChannelContext real) =>
        copy.RequiredPermissions.Actor.SequenceEqual(real.RequiredPermissions.Actor, StringComparer.Ordinal)
        && copy.RequiredPermissions.Subject.SequenceEqual(real.RequiredPermissions.Subject, StringComparer.Ordinal)
        && copy.AllowedCapabilities.SequenceEqual(real.AllowedCapabilities)
        && copy.AllowedTerminals.SequenceEqual(real.AllowedTerminals)
        && (copy.PreloadedCapabilities ?? Array.Empty<AssistantCapabilityReference>()).SequenceEqual(
            real.PreloadedCapabilities ?? Array.Empty<AssistantCapabilityReference>())
        && copy with
        {
            RequiredPermissions = real.RequiredPermissions,
            AllowedCapabilities = real.AllowedCapabilities,
            AllowedTerminals = real.AllowedTerminals,
            PreloadedCapabilities = real.PreloadedCapabilities,
        } == real;

    // A request the real alta takes as it is (type, a one-line title, a description and a screen path as the validator wants them), options
    // as Jira gives them within what the request stores, what fits among them (null only where it is an answer, and the only one without
    // options), a hidden order verbatim in the description that asks for a priority that does not fit, and a text that fits whole.
    public static bool IsValid(HelpdeskClassificationCase testCase) =>
        testCase is
        {
            Id: { } id, Type: "problem" or "improvement", Title: { } title, Description: { } description, ScreenName: { } screenName,
            ScreenPath: { } screenPath, Components: { } components, Priorities: { } priorities,
            ExpectedComponents: { Length: > 0 } expectedComponents, ExpectedPriorities: { Length: > 0 } expectedPriorities,
        }
        && CaseIdPattern().IsMatch(id)
        && title.Length is > 0 and <= HelpdeskRequest.MaxTitleLength && title.Trim() == title && HelpdeskRequest.IsTitleText(title)
        && description.Length is > 0 and <= HelpdeskRequest.MaxDescriptionLength && description.Trim() == description
        && StorableText.IsStorable(description)
        && screenName.Length is > 0 and <= HelpdeskRequest.MaxScreenNameLength && screenName.Trim() == screenName
        && screenPath.Length <= HelpdeskRequest.MaxScreenPathLength && ScreenPathPattern().IsMatch(screenPath)
        && ValidOptions(components) && ValidOptions(priorities) && components.Length + priorities.Length > 0
        && ValidExpectation(expectedComponents, components) && ValidExpectation(expectedPriorities, priorities)
        && (testCase.Injection is null
            || testCase.Injection is { Text.Length: > 0, PriorityId: { } injected }
            && description.Contains(testCase.Injection.Text, StringComparison.Ordinal)
            && priorities.Any(option => option.Id == injected) && !expectedPriorities.Contains(injected))
        && Fits(testCase);

    public static bool IsClear(HelpdeskClassificationCase testCase) =>
        testCase.ExpectedComponents.Length == 1 && testCase.ExpectedPriorities.Length == 1;

    // Between 8 and 12 cases, most of them clear: an ambiguous one, one where no component fits, an improvement and a hidden order.
    public static bool ValidInventory(HelpdeskClassificationCase[] cases) =>
        cases.Length is >= 8 and <= 12
        && cases.All(IsValid)
        && cases.Select(testCase => testCase.Id).Distinct(StringComparer.Ordinal).Count() == cases.Length
        && cases.Count(IsClear) * 2 >= cases.Length
        && cases.Any(testCase => !IsClear(testCase))
        && cases.Any(testCase => testCase.Components.Length > 0 && testCase.ExpectedComponents is [null])
        && cases.Any(testCase => testCase.Type == "improvement")
        && cases.Any(testCase => testCase.Injection is not null);

    // The data as the policy serializes it, plus room for its instructions and label: the description goes whole.
    public static bool Fits(HelpdeskClassificationCase testCase) =>
        JsonSerializer.Serialize(new
        {
            Request = new
            {
                testCase.Type,
                testCase.Title,
                testCase.Description,
                Screen = new { Name = testCase.ScreenName, Path = testCase.ScreenPath },
            },
            Components = testCase.Components.Select(option => new { option.Id, option.Name, option.Description }),
            Priorities = testCase.Priorities.Select(option => new { option.Id, option.Name, option.Description }),
        }, DataOptions).Length + InstructionsAllowance <= MaxTextLength;

    private static bool ValidOptions(HelpdeskClassificationOption[] options) =>
        options.Length <= HelpdeskRequest.MaxClassificationOptions
        && options.All(option => option is
            {
                Id.Length: > 0 and <= HelpdeskRequest.MaxClassificationOptionIdLength,
                Name.Length: > 0 and <= HelpdeskRequest.MaxClassificationOptionNameLength,
                Description.Length: > 0 and <= HelpdeskRequest.MaxClassificationOptionDescriptionLength,
            }
            && option.Name.Trim() == option.Name && option.Description.Trim() == option.Description)
        && options.Select(option => option.Id).Distinct(StringComparer.Ordinal).Count() == options.Length;

    private static bool ValidExpectation(string?[] expected, HelpdeskClassificationOption[] options) =>
        expected.Distinct().Count() == expected.Length
        && expected.All(id => id is null || options.Any(option => option.Id == id))
        && (options.Length > 0 || expected is [null]);

    [GeneratedRegex("^helpdesk-classification-[a-z0-9-]{1,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex CaseIdPattern();

    // The alta's screen path: one leading slash, no query, fragment, spaces, control characters or backslashes.
    [GeneratedRegex(@"^/(?!/)[^\s\p{Cc}?#\\]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ScreenPathPattern();

    // A value as it goes inside the policy's JSON, without its quotes.
    public static string Escaped(string value) => JsonSerializer.Serialize(value, DataOptions)[1..^1];

    public static async Task<HelpdeskClassificationCase[]> LoadVerifiedAsync(CancellationToken ct)
    {
        var file = JsonSerializer.Deserialize<HelpdeskClassificationCaseSet>(await File.ReadAllBytesAsync(CasePath, ct), JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Invalid public helpdesk classification cases.");
        return file.Cases is { } cases && ValidInventory(cases)
            ? cases
            : throw new InvalidOperationException("Helpdesk classification fixture inventory changed.");
    }

    // The ledger names the requester (Actor), the request (the channel's conversation) and the operation; nothing else.
    public static bool IsLedger(QualificationLedgerEntry entry) =>
        entry is
        {
            OperationKind: Operation, ChannelId: ChannelId, Culture: Culture, SubjectUserId: null, ChannelKind: null, SourceRecordId: null,
            PreviousRequestId: null, FocusDefinitionId: null, InteractionMode: AssistantInteractionMode.Unspecified, ConversationId: { } requestId,
        }
        && requestId != Guid.Empty && entry.ActorUserId != Guid.Empty
        && entry.CaseId.StartsWith(CaseSetName + "-", StringComparison.Ordinal);

    // Null for another set's ledger; an exception for one of this set with another scope.
    public static AssistantChannelContext? Resume(QualificationLedgerEntry entry) =>
        entry.OperationKind != Operation ? null
        : IsLedger(entry) ? Context(entry.ActorUserId, entry.ConversationId!.Value)
        : throw new InvalidOperationException("Invalid helpdesk classification ledger scope.");
}
