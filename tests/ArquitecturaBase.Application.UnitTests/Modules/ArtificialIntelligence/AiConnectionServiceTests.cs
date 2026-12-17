using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiConnectionServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Listing_models_uses_a_candidate_key_without_requiring_a_model_or_saving()
    {
        using var host = new Host();
        var service = host.Provider.GetRequiredService<IAiModelCatalogService>();
        var result = await service.ListModelsAsync(new(AiProvider.Anthropic, AiCredentialChange.Replace, "fake-key", 0), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value.Revision);
        Assert.Equal("model", Assert.Single(result.Value.Models).Id);
        Assert.Equal(AiProvider.Anthropic, host.Client.ModelsRequest!.Provider);
        Assert.Equal("fake-key", host.Client.ModelsRequest.ApiKey);
        Assert.Equal(0, host.Secrets.Encryptions);
        Assert.Equal(0, host.Work.Transactions);
        Assert.Null(host.Store.Connection);
    }

    [Fact]
    public async Task OpenRouter_catalog_neither_takes_the_saved_key_nor_changes_the_connection()
    {
        using var host = new Host();
        await host.Service.UpdateAsync(Request(), Ct);
        var service = host.Provider.GetRequiredService<IAiModelCatalogService>();
        var request = new ListAiModelsRequest(AiProvider.OpenRouter, AiCredentialChange.Keep, null, 1);
        Assert.Equal(AiConnectionErrors.RevisionConflict, (await service.ListModelsAsync(request with { ExpectedRevision = 0 }, Ct)).Error);
        Assert.True((await service.ListModelsAsync(request, Ct)).IsSuccess);
        Assert.Equal(1, host.Client.ModelCalls);
        Assert.Equal(string.Empty, host.Client.ModelsRequest!.ApiKey);
        Assert.Equal(AiProvider.OpenAI, host.Store.Connection!.Provider);
        Assert.Equal(1, host.Work.Transactions);
    }

    [Fact]
    public async Task Listing_models_reveals_only_the_matching_saved_key_and_rejects_stale_revisions()
    {
        using var host = new Host();
        await host.Service.UpdateAsync(Request(), Ct);
        var service = host.Provider.GetRequiredService<IAiModelCatalogService>();
        Assert.True((await service.ListModelsAsync(new(AiProvider.OpenAI, AiCredentialChange.Keep, null, 1), Ct)).IsSuccess);
        Assert.Equal("fake-key", host.Client.ModelsRequest!.ApiKey);
        Assert.Equal(AiConnectionErrors.ProviderChanged, (await service.ListModelsAsync(new(AiProvider.Anthropic, AiCredentialChange.Keep, null, 1), Ct)).Error);
        Assert.Equal(AiConnectionErrors.RevisionConflict, (await service.ListModelsAsync(new(AiProvider.OpenAI, AiCredentialChange.Keep, null, 0), Ct)).Error);
        Assert.Equal(1, host.Client.ModelCalls);
        Assert.Equal(1, host.Work.Transactions);
    }

    [Theory]
    [InlineData(AiCredentialChange.Replace, "fake\r\nkey")]
    [InlineData(AiCredentialChange.Replace, "")]
    [InlineData(AiCredentialChange.Keep, "fake-key")]
    [InlineData(AiCredentialChange.Remove, null)]
    public async Task Invalid_catalog_credentials_are_rejected_before_calling_the_provider(AiCredentialChange change, string? key)
    {
        using var host = new Host();
        var result = await host.Provider.GetRequiredService<IAiModelCatalogService>()
            .ListModelsAsync(new(AiProvider.OpenAI, change, key, 0), Ct);
        Assert.IsType<ArquitecturaBase.Domain.Results.ValidationError>(result.Error);
        Assert.Equal(0, host.Client.ModelCalls);
    }

    [Fact]
    public async Task Retrying_an_identical_save_returns_the_receipt_without_advancing_revision()
    {
        using var host = new Host();
        var request = Request();
        var first = await host.Service.UpdateAsync(request, Ct);
        var retry = await host.Service.UpdateAsync(request, Ct);
        Assert.True(first.IsSuccess);
        Assert.True(retry.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(1, host.Store.Connection!.Revision);
        Assert.Single(host.Store.Changes);
        Assert.Equal(2, host.Work.Transactions);
    }

    [Fact]
    public async Task A_reused_identifier_with_a_different_secret_is_rejected()
    {
        using var host = new Host();
        var request = Request();
        await host.Service.UpdateAsync(request, Ct);
        var result = await host.Service.UpdateAsync(request with { ApiKey = "another-key" }, Ct);
        Assert.Equal(AiConnectionErrors.RequestConflict, result.Error);
        Assert.Equal(1, host.Store.Connection!.Revision);
    }

    [Fact]
    public async Task A_stale_revision_and_a_provider_change_do_not_replace_the_previous_secret()
    {
        using var host = new Host();
        await host.Service.UpdateAsync(Request(), Ct);
        var result = await host.Service.UpdateAsync(Request() with { ExpectedRevision = 0 }, Ct);
        Assert.Equal(AiConnectionErrors.RevisionConflict, result.Error);
        result = await host.Service.UpdateAsync(Request() with
            { ExpectedRevision = 1, Provider = AiProvider.Anthropic, CredentialChange = AiCredentialChange.Keep, ApiKey = null }, Ct);
        Assert.Equal(AiConnectionErrors.ProviderChanged, result.Error);
        Assert.Equal("protected:fake-key", host.Store.Connection!.ProtectedApiKey);
    }

    // I4: the screen shows a provider this version does not know as OpenAI without a key; saving without touching the key drops the
    // saved one, which serves no other provider, instead of asking to replace or remove a key nobody sees (I4, review).
    [Fact]
    public async Task Keeping_the_key_of_a_provider_this_version_does_not_know_saves_without_it()
    {
        using var host = new Host();
        await host.Service.UpdateAsync(Request(), Ct);
        typeof(AiConnection).GetProperty(nameof(AiConnection.Provider))!.SetValue(host.Store.Connection, AiProviders.Unsupported);
        var catalog = host.Provider.GetRequiredService<IAiModelCatalogService>();

        // The catalog, like the save, finds no key to keep: it is never sent to another provider.
        var probe = await catalog.ListModelsAsync(new(AiProvider.OpenAI, AiCredentialChange.Keep, null, 1), Ct);
        var result = await host.Service.UpdateAsync(Request() with
            { ExpectedRevision = 1, CredentialChange = AiCredentialChange.Keep, ApiKey = null, Enabled = false }, Ct);

        Assert.Equal(AiConnectionErrors.CredentialRequired, probe.Error);
        Assert.Equal(0, host.Client.ModelCalls);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        Assert.Equal((AiProvider.OpenAI, (string?)null, false, 2L), (host.Store.Connection!.Provider, host.Store.Connection.ProtectedApiKey,
            host.Store.Connection.Enabled, host.Store.Connection.Revision));
    }

    [Fact]
    public async Task Validation_rejects_header_injection_before_opening_a_transaction()
    {
        using var host = new Host();
        var result = await host.Service.UpdateAsync(Request() with { ApiKey = "fake\r\nAuthorization: other" }, Ct);
        Assert.IsType<ArquitecturaBase.Domain.Results.ValidationError>(result.Error);
        Assert.Equal(0, host.Work.Transactions);
    }

    // ADR 0046: a compatible service's key goes only to the URL it was entered for; another URL needs it entered again.
    [Fact]
    public async Task A_saved_key_is_never_sent_to_another_destination()
    {
        using var host = new Host();
        var saved = await host.Service.UpdateAsync(Request() with { Provider = AiProvider.OpenAICompatible, Endpoint = "https://LLM.example.com/v1/" }, Ct);
        var catalog = host.Provider.GetRequiredService<IAiModelCatalogService>();

        var same = await catalog.ListModelsAsync(new(AiProvider.OpenAICompatible, AiCredentialChange.Keep, null, 1) { Endpoint = "https://llm.example.com/v1" }, Ct);
        var other = await catalog.ListModelsAsync(new(AiProvider.OpenAICompatible, AiCredentialChange.Keep, null, 1) { Endpoint = "https://other.example.com/v1" }, Ct);
        var moved = await host.Service.UpdateAsync(Request() with
            { Provider = AiProvider.OpenAICompatible, Endpoint = "https://other.example.com/v1", CredentialChange = AiCredentialChange.Keep, ApiKey = null, ExpectedRevision = 1 }, Ct);

        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Code : null);
        Assert.Equal("https://llm.example.com/v1", saved.Value.Connection.Endpoint);
        Assert.True(same.IsSuccess);
        Assert.Equal(("https://llm.example.com/v1", "fake-key"), (host.Client.ModelsRequest!.Endpoint, host.Client.ModelsRequest.ApiKey));
        Assert.Equal(AiConnectionErrors.EndpointChanged, other.Error);
        Assert.Equal(AiConnectionErrors.EndpointChanged, moved.Error);
        Assert.Equal(1, host.Client.ModelCalls);
        Assert.Equal(new AiCredentialScope(AiProvider.OpenAICompatible, "https://llm.example.com/v1"), host.Secrets.LastScope);
    }

    [Fact]
    public async Task A_candidate_key_travels_with_the_normalized_destination_without_being_saved()
    {
        using var host = new Host();
        var catalog = host.Provider.GetRequiredService<IAiModelCatalogService>();

        var result = await catalog.ListModelsAsync(new(AiProvider.AlibabaModelStudio, AiCredentialChange.Replace, "fake-key", 0) { Endpoint = " cn-beijing " }, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal((AiProvider.AlibabaModelStudio, "cn-beijing"), (host.Client.ModelsRequest!.Provider, host.Client.ModelsRequest.Endpoint));
        Assert.Equal(0, host.Secrets.Encryptions);
    }

    [Theory]
    [InlineData(AiProvider.OpenAICompatible, null)]
    [InlineData(AiProvider.OpenAICompatible, "http://llm.example.com")]
    [InlineData(AiProvider.OpenAICompatible, "https://10.0.0.1/v1")]
    [InlineData(AiProvider.AlibabaModelStudio, "mars-1")]
    [InlineData(AiProvider.Gemini, "https://generativelanguage.googleapis.com")]
    public async Task A_destination_that_does_not_fit_its_provider_is_rejected_before_any_call(AiProvider provider, string? endpoint)
    {
        using var host = new Host();
        var catalog = host.Provider.GetRequiredService<IAiModelCatalogService>();

        var listed = await catalog.ListModelsAsync(new(provider, AiCredentialChange.Replace, "fake-key", 0) { Endpoint = endpoint }, Ct);
        var saved = await host.Service.UpdateAsync(Request() with { Provider = provider, Endpoint = endpoint }, Ct);

        Assert.IsType<ArquitecturaBase.Domain.Results.ValidationError>(listed.Error);
        Assert.IsType<ArquitecturaBase.Domain.Results.ValidationError>(saved.Error);
        Assert.Equal(0, host.Client.ModelCalls);
        Assert.Equal(0, host.Work.Transactions);
    }

    [Fact]
    public async Task A_catalog_the_provider_does_not_publish_is_answered_as_unavailable()
    {
        using var host = new Host();
        host.Client.Catalog = AiModelCatalog.Unavailable;

        var result = await host.Provider.GetRequiredService<IAiModelCatalogService>()
            .ListModelsAsync(new(AiProvider.AlibabaModelStudio, AiCredentialChange.Replace, "fake-key", 0) { Endpoint = "ap-southeast-1" }, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.CatalogAvailable);
        Assert.Empty(result.Value.Models);
    }

    private static UpdateAiConnectionRequest Request() => new(AiProvider.OpenAI, "model", AiCredentialChange.Replace,
        "fake-key", true, 0, Guid.NewGuid());

    private sealed class Host : IDisposable
    {
        public FakeUnitOfWork Work { get; } = new();
        public Store Store { get; } = new();
        public Client Client { get; } = new();
        public Protector Secrets { get; } = new();
        public ServiceProvider Provider { get; }
        public IAiConnectionService Service => Provider.GetRequiredService<IAiConnectionService>();
        public Host()
        {
            var services = new ServiceCollection().AddLogging().AddApplication().AddArtificialIntelligenceApplication();
            services.AddSingleton<ArquitecturaBase.Application.Interfaces.Persistence.IUnitOfWork>(Work);
            services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider());
            services.AddSingleton<IAiConnectionRepository>(Store);
            services.AddSingleton<IAiConnectionCheckReader>(new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence.NoConnectionChecks());
            services.AddSingleton<IAiConnectionReader>(Store);
            services.AddSingleton<IAiConnectionCache>(new Cache(Store, Secrets, Client));
            services.AddSingleton<IAiSecretProtector>(Secrets);
            services.AddSingleton<IAiKeyRingReadiness>(new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence.FictionalCredentials.KeyRing());
            services.AddSingleton<IAiChangeFingerprint, Fingerprint>();
            services.AddSingleton<ICurrentUser, User>();
            services.AddSingleton<ILlmClient>(Client);
            Store.InTransaction = () => Work.InTransaction;
            Provider = services.BuildServiceProvider();
        }
        public void Dispose() => Provider.Dispose();
    }
    private sealed class User : ICurrentUser
    {
        public Guid? UserId { get; } = Guid.NewGuid();
        public bool IsAuthenticated => true;
    }
    private sealed class Protector : IAiSecretProtector
    {
        public int Encryptions { get; private set; }
        public AiCredentialScope? LastScope { get; private set; }
        public string Protect(AiCredentialScope provider, string apiKey) { Encryptions++; LastScope = provider; return "protected:" + apiKey; }
        public string? Unprotect(AiCredentialScope provider, string protectedApiKey) => protectedApiKey[10..];
        public bool CanUnprotect(AiCredentialScope provider, string protectedApiKey) => Unprotect(provider, protectedApiKey) is not null;
    }
    private sealed class Fingerprint : IAiChangeFingerprint
    {
        public string ActiveKeyId => "test";
        public string Create(UpdateAiConnectionRequest request, string keyId) =>
            string.Join('|', request.Provider, request.Model, request.Endpoint, request.CredentialChange, request.ApiKey, request.Enabled, request.ExpectedRevision, request.RequestId);
        public bool Matches(UpdateAiConnectionRequest request, string keyId, string fingerprint) => Create(request, keyId) == fingerprint;
    }
    private sealed class Client : ILlmClient
    {
        public int ModelCalls { get; private set; }
        public LlmModelsRequest? ModelsRequest { get; private set; }
        public AiModelCatalog Catalog { get; set; } = new(true, [new("model", "Model")]);
        public Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
        {
            ModelCalls++;
            ModelsRequest = request;
            return Task.FromResult(Result.Success(Catalog));
        }
    }
    private sealed class Cache(Store store, Protector secrets, Client client) : IAiConnectionCache
    {
        public async Task<AiConnectionResponse> FindMetadataAsync(CancellationToken cancellationToken) =>
            (await store.FindAsync(cancellationToken)).ToResponse(AiConnection.InitialConversationRetentionDays);

        public async Task<Result<AiModelCatalog>> ListSavedModelsAsync(AiProvider provider, long revision, CancellationToken cancellationToken)
        {
            var saved = await store.FindAsync(cancellationToken);
            Assert.Equal(revision, saved.Revision);
            return await client.ListModelsAsync(new(provider, secrets.Unprotect(saved.Scope, saved.ProtectedApiKey!)!) { Endpoint = saved.Endpoint }, cancellationToken);
        }

        public Task InvalidateAsync(CancellationToken cancellationToken)
        {
            Assert.False(store.InTransaction());
            Assert.False(cancellationToken.CanBeCanceled);
            return Task.CompletedTask;
        }
    }
    private sealed class Store : IAiConnectionRepository, IAiConnectionReader
    {
        public Func<bool> InTransaction { get; set; } = () => false;
        public AiConnection? Connection { get; private set; }
        public List<AiConnectionChange> Changes { get; } = [];
        public Task LockAsync(CancellationToken cancellationToken)
        {
            Assert.True(InTransaction());
            return Task.CompletedTask;
        }
        public Task<AiConnection?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Connection);
        public Task<AiConnectionChange?> GetChangeAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Changes.SingleOrDefault(x => x.OperatorId == operatorId && x.RequestId == requestId));
        public void Add(AiConnection connection) { Assert.True(InTransaction()); Connection = connection; }
        public void AddChange(AiConnectionChange change) { Assert.True(InTransaction()); Changes.Add(change); }
        public Task DeleteExpiredChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<AiConnectionRow> FindAsync(CancellationToken cancellationToken) => Task.FromResult(Connection is { } c
            ? new AiConnectionRow(c.Provider, c.Model, c.ProtectedApiKey, c.Enabled, c.Revision) { Endpoint = c.Endpoint }
            : new AiConnectionRow(AiProvider.OpenAI, "", null, false, 0));
        public Task<AiConnectionChangeResponse?> FindChangeAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult<AiConnectionChangeResponse?>(null);
    }
}
