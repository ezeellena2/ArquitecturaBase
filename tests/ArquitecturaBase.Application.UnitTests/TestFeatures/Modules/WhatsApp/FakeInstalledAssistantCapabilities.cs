using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;
using Role = ArquitecturaBase.Application.Models.Assistant.AssistantCapabilityRole;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

/// <summary>Declarations only. The channel can simulate either owner even in builds that omit its code.</summary>
internal sealed class FakeInstalledAssistantCapabilities(params AssistantCapabilityDefinition[] definitions) : IAssistantCapabilitySource
{
    public static readonly FakeInstalledAssistantCapabilities Forms = new(
        Define("forms.assistant-candidates", 1, Role.RecordCandidates, new(Turn.Person, 10), new(Turn.Operator, 10), new(Turn.DocumentWithRequest, 10)),
        Define("forms.propose-registration", 1, Role.Registration, new(Turn.Person, 20), new(Turn.Operator, 20), new(Turn.DocumentWithRequest, 20), new(Turn.Test, 20)),
        Define("forms.clarify-registration", 1, Role.Clarification, new(Turn.Person, 30), new(Turn.Operator, 30), new(Turn.DocumentWithRequest, 30), new(Turn.Test, 30)),
        Define("forms.missing-request.propose", 1, Role.MissingRequest, new(Turn.Person, 70), new(Turn.Operator, 70), new(Turn.DocumentWithRequest, 70), new(Turn.SpreadsheetWithRequest, 70)),
        Define("forms.catalog-filters.metadata", 1, Role.None, Authoring(80)),
        Define("forms.catalog-filters.propose", 1, Role.Authoring, Authoring(90)),
        Define("forms.authoring.forms", 1, Role.None, Authoring(100)),
        Define("forms.authoring.catalogs", 1, Role.None, Authoring(110)),
        Define("forms.authoring.propose-form", 1, Role.Authoring),
        Define("forms.authoring.propose-form", 2, Role.Authoring, Authoring(120)),
        Define("forms.authoring.propose-catalog", 1, Role.Authoring),
        Define("forms.authoring.propose-catalog", 2, Role.Authoring, Authoring(130)),
        Define("forms.authoring.propose-import", 1, Role.Authoring, Authoring(140)),
        Define("forms.authoring.decline", 1, Role.Authoring, Authoring(150)),
        Define("forms.documents.candidates", 1, Role.DocumentCandidates, new(Turn.DocumentAlone, 10), new(Turn.PhotoAlone, 10),
            new(Turn.DocumentWithRequest, 200), new(Turn.SpreadsheetAlone, 10), new(Turn.SpreadsheetWithRequest, 200)),
        Define("forms.documents.propose-entry", 1, Role.DocumentEntry, new(Turn.DocumentAlone, 20), new(Turn.PhotoAlone, 20), new(Turn.DocumentWithRequest, 210)),
        Define("forms.documents.propose-rows", 1, Role.SpreadsheetRows, new(Turn.SpreadsheetAlone, 20), new(Turn.SpreadsheetWithRequest, 210)),
        Define("forms.suggestion-candidates", 1, Role.None, [new(Turn.AfterCapture, 40)]),
        Define("forms.propose-suggestion", 1, Role.Suggestion, [new(Turn.AfterCapture, 50)]));

    public static readonly FakeInstalledAssistantCapabilities Support = new(
        Define(FakeSupportRequestChannel.Capability.Id, 2, Role.SupportRequest),
        Define(FakeSupportRequestChannel.Capability.Id, FakeSupportRequestChannel.Capability.Version, Role.SupportRequest,
            new(Turn.Person, 190), new(Turn.PhotoAlone, 30), new(Turn.DocumentWithRequest, 190), new(Turn.Test, 60)));

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } = definitions;

    public static Role RoleOf(AssistantCapabilityReference reference) =>
        Forms.Definitions.Concat(Support.Definitions).SingleOrDefault(item => item.Id == reference.Id && item.Version == reference.Version)?.Role
            ?? Role.None;

    private static AssistantConversationOffer[] Authoring(int place) =>
        [new(Turn.Person, place), new(Turn.DocumentWithRequest, place), new(Turn.SpreadsheetWithRequest, place)];

    private static AssistantCapabilityDefinition Define(string id, int version, Role role, params AssistantConversationOffer[] conversation) =>
        new(id, version, AssistantCapabilityKind.Read, "Fictitious installed capability.", "{}", "{}",
            new([], []), new(1024, 1024, 1, 5)) { Role = role, Conversation = conversation };

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        throw new NotSupportedException();
}
