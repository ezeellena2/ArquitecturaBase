using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

internal sealed class WhatsAppAssistantWorkerFixture : IAsyncDisposable
{
    public List<string> Events { get; } = [];
    public int WorkloadReads { get; private set; }
    public bool AllowPost { get; set; } = true;
    public Queue<WhatsAppDispatchReservationResponse>? Reservations { get; set; }
    public bool ThrowNextReservation { get; set; }
    public OutgoingClock Clock { get; } = new();
    public bool CancelAfterProvider { get; set; }
    public bool Uncertain { get; set; }
    public WhatsAppSendResult? NextResult { get; set; }
    public string? CompletedFailureCode { get; private set; }
    public bool CompletedWithLiveToken { get; private set; }
    public string? CompletedId { get; private set; }
    public bool CompletedUncertain { get; private set; }
    public WhatsAppOutboundMessage? SentMessage { get; private set; }
    public CancellationTokenSource Shutdown { get; } = new();
    public WhatsAppDispatchResponse Operation { get; set; } = new(Guid.NewGuid(),Guid.NewGuid(),PhoneNumber.Create("+5493515550101").Value,
        "Recibimos el pedido",Origin:WhatsAppMessageOrigin.Assistant,DispatchReservationId:Guid.NewGuid());
    private readonly ServiceProvider _services;
    public WhatsAppOutgoingProcessor Worker { get; }
    private bool _reserved;
    private WhatsAppDispatchResponse? _activeOperation;
    public WhatsAppAssistantWorkerFixture()
    {
        _services=new ServiceCollection().AddSingleton<IWhatsAppChatDispatchService>(new Dispatch(this))
            .AddSingleton<IWhatsAppCloudClient>(new Cloud(this)).AddSingleton<IWhatsAppFormMessageDispatchService>(new Forms(this))
            .AddSingleton<IWhatsAppOutgoingWorkloadReader>(new Workload(this)).BuildServiceProvider();
        Worker=new(_services.GetRequiredService<IServiceScopeFactory>(),new Coordinator(this),Clock,new WhatsAppHealth(),NullLogger<WhatsAppOutgoingProcessor>.Instance);
    }
    public async ValueTask DisposeAsync(){Shutdown.Dispose();await _services.DisposeAsync();}
    private sealed class Dispatch(WhatsAppAssistantWorkerFixture host):IWhatsAppChatDispatchService
    {
        public Task<Result> RevalidateTemplateAsync(Guid contactId, Guid operationId,
            ArquitecturaBase.Domain.ValueObjects.PhoneNumber expectedDestination, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<WhatsAppDispatchReservationResponse>> ReserveAsync(Guid contactId, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            host.Events.Add("reserve");
            if (host.ThrowNextReservation)
            {
                host.ThrowNextReservation = false;
                throw new InvalidOperationException("The fixture reservation failed.");
            }
            WhatsAppDispatchReservationResponse next;
            if (host.Reservations is { } script)
                next = script.TryDequeue(out var scripted) ? scripted : new(false, null);
            else
            {
                var operation = host._reserved ? null : host.Operation;
                host._reserved = true;
                next = new(operation is not null, operation);
            }
            host._activeOperation = next.Operation;
            return Task.FromResult(Result.Success(next));
        }
        public Task<Result> RecoverExpiredAsync(Guid contactId, CancellationToken ct)=>Task.FromResult(Result.Success());
        public Task<Result> ReturnUnsentAsync(Guid contact,Guid operation,Guid? reservation,TimeSpan? wait,CancellationToken ct){host.Events.Add("return");return Task.FromResult(Result.Success());}
        public Task<Result> RetryLaterAsync(Guid contact,Guid operation,Guid? reservation,CancellationToken ct){host.Events.Add("retry");return Task.FromResult(Result.Success());}
        public Task<Result<bool>> MarkAssistantMessageEffectAsync(Guid contact,Guid operation,Guid reservation,CancellationToken ct)
        {Assert.Equal(host._activeOperation!.DispatchReservationId,reservation);host.Events.Add("mark");return Task.FromResult(Result.Success(host.AllowPost));}
        public Task<Result<bool>> MarkFormActionMessageEffectAsync(Guid contact,Guid operation,Guid reservation,CancellationToken ct)=>throw new NotSupportedException();
        public Task<Result<bool>> RecordFormActionMediaAsync(Guid operation,Guid reservation,string media,CancellationToken ct)=>throw new NotSupportedException();
        public Task<Result> CompleteAsync(Guid contact,Guid operation,string? id,bool uncertain,CancellationToken ct,Guid? reservationId=null,string? failureCode=null)
        {host.Events.Add("complete");host.CompletedWithLiveToken=!ct.IsCancellationRequested;host.CompletedId=id;host.CompletedUncertain=uncertain;host.CompletedFailureCode=failureCode;return Task.FromResult(Result.Success());}
    }
    private sealed class Coordinator(WhatsAppAssistantWorkerFixture host):IWhatsAppDispatchCoordinator
    {
        public Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient,CancellationToken ct)
        {host.Events.Add("lease");return Task.FromResult<IWhatsAppDispatchLease>(new Lease());}

        public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            await AcquireAsync(recipient, cancellationToken);

        private sealed class Lease:IWhatsAppDispatchLease
        {
            public CancellationToken LostOwnership => CancellationToken.None;
            public void MarkProviderInvoked() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
    private sealed class Cloud(WhatsAppAssistantWorkerFixture host):IWhatsAppCloudClient
    {
        public Task<WhatsAppSendResult> SendAsync(WhatsAppOutboundMessage message,CancellationToken ct)
        {host.Events.Add("post");host.SentMessage=message;if(host.CancelAfterProvider)host.Shutdown.Cancel();return Task.FromResult(host.NextResult??(host.Uncertain?WhatsAppSendResult.Uncertain():WhatsAppSendResult.Sent("wamid.assistant-known")));}
    }
    public sealed class OutgoingClock() : FakeTimeProvider(new DateTimeOffset(2026, 10, 17, 15, 0, 0, TimeSpan.Zero));
    private sealed class Workload(WhatsAppAssistantWorkerFixture host) : IWhatsAppOutgoingWorkloadReader
    {
        public Task<WhatsAppOutgoingWorkloadRow> FindAsync(CancellationToken cancellationToken)
        {
            host.WorkloadReads++;
            return Task.FromResult(new WhatsAppOutgoingWorkloadRow(0, 0, null));
        }
    }
    private sealed class Forms(WhatsAppAssistantWorkerFixture host):IWhatsAppFormMessageDispatchService
    {
        public Task<Result<WhatsAppFlowMessageResponse>> PrepareAsync(Guid outgoingId,CancellationToken ct)
        {host.Events.Add("prepare");var operation=host._activeOperation!;return Task.FromResult(Result.Success(new WhatsAppFlowMessageResponse(operation.To,operation.Body,"Abrir formulario","123","private-token","FORM",new("1","2","v25.0",new string('a',64)))));}
    }
}
