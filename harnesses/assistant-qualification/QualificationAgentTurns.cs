using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;

namespace AssistantQualification;

// A case of channel-agent ready for the dispatch: its own person and conversation, so neither the daily quota nor the history of a case
// reaches another one, and the context the app has to prepare for that person.
internal sealed record AgentSeededCase(QualificationActor Person, Guid ContactId, string ChannelKind);

/// <summary>
/// The business data source of channel-agent: an optional module brings it from its own folder (Modules/ExternalDatabases), so the core
/// names neither the module nor its types. Without it the cases that ask about the data stop the run before the first one.
/// </summary>
internal static partial class QualificationAgentData
{
    /// <summary>The only figure the fictitious source has: what a data question must answer with.</summary>
    public const int Figure = 318;

    static partial void ResolveInstalled(List<string> permissions, ref Func<IServiceProvider, CancellationToken, Task>? seed);

    public static (IReadOnlyList<string> Permissions, Func<IServiceProvider, CancellationToken, Task>? Seed) Installed()
    {
        var permissions = new List<string>();
        Func<IServiceProvider, CancellationToken, Task>? seed = null;
        ResolveInstalled(permissions, ref seed);
        return (permissions, seed);
    }
}

internal static class QualificationAgentTurns
{
    public const string Support = "support";
    public const string Data = "data";
    public const string Authoring = "authoring";
    public static readonly string[] Abilities = [Support, Data, Authoring];
    public static readonly string[] Kinds = ["draft", "exactText", "askButtons", "handoff", "noReply", "registration", "notKnown", "whichForm", "data", "support", "rows", "build"];

    // What each ability adds to who only loads forms. Empty when the module that brings it is not in this build.
    public static IReadOnlyList<string> Permissions(string ability) => ability switch
    {
        Support => QualificationSupportRequests.InstalledSupport().Permissions,
        Data => QualificationAgentData.Installed().Permissions,
        Authoring => [BusinessFormsPermissions.Manage, BusinessFormsPermissions.CatalogsManage],
        _ => throw new InvalidOperationException("Unknown agent ability."),
    };

    public static string RoleName(string ability) => "QualificationAgent-" + ability;

    public static string ChannelKind(AgentCase testCase) => QualificationChannelContexts.AgentKind(testCase.Can.Contains(Support, StringComparer.Ordinal),
        testCase.Can.Contains(Data, StringComparer.Ordinal), testCase.Spreadsheet is not null);

    // Exactly the copy, as the app keeps a sealed context (its JSON): the turn is the one the app would make for this person, or the run stops.
    public static bool IsAppContext(AssistantChannelContext prepared, QualificationActor person, string channelKind) =>
        JsonSerializer.Serialize(prepared, JsonSerializerOptions.Web)
            == JsonSerializer.Serialize(QualificationChannelContexts.Create(person, person.UserId, channelKind), JsonSerializerOptions.Web);

    // Everything one of these cases can offer or preload: the stamps of its evidence.
    public static AssistantCapabilityReference[] Inventory(IEnumerable<AgentCase> cases) =>
        [.. cases.Select(ChannelKind).Distinct(StringComparer.Ordinal)
            .Select(kind => QualificationChannelContexts.Create(new(Guid.Empty, "inventory", "es", "fictitious"), Guid.Empty, kind))
            .SelectMany(context => context.AllowedCapabilities.Concat(context.PreloadedCapabilities ?? [])).Distinct()];
}

// channel-agent only: before each case, its person with the roles of what the case says they can do, their linked conversation in Assistant
// mode and the message, written with the Domain factories in the isolated database as WhatsApp leaves them when it arrives.
internal sealed class QualificationAgentTurnSeed(ApplicationDbContext db, IUnitOfWork unitOfWork, IUserRepository users, IRoleRepository roles,
    IStructuredAttachmentReader attachments, IPrivateFileStore files, TimeProvider clock)
{
    // With an agent the dispatch waits until the person stops writing, so the message arrived a while ago.
    private static readonly TimeSpan Quiet = WhatsAppAssistantAgentLimits.BurstQuiet + TimeSpan.FromSeconds(30);

    public async Task CreateRolesAsync(IReadOnlyCollection<AgentCase> cases, CancellationToken ct)
    {
        var abilities = QualificationAgentTurns.Abilities.Where(ability => cases.Any(item => item.Can.Contains(ability, StringComparer.Ordinal)))
            .Select(ability => (Ability: ability, Permissions: QualificationAgentTurns.Permissions(ability))).ToArray();
        if (abilities.Any(item => item.Permissions.Count == 0))
            throw new InvalidOperationException("A module the agent cases need is not installed in this build.");
        Require(await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            foreach (var (ability, permissions) in abilities)
                await roles.CreateAsync(QualificationAgentTurns.RoleName(ability), "Fictitious agent qualification role", [.. permissions], token);
            return Result.Success();
        }, CommitPolicy.OnSuccess, ct), "agent roles");
    }

    public async Task<AgentSeededCase> PrepareAsync(AgentCase testCase, int ordinal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        var bytes = testCase.Spreadsheet is { } attached ? await QualificationSpreadsheets.ReadAsync(attached, ct) : null;
        // Prepared to load its rows, as WhatsAppSpreadsheetPreparationPolicy does for who can load while some form reads documents.
        var sheet = bytes is null ? null : (await attachments.PrepareRowsAsync(bytes, testCase.Spreadsheet!.FileName, ct)).Spreadsheet
            ?? throw new InvalidOperationException("Public spreadsheet fixture is not readable.");
        AgentSeededCase? seeded = null;
        Require(await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            var suffix = ordinal.ToString("000", CultureInfo.InvariantCulture);
            var phone = "+5493515552" + suffix;
            var person = await users.CreateAsync(Email.Create($"agent-case-{suffix}@example.invalid").Value, PhoneNumber.Create(phone).Value, true,
                "Agent customer " + suffix, testCase.Culture, token);
            await users.SetRolesAsync(person.Id, ["QualificationSubject", .. testCase.Can.Select(QualificationAgentTurns.RoleName)], token);
            var occurredAtUtc = clock.GetUtcNow().UtcDateTime - Quiet;
            var contact = WhatsAppContact.Create(phone[1..], "qualification-agent." + person.Id.ToString("N"), "Fictitious person", occurredAtUtc);
            contact.LinkUser(person.Id);
            contact.ChangeMode(WhatsAppConversationMode.Assistant, null, occurredAtUtc);
            var message = WhatsAppMessage.Inbound(contact.Id, "wamid.qualification." + Guid.CreateVersion7().ToString("N"),
                sheet is null ? WhatsAppMessageKind.Text : WhatsAppMessageKind.Spreadsheet, testCase.Question, null, occurredAtUtc);
            message.Classify(WhatsAppMessagePurpose.Business);
            if (sheet is not null)
            {
                var key = QualificationSpreadsheets.ChannelKey(message.Id, sheet.Kind);
                await using var content = new MemoryStream(bytes!, writable: false);
                if (!await files.WriteOnceAsync(key, content, sheet.MediaType, token)
                    || !message.SetSpreadsheetDescriptor(suffix, sheet.MediaType, testCase.Spreadsheet!.Sha256, testCase.Spreadsheet.FileName))
                    throw new InvalidOperationException("Qualification agent spreadsheet was not stored.");
                var stored = message.StoreSpreadsheet(key, bytes!.LongLength, testCase.Spreadsheet.Sha256, JsonSerializer.Serialize(sheet, JsonSerializerOptions.Web));
                if (stored.IsFailure) return stored;
            }

            message.SetInboundSequence(contact.RegisterInboundMessage());
            message.MarkProcessed(occurredAtUtc);
            contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, occurredAtUtc);
            db.Set<WhatsAppContact>().Add(contact);
            db.Set<WhatsAppMessage>().Add(message);
            seeded = new(new(person.Id, "agent-case-" + suffix, testCase.Culture, "QualificationSubject"), contact.Id, QualificationAgentTurns.ChannelKind(testCase));
            return Result.Success();
        }, CommitPolicy.OnSuccess, ct), "agent case");
        return seeded ?? throw new InvalidOperationException("Qualification agent case was not seeded.");
    }

    private static void Require(Result result, string stage)
    {
        if (result.IsFailure) throw new InvalidOperationException("Qualification " + stage + " seed failed.");
    }
}
