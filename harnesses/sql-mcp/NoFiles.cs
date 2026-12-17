using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.Files;

// The shared conversation client also handles media. This process accepts only text.
internal sealed class NoFiles : IPrivateFileStore
{
    public bool IsAvailable => false;
    public IAsyncEnumerable<PrivateFileObjectRow> ListAsync(DateTime olderThanUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> WriteOnceAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task WriteAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<PrivateFileHeader?> ReadHeaderAsync(string key, int headerBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task DeleteAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task DeleteIfUnchangedAsync(string key, string version, CancellationToken cancellationToken) => throw new NotSupportedException();
}
