using ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

internal sealed record WhatsAppAssistantContact(Guid RecipientId, Guid ContactId, Guid SourceMessageId);

internal sealed class WhatsAppAssistantScenario : IAsyncDisposable
{
    public WebApplicationFactory<Program> Host { get; }
    public FakeTimeProvider Clock { get; }
    public WhatsAppAssistantOperationsDouble Operations { get; } = new();
    public WhatsAppAssistantFormSource Forms { get; } = new();
    public ActionCloudTransport Cloud { get; } = new();
    public Guid FirstOperator { get; private set; }
    public Guid SecondOperator { get; private set; }
    public Guid RestrictedOperator { get; private set; }
    public Guid ReadOnlyOperator { get; private set; }
    private readonly string? ownedDatabase;
    private WhatsAppAssistantScenario(ApiFactory factory, bool sharedDatabase = false, Action<IWebHostBuilder>? configure = null, bool realForms = false, bool realEngine = false)
    {
        Clock = sharedDatabase ? factory.Clock : new(factory.Clock.GetUtcNow());
        var flowProvider = new CapturingFlowProvider(Clock);
        ownedDatabase = sharedDatabase ? null : factory.NewDatabaseConnectionString("assistant_http");
        var connection = ownedDatabase ?? factory.ConnectionString;
        Host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:WabaId", "222").ConfigureTestServices(services =>
            {
                if (!realEngine) services.Replace(ServiceDescriptor.Singleton<IAssistantOperations>(Operations));
                if (!realForms) services.Replace(ServiceDescriptor.Singleton<IStructuredFormSource>(Forms));
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(flowProvider));
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppCloudClient>(Cloud));
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
                // Redis lease TTLs use real time, independently of the functional clock.
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppDispatchCoordinator>(provider =>
                    ActivatorUtilities.CreateInstance<WhatsAppDispatchCoordinator>(provider, TimeProvider.System)));
            });
            configure?.Invoke(builder);
        });
    }
    public static async Task<WhatsAppAssistantScenario> CreateAsync(ApiFactory factory, CancellationToken ct, Action<IWebHostBuilder>? configure = null,
        bool withLocation = false, bool optionalLocation = false, bool sharedQuestions = false, bool fileQuestion = false, bool realForms = false, bool realEngine = false)
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");
        var scenario = new WhatsAppAssistantScenario(factory, configure: configure, realForms: realForms, realEngine: realEngine);
        scenario.Forms.WithLocation = withLocation || optionalLocation;
        scenario.Forms.LocationOptional = optionalLocation;
        scenario.Forms.SharedQuestions = sharedQuestions;
        scenario.Forms.FileQuestion = fileQuestion;
        await scenario.InitializeAsync([], ct, realForms);
        return scenario;
    }
    public static async Task<WhatsAppAssistantScenario> CreatePreviewAsync(ApiFactory factory,
        Action<IWebHostBuilder> configure, IReadOnlyList<string> additionalPermissions, CancellationToken ct)
    {
        var scenario = new WhatsAppAssistantScenario(factory, true, configure);
        WhatsAppFormAppPreview.Listen(scenario.Host);
        await scenario.InitializeAsync(additionalPermissions, ct);
        return scenario;
    }
    private async Task InitializeAsync(IReadOnlyList<string> additionalPermissions, CancellationToken ct, bool realForms = false)
    {
        if (ownedDatabase is not null) await ApiFactory.CreateSchemaAsync(ownedDatabase, ct);
        await Host.Services.SeedDatabaseAsync(ct);
        Forms.CanCompleteAsync = (recipient, token) => ScopeAsync(services => services.GetRequiredService<IPermissionService>().HasPermissionAsync(recipient, "formrecords.create", token));
        Forms.CanReadAsync = (actor, token) => ScopeAsync(services => services.GetRequiredService<IPermissionService>().HasPermissionAsync(actor, "formrecords.read", token));
        Forms.CanUseCapturedSourceAsync = (recipient, record, token) => ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppFlowSession>().AsNoTracking()
            .AnyAsync(session => session.UserId == recipient && session.CompletedRecordId == record && session.CaptureState == WhatsAppFlowCaptureState.Completed, token));
        string[] firstPermissions = [WhatsAppPermissions.Read, WhatsAppPermissions.Send, "formrecords.read", "formtemplates.publish", .. additionalPermissions];
        FirstOperator = await OperatorAsync(firstPermissions.Distinct(StringComparer.Ordinal).ToArray(), ct);
        SecondOperator = await OperatorAsync([WhatsAppPermissions.Read, WhatsAppPermissions.Send, "formrecords.read"], ct);
        RestrictedOperator = await OperatorAsync([WhatsAppPermissions.Read, WhatsAppPermissions.Send], ct);
        ReadOnlyOperator = await OperatorAsync([WhatsAppPermissions.Read], ct);
        if (!realForms) await PublishAsync(ct);
    }
    public HttpClient Client(Guid? actor = null)
    {
        var client = Host.CreateClient();
        if (actor is {} id) client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return client;
    }
    public async Task<T> ScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    { await using var scope = Host.Services.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    public async Task ScopeAsync(Func<IServiceProvider, Task> action)
    { await using var scope = Host.Services.CreateAsyncScope(); await action(scope.ServiceProvider); }
    public async Task<T> InTransactionAsync<T>(Func<IServiceProvider, Task<T>> action, CancellationToken ct)
    {
        await using var scope = Host.Services.CreateAsyncScope(); T value = default!;
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        { token.ThrowIfCancellationRequested(); value = await action(scope.ServiceProvider); return Result.Success(); }, CommitPolicy.OnSuccess, ct);
        Assert.True(result.IsSuccess); return value;
    }
    public Task<WhatsAppAssistantContact> ContactAsync(CancellationToken ct, bool automatic = false, string culture = "es") => InTransactionAsync(async services =>
    {
        var phone = PhoneNumber.Create("+" + MetaWebhook.UniqueWaId()).Value;
        var user = await services.GetRequiredService<IUserRepository>().CreateAsync(null, phone, true, "Persona de la visita", culture, ct);
        var role = "assistant-recipient-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, ["formrecords.create"], ct);
        await services.GetRequiredService<IUserRepository>().SetRolesAsync(user.Id, [role], ct);
        var now = Clock.GetUtcNow().UtcDateTime;
        var contact = WhatsAppContact.Create(phone.Value[1..], MetaWebhook.UniqueBsuid(), "Persona ficticia", now); contact.LinkUser(user.Id);
        if (automatic) contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text,
            "Visité Sucursal Norte.", null, now); message.Classify(WhatsAppMessagePurpose.Business);
        message.SetInboundSequence(contact.RegisterInboundMessage()); message.MarkProcessed(now);
        services.GetRequiredService<ApplicationDbContext>().AddRange(contact, message);
        return new WhatsAppAssistantContact(user.Id, contact.Id, message.Id);
    }, ct);
    public async Task CompleteAsync(WhatsAppAssistantContact contact, Guid requestId, string state, CancellationToken ct)
    {
        var work = await ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, ct)).Value);
        Assert.NotNull(work); Assert.Equal(requestId, work.RequestId);
        var outcome = Outcome(contact, work, state);
        await CompleteOutcomeAsync(contact.ContactId, outcome, ct);
    }
    public AssistantOperationResponse Outcome(WhatsAppAssistantContact contact, WhatsAppAssistantWorkResponse work, string state)
    {
        var operation = Assert.IsType<AssistantOperationRequest>(work.Operation);
        var proposal = state switch
        {
            "ready" => Forms.Proposal(contact.RecipientId),
            "clarification" => Forms.ClarificationProposal(contact.RecipientId),
            "suggestion" => Forms.SuggestionProposal(contact.RecipientId),
            "no-reply" => new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.no-reply", 1), new WhatsAppAssistantNoReplyPayload("not_form"),
                AssistantCapabilityRole.None),
            _ => null
        };
        var outcome = new AssistantOperationResponse(work.RequestId, state == "blocked" ? "failed" : "completed", proposal,
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null);
        Operations.Complete(outcome);
        return outcome;
    }
    public async Task CompleteOutcomeAsync(Guid contactId, AssistantOperationResponse outcome, CancellationToken ct)
    {
        var result = await ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDispatchService>().CompleteAsync(contactId, outcome.RequestId, Result.Success(outcome), ct));
        Assert.True(result.IsSuccess);
    }

    public async Task<Guid> AddNewerSourceAsync(WhatsAppAssistantContact row, CancellationToken ct)
    {
        return await InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>(); var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == row.ContactId, ct);
            var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, "Un pedido posterior.", null, Clock.GetUtcNow().UtcDateTime);
            message.Classify(WhatsAppMessagePurpose.Business); message.SetInboundSequence(contact.RegisterInboundMessage()); message.MarkProcessed(Clock.GetUtcNow().UtcDateTime); contact.RecordInbound(contact.WaId, contact.UserIdentifier, contact.ProfileName, Clock.GetUtcNow().UtcDateTime); db.Add(message); return message.Id;
        }, ct);
    }
    public Task<Guid> OperatorAsync(string[] permissions, CancellationToken ct) => InTransactionAsync(async services =>
    {
        var role = "assistant-http-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, ct);
        var users = services.GetRequiredService<IUserRepository>();
        var user = await users.CreateAsync(Email.Create(role + "@example.com").Value, null, false, "Operador ficticio", "es", ct);
        await users.SetRolesAsync(user.Id, [role], ct); return user.Id;
    }, ct);
    public async Task<Guid> ChooseAsync(WhatsAppAssistantContact row,Guid requestId,Guid definitionId,Guid versionId,CancellationToken ct)
    {
        return await InTransactionAsync(async services=>
        {
            var db=services.GetRequiredService<ApplicationDbContext>();
            var contact=await db.Set<WhatsAppContact>().SingleAsync(item=>item.Id==row.ContactId,ct);
            var now=Clock.GetUtcNow().UtcDateTime;
            var message=WhatsAppMessage.Inbound(contact.Id,MetaWebhook.UniqueWaMessageId(),WhatsAppMessageKind.ButtonReply,"Visita",
                ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppAssistantReplyCodec.Encode(requestId,definitionId,versionId),now);
            message.Classify(WhatsAppMessagePurpose.Business); message.SetInboundSequence(contact.RegisterInboundMessage()); message.MarkProcessed(now);
            contact.RecordInbound(contact.WaId,contact.UserIdentifier,contact.ProfileName,now); db.Add(message); return message.Id;
        },ct);
    }
    private async Task PublishAsync(CancellationToken ct)
    {
        var channel=Assert.Single(Host.Services.GetServices<IStructuredFormChannel>(),item=>item.ChannelId=="phone");
        foreach(var form in new[] {Forms.Form,Forms.AlternativeForm})
        {
            var snapshot=Forms.SnapshotFor(form);
            var check=(await channel.CheckAsync(snapshot,ct)).Value;Assert.Empty(check.Issues);
            var operationId=Guid.NewGuid();
            var request=new StructuredFormPublicationRequest(operationId,form.DefinitionId,form.VersionId,FirstOperator,
                ["formtemplates.publish"],"http-assistant-publication",check.ProfileRevision,
                check.Cultures.Select(item=>new StructuredFormPublicationCulture(item.Culture,item.CompilationFingerprint)).ToArray(),snapshot);
            Assert.True((await channel.AcceptAsync(request,ct)).IsSuccess);
            for(var step=0;step<12;step++)
            {await Host.Services.GetRequiredService<WhatsAppFlowProcessor>().ProcessNextAsync(operationId,ct);Clock.Advance(TimeSpan.FromSeconds(16));}
            var bindings=await ScopeAsync(services=>services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppFlowBinding>().AsNoTracking().Where(item=>item.VersionId==form.VersionId).ToListAsync(ct));
            Assert.All(bindings,item=>Assert.Equal(WhatsAppFlowPublicationState.Published,item.State));Assert.Equal(2,bindings.Count);
        }
    }
    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        if (ownedDatabase is not null) await ApiFactory.DeleteDatabaseAsync(ownedDatabase);
    }
}
