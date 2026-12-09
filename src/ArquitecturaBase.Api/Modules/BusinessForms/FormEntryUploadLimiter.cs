using System.Threading.RateLimiting;

namespace ArquitecturaBase.Api.Modules.BusinessForms;

internal sealed class FormEntryUploadLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> people = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetConcurrencyLimiter(id, _ => new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 0 }));
    private readonly PartitionedRateLimiter<Guid> copy = PartitionedRateLimiter.Create<Guid, string>(_ =>
        RateLimitPartition.GetConcurrencyLimiter("form-entry-uploads", _ => new ConcurrencyLimiterOptions { PermitLimit = 2, QueueLimit = 0 }));
    private readonly PartitionedRateLimiter<Guid> both;

    public FormEntryUploadLimiter() => both = PartitionedRateLimiter.CreateChained(people, copy);

    public ValueTask<RateLimitLease> AcquireAsync(Guid person, CancellationToken cancellationToken) =>
        both.AcquireAsync(person, 1, cancellationToken);

    public void Dispose()
    {
        both.Dispose();
        people.Dispose();
        copy.Dispose();
    }
}
