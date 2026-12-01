using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La reserva del envío sobre PostgreSQL: la fila tomada con <c>FOR NO KEY UPDATE SKIP LOCKED</c> y la reserva guardada no
/// dejan que dos scopes tomen el mismo pedido. Ninguna prueba llama a Jira.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskDispatchReservationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_scopes_reserving_the_same_request_at_once_take_it_only_once()
    {
        var request = NewRequest([]);
        try
        {
            await AddAsync(request, []);

            var works = await Task.WhenAll(ReserveAsync(request.Id), ReserveAsync(request.Id));

            var taken = Assert.Single(works, work => work is not null);
            Assert.Equal(taken!.Owner, await LeaseOwnerAsync(request.Id));
            Assert.Null(await ReserveAsync(request.Id));
        }
        finally
        {
            await RemoveAsync(request.Id, []);
        }
    }

    [Fact]
    public async Task A_request_whose_row_another_transaction_holds_is_skipped_without_waiting()
    {
        var request = NewRequest([]);
        try
        {
            await AddAsync(request, []);

            await factory.InTransactionAsync(async services =>
            {
                Assert.NotNull(await services.GetRequiredService<IHelpdeskRequestRepository>().GetForDispatchAsync(request.Id, Ct));
                Assert.Null(await ReserveAsync(request.Id));
            });

            Assert.Null(await LeaseOwnerAsync(request.Id));
            Assert.NotNull(await ReserveAsync(request.Id));
        }
        finally
        {
            await RemoveAsync(request.Id, []);
        }
    }

    [Fact]
    public async Task The_reader_lists_a_due_request_until_it_is_reserved_and_its_screenshots_with_their_files()
    {
        var files = new[] { NewFile("image/png"), NewFile("image/jpeg") };
        var request = NewRequest([files[0].Id, files[1].Id]);
        try
        {
            await AddAsync(request, files);

            Assert.Contains(request.Id, await DueIdsAsync());
            var work = await ReserveAsync(request.Id);
            Assert.DoesNotContain(request.Id, await DueIdsAsync());

            Assert.NotNull(work);
            Assert.Equal(
                [
                    new HelpdeskDispatchCapture($"captura-1-{files[0].Id:D}.png", files[0].StorageKey, "image/png"),
                    new HelpdeskDispatchCapture($"captura-2-{files[1].Id:D}.jpg", files[1].StorageKey, "image/jpeg"),
                ],
                work.Captures);
            Assert.Equal(["cliente-pruebas", $"pedido-{request.Id:D}"], work.Draft.Labels);
        }
        finally
        {
            await RemoveAsync(request.Id, files);
        }
    }

    private Task<HelpdeskDispatchWorkResponse?> ReserveAsync(Guid requestId) => factory.ExecuteScopeAsync(services =>
        services.GetRequiredService<IHelpdeskDispatchService>().ReserveAsync(requestId, Ct));

    private Task<IReadOnlyList<Guid>> DueIdsAsync() => factory.ExecuteScopeAsync(services =>
        services.GetRequiredService<IHelpdeskRequestReader>().ListDueIdsAsync(factory.Clock.GetUtcNow().UtcDateTime, 1000, Ct));

    private Task<Guid?> LeaseOwnerAsync(Guid requestId) => factory.ExecuteDbContextAsync(dbContext =>
        dbContext.Set<HelpdeskRequest>().AsNoTracking().Where(row => row.Id == requestId).Select(row => row.LeaseOwner).SingleAsync(Ct));

    private Task AddAsync(HelpdeskRequest request, IReadOnlyCollection<StoredFile> files) => factory.InTransactionAsync(services =>
    {
        var fileRepository = services.GetRequiredService<IStoredFileRepository>();
        foreach (var file in files) fileRepository.Add(file);
        services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
        return Task.CompletedTask;
    });

    // Due since long ago: its first attempt was at creation.
    private static HelpdeskRequest NewRequest(IReadOnlyList<Guid> files) =>
        HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda el formulario", "Al apretar Guardar no pasa nada.",
            Guid.CreateVersion7(), "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", files,
            DateTime.UnixEpoch).Value;

    private static StoredFile NewFile(string contentType) => StoredFile.Create(Guid.CreateVersion7(), "captura", contentType, 10,
        new string('0', 64), "tests/helpdesk/" + Guid.CreateVersion7().ToString("N"), null);

    private Task RemoveAsync(Guid requestId, IReadOnlyCollection<StoredFile> files) => factory.InTransactionAsync(async services =>
    {
        var dbContext = services.GetRequiredService<ApplicationDbContext>();
        var request = await dbContext.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == requestId, Ct);
        if (request is not null) dbContext.Remove(request);
        var ids = files.Select(file => file.Id).ToArray();
        dbContext.RemoveRange(await dbContext.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
