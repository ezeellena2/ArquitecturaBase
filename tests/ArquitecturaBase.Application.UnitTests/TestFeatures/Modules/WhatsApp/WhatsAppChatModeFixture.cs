using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class WhatsAppChatModeFixture
{
    public static readonly DateTime Now = new(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
    public ModeRepository Repository { get; } = new();
    public FakeUnitOfWork UnitOfWork { get; } = new();
    public FakePermissionService Permissions { get; } = new();
    public InMemoryUserAccounts Users { get; } = new();
    public FakeCurrentUser CurrentUser { get; }
    public ModeAssistant Assistant { get; }
    public WhatsAppChatModeService Service { get; }
    public Guid Actor { get; }
    public WhatsAppChatModeFixture(string[] permissions, bool active = true)
    {
        Actor = Users.AddUser("mode-operator@example.test", isActive: active).Id;
        CurrentUser = new() { UserId = Actor };
        Permissions.Permissions[Actor] = permissions;
        Assistant = new(UnitOfWork);
        Service = new(Repository, RequestValidators.For(new ChangeWhatsAppModeRequestValidator()), CurrentUser,
            UnitOfWork, new WhatsAppManualSendGuard(Users, Permissions), Assistant, new FakeTimeProvider(new DateTimeOffset(Now)),
            NullLogger<WhatsAppChatModeService>.Instance);
    }
    public sealed class ModeAssistant(FakeUnitOfWork work) : IAssistantOperations
    {
        public string State { get; set; } = "available";
        public int Reads { get; private set; }
        public List<(AssistantChannelContext Context, Guid RequestId)> Canceled { get; } = [];
        public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken ct)
        { Reads++; return Task.FromResult(new AssistantAvailabilityResponse(State)); }
        public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct)
        { Assert.False(work.InTransaction); Assert.True(work.Commits > 0); Canceled.Add((context, requestId)); return Task.FromResult(Result.Success()); }
        public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct) => throw new NotSupportedException();
    }
    public sealed class ModeRepository : IWhatsAppConversationRepository
    {
        public WhatsAppContact Contact { get; } = WhatsAppContact.Create("5493415550000", null, "Fictitious mode contact", Now);
        public bool Missing { get; set; }
        public int Locks { get; private set; }
        public bool StartedAssistantMessage { get; set; }
        public List<WhatsAppOutgoingMessage> Outgoing { get; } = [];
        public List<WhatsAppAssistantRequest> Pending { get; } = [];
        public List<WhatsAppConversationalLoad> Loads { get; } = [];
        public Task<WhatsAppConversationalLoad?> GetActiveLoadAsync(Guid contactId, CancellationToken ct) =>
            Task.FromResult(Loads.SingleOrDefault(load => load.ContactId == contactId && load.IsActive));
        public Task<WhatsAppContact?> GetForUpdateAsync(Guid id, CancellationToken ct)
        { Locks++; return Task.FromResult<WhatsAppContact?>(!Missing && id == Contact.Id ? Contact : null); }
        public Task<bool> ExistsUnresolvedOutgoingAsync(Guid id, CancellationToken ct) => Task.FromResult(Outgoing.Any(item => item.State is WhatsAppOutgoingMessageState.Pending or WhatsAppOutgoingMessageState.Sending or WhatsAppOutgoingMessageState.Uncertain));
        public Task<WhatsAppReadState?> GetReadStateAsync(Guid contact, Guid actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<WhatsAppOutgoingMessage?> GetByRequestAsync(Guid contact, Guid actor, Guid request, CancellationToken ct) => throw new NotSupportedException();
        public Task<WhatsAppOutgoingMessage?> GetOutgoingAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WhatsAppAssistantRequest>> ListPendingAutomaticRequestsAsync(Guid contactId, CancellationToken ct) => Task.FromResult<IReadOnlyList<WhatsAppAssistantRequest>>(Pending.Where(row => row.ContactId == contactId && row.Kind == WhatsAppAssistantRequestKind.Automatic && row.State == WhatsAppAssistantRequestState.Pending).ToArray());
        public Task<bool> ExistsStartedAssistantMessageAsync(Guid contactId, CancellationToken ct) => Task.FromResult(StartedAssistantMessage);
        public Task<WhatsAppOutgoingMessage?> GetNextPendingAsync(Guid contactId, DateTime waitingSinceUtc, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<WhatsAppOutgoingMessage>> ListExpiredSendingAsync(Guid contactId, DateTime cutoff, CancellationToken ct) => throw new NotSupportedException();
        public void Add(WhatsAppReadState state) => throw new NotSupportedException();
        public void Add(WhatsAppOutgoingMessage outgoing) => Outgoing.Add(outgoing);
    }
}
