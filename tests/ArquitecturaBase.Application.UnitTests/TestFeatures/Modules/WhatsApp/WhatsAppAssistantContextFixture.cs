using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class WhatsAppAssistantContextFixture
{
    public static readonly DateTimeOffset Now = new(2026,10,17,15,0,0,TimeSpan.Zero);
    // General automatic turn with forms installed, without a saved agent or support.
    public static readonly AssistantCapabilityReference[] GeneralCapabilities =
    [
        new("forms.assistant-candidates", 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1),
        new("whatsapp.offered-forms", 1), new("whatsapp.no-reply", 1), new("whatsapp.decline-form", 1),
        new("forms.missing-request.propose", 1), new("forms.catalog-filters.metadata", 1), new("forms.catalog-filters.propose", 1),
        new("forms.authoring.forms", 1), new("forms.authoring.catalogs", 1), new("forms.authoring.propose-form", 2),
        new("forms.authoring.propose-catalog", 2), new("forms.authoring.propose-import", 1), new("forms.authoring.decline", 1)
    ];

    public FakeTimeProvider Clock { get; } = new(Now);
    public InMemoryUserAccounts Users { get; } = new();
    public FakePermissionService Permissions { get; } = new();
    public FakeCurrentUser Current { get; } = new();
    public FakeSystemSettingsReader Settings { get; } = new();
    public UserAccount Subject { get; }
    public UserAccount Operator { get; }
    public WhatsAppContact Contact { get; } = WhatsAppContact.Create("5493413654813",null,"Fictitious assistant contact",Now.UtcDateTime);
    public IWhatsAppFormRecipientReader Recipients { get; }
    public WhatsAppAssistantAccessPolicy Policy { get; }
    public FakeWhatsAppAssistantAgentReader Agents { get; } = new();
    /// <summary>The saved agent and the owners installed with WhatsApp (B5): Formularios by default; a test without it passes none.</summary>
    public WhatsAppAssistantCapabilityPolicy Capabilities { get; }
    public List<IAssistantCapabilitySource> Sources { get; } = [];
    /// <summary>The confirmed facts of the business, none unless the test loads them.</summary>
    public BusinessFacts Knowledge { get; } = new();
    /// <summary>The support owner, not installed unless the test turns it on (or gives its own).</summary>
    public FakeSupportRequestChannel Support { get; } = new();
    /// <summary>CO4-B: the fixed texts with what this account can use, for the forms the test gives.</summary>
    public WhatsAppAssistantCannotHelpPolicy CannotHelp(IStructuredFormSource? forms = null, IWhatsAppAssistantAgentReader? agents = null) =>
        new(agents ?? Agents, forms ?? new FakeAssistantForms(), Knowledge, Capabilities);
    public WhatsAppAssistantContextFixture(bool withForms = true, ISupportRequestChannel? support = null)
    {
        Subject = Users.AddUser("assistant-subject@example.test",phoneNumber:"+5493413654813");
        Operator = Users.AddUser("assistant-operator@example.test");
        Contact.LinkUser(Subject.Id); Current.UserId = Operator.Id;
        Permissions.Permissions[Operator.Id] = [WhatsAppPermissions.Read,WhatsAppPermissions.Send];
        Settings.Presentation = Settings.Presentation with { DefaultTimeZoneId = "America/New_York" };
        Recipients = new Recipient(this);
        if (withForms) Sources.Add(new FakeInstalledAssistantCapabilities(FakeInstalledAssistantCapabilities.Forms));
        // Removing an optional owner from Sources leaves the channel and its independent support double in place.
        var declared = Sources.Append(new WhatsAppAssistantCapabilitySource(null!))
            .Append(new WhatsAppAssistantAgentCapabilitySource(Agents, Knowledge, null!, null!, Clock))
            .Append(new FakeInstalledAssistantCapabilities(FakeSupportRequestChannel.Capability));
        Capabilities = new(Agents, declared, support ?? Support, Permissions);
        Policy = new(Users,Permissions,Current,Recipients,
            new WhatsAppFormActionPolicy(Users,new FakePhoneNumberParser(),new FakeWhatsAppAvailability(true,true),Clock),Settings,Clock,Capabilities);
    }
    public sealed class BusinessFacts : IBusinessKnowledgeSource
    {
        public List<BusinessKnowledgeFact> Facts { get; } = [];
        public Task<BusinessKnowledge> ReadAsync(string culture, CancellationToken ct) => Task.FromResult(new BusinessKnowledge(
            BusinessKnowledgeAvailability.Available, 1, [new(BusinessKnowledgeSectionKey.Hours,
                Facts.Count == 0 ? BusinessKnowledgeSectionState.Empty : BusinessKnowledgeSectionState.Loaded, Facts.ToArray())], 0));
    }
    private sealed class Recipient(WhatsAppAssistantContextFixture host) : IWhatsAppFormRecipientReader
    {
        public async Task<WhatsAppFormRecipientRow?> FindAsync(Guid id,CancellationToken ct)
        {
            if(id!=host.Contact.Id) return null;
            var account=host.Contact.UserId is {} userId ? await host.Users.FindByIdAsync(userId,ct) : null;
            return new(host.Contact.Id,host.Contact.LinkRevision,host.Contact.WaId,host.Contact.UserIdentifier,account?.Id,account?.DisplayName,account?.Email,
                account?.IsActive??false,account?.Culture,"account-revision","roles-revision");
        }
    }
}
