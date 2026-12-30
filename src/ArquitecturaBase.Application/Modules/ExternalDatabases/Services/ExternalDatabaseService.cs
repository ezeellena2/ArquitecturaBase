using System.Globalization;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Services;

internal sealed class ExternalDatabaseService(IExternalDatabaseReader reader, IExternalDatabaseRepository repository,
    IExternalDatabaseTargetPolicy destinations, IExternalDatabasePasswordProtector passwords, IExternalDatabaseTester tester,
    IUnitOfWork unitOfWork, IRequestValidator validator, TimeProvider clock) : IExternalDatabaseService
{
    private const string ServerCertificateField = "serverCertificate";

    public async Task<Result<PagedResult<ExternalDatabaseConnectionResponse>>> ListAsync(ListExternalDatabasesRequest request,
        CancellationToken cancellationToken) =>
        await validator.ValidateAsync(request, cancellationToken) is { } invalid
            ? invalid
            : await reader.ListAsync(request, cancellationToken);

    public async Task<Result<ExternalDatabaseConnectionResponse>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await reader.FindAsync(id, cancellationToken) is { } connection ? connection : ExternalDatabaseErrors.NotFound;

    public async Task<Result<ExternalDatabaseConnectionResponse>> SaveAsync(SaveExternalDatabaseRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        ExternalDatabaseServerCertificate? certificate = null;
        if (!string.IsNullOrWhiteSpace(request.ServerCertificate))
        {
            var read = ReadServerCertificate(request.ServerCertificate);
            if (read.IsFailure)
            {
                return FieldErrors.On(read.Error, ServerCertificateField);
            }

            certificate = read.Value;
        }

        var target = request.GetTarget();
        var allowed = await destinations.ValidateAsync(target, cancellationToken);
        if (allowed.IsFailure)
        {
            if (allowed.Error != ExternalDatabaseErrors.DestinationNotAllowed)
            {
                return allowed.Error;
            }

            if (target.Host == "127.0.0.1")
            {
                var (start, end) = destinations.TunnelPortRange;
                var message = DisplayNumbers.Format(CultureInfo.CurrentUICulture.Name,
                    ExternalDatabasesText.Get("TunnelPortNotAllowed"),
                    start.ToString(CultureInfo.InvariantCulture), end.ToString(CultureInfo.InvariantCulture));
                return ExternalDatabaseErrors.DestinationField("port", message);
            }

            return ExternalDatabaseErrors.DestinationField("host", ExternalDatabasesText.Get("HostNotAllowed"));
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                token => SaveCoreAsync(request, target, certificate, token), CommitPolicy.OnSuccess, cancellationToken);
        }
        catch (UniqueConstraintViolationException exception)
            when (exception.ConstraintName == IExternalDatabaseRepository.CodeConstraint)
        {
            return ExternalDatabaseErrors.CodeInUse;
        }
    }

    public Result<ExternalDatabaseServerCertificateResponse> InspectServerCertificate(string content)
    {
        var read = ReadServerCertificate(content);
        return read.IsSuccess
            ? ExternalDatabaseServerCertificateResponse.From(read.Value)
            : FieldErrors.On(read.Error, ServerCertificateField);
    }

    public async Task<Result<ExternalDatabaseConnectionResponse>> TestAsync(Guid id, CancellationToken cancellationToken,
        long? expectedRevision = null)
    {
        var snapshot = await reader.FindTestRowAsync(id, cancellationToken);
        if (snapshot is null)
        {
            return ExternalDatabaseErrors.NotFound;
        }

        // Another request may already have verified the revision selected by the assistant.
        if (expectedRevision is { } revision && snapshot.Revision != revision)
        {
            return ExternalDatabaseErrors.RevisionConflict;
        }

        // A slow tunnel never holds a PostgreSQL transaction. Only the exact tested revision receives the result.
        var started = clock.GetTimestamp();
        var outcome = await tester.TestAsync(snapshot, cancellationToken);
        var elapsed = (int)clock.GetElapsedTime(started).TotalMilliseconds;
        var testedAt = clock.GetUtcNow().UtcDateTime;

        return await unitOfWork.ExecuteInTransactionAsync(
            async Task<Result<ExternalDatabaseConnectionResponse>> (token) =>
            {
                await repository.LockAsync(id, token);
                var current = await repository.GetAsync(id, token);
                if (current is null)
                {
                    return ExternalDatabaseErrors.NotFound;
                }

                if (current.Revision != snapshot.Revision)
                {
                    if (!expectedRevision.HasValue || outcome.IsSuccess) return ExternalDatabaseErrors.RevisionConflict;

                    // A failed automatic probe can confirm the same rejection, never another probe's success.
                    return outcome.Error == ExternalDatabaseErrors.ServerCertificateMismatch &&
                        current is { IsEnabled: true, LastTestStatus: ExternalDatabaseTestStatus.Failed } &&
                        current.Revision == snapshot.Revision + 1 && current.LastTestErrorCode == outcome.Error.Code
                        ? outcome.Error : ExternalDatabaseErrors.Unavailable;
                }

                current.RecordTest(testedAt, elapsed, outcome.IsFailure ? outcome.Error.Code : null);
                return ExternalDatabaseConnectionResponse.From(current);
            }, CommitPolicy.OnSuccess, cancellationToken);
    }

    public Task<Result> DeleteAsync(Guid id, long expectedRevision, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async Task<Result> (token) =>
        {
            await repository.LockAsync(id, token);
            var connection = await repository.GetAsync(id, token);
            if (connection is null)
            {
                return ExternalDatabaseErrors.NotFound;
            }

            if (connection.Revision != expectedRevision)
            {
                return ExternalDatabaseErrors.RevisionConflict;
            }

            repository.Remove(connection);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken);

    private async Task<Result<ExternalDatabaseConnectionResponse>> SaveCoreAsync(SaveExternalDatabaseRequest request,
        ExternalDatabaseTarget target, ExternalDatabaseServerCertificate? certificate, CancellationToken cancellationToken)
    {
        if (request.Id is not { } id)
        {
            if (target.TlsMode == ExternalDatabaseTlsMode.PinnedServerCertificate && certificate is null)
            {
                return FieldErrors.On(ExternalDatabaseErrors.ServerCertificateRequired, ServerCertificateField);
            }

            var newId = Guid.CreateVersion7();
            var connection = new ExternalDatabaseConnection(newId, request.Code.Trim(), request.Name.Trim(),
                target, certificate, passwords.Protect(newId, request.Password!), request.IsEnabled);
            repository.Add(connection);
            return ExternalDatabaseConnectionResponse.From(connection);
        }

        await repository.LockAsync(id, cancellationToken);
        var current = await repository.GetAsync(id, cancellationToken);
        if (current is null)
        {
            return ExternalDatabaseErrors.NotFound;
        }

        if (current.Revision != request.ExpectedRevision)
        {
            return ExternalDatabaseErrors.RevisionConflict;
        }

        var password = string.IsNullOrWhiteSpace(request.Password) ? null : passwords.Protect(id, request.Password);
        var updated = current.Update(request.Code.Trim(), request.Name.Trim(), target, certificate, password, request.IsEnabled);
        if (updated.IsFailure)
        {
            return FieldErrors.On(updated.Error,
                updated.Error == ExternalDatabaseErrors.ServerCertificateRequired ? ServerCertificateField : "password");
        }

        return ExternalDatabaseConnectionResponse.From(current);
    }

    // The browser sends the file as it is, in base64: a .cer may be binary or text. A larger file does not fit the buffer.
    private static Result<ExternalDatabaseServerCertificate> ReadServerCertificate(string content)
    {
        var file = new byte[ExternalDatabaseServerCertificate.MaxFileBytes];
        return Convert.TryFromBase64String(content.Trim(), file, out var length)
            ? ExternalDatabaseServerCertificate.Read(file.AsSpan(0, length))
            : ExternalDatabaseErrors.ServerCertificateUnreadable;
    }
}
