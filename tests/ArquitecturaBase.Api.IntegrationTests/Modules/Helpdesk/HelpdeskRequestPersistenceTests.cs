using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>El pedido en la cadena única de migraciones: se guarda con sus capturas y se vuelve a leer con ellas.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestPersistenceTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_with_two_screenshots_is_saved_and_read_back_with_them()
    {
        var requester = Guid.CreateVersion7();
        var files = new[] { NewFile(requester), NewFile(requester) };
        var request = NewRequest(requester, [files[0].Id, files[1].Id]);
        try
        {
            await factory.InTransactionAsync(services =>
            {
                var fileRepository = services.GetRequiredService<IStoredFileRepository>();
                foreach (var file in files) fileRepository.Add(file);
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.CompletedTask;
            });

            var saved = await factory.ExecuteScopeAsync(services =>
                services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(request.Id, Ct));

            Assert.NotNull(saved);
            Assert.Equal(
                (HelpdeskRequestType.Improvement, "Exportar a planilla", requester, "Ana Pruebas", HelpdeskRequestState.Sending),
                (saved.Type, saved.Title, saved.RequesterUserId, saved.RequesterName, saved.State));
            Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime, saved.CreatedAtUtc);
            Assert.Equal(
                [(files[0].Id, 0), (files[1].Id, 1)],
                saved.Attachments.OrderBy(x => x.Position).Select(x => (x.StoredFileId, x.Position)));
        }
        finally
        {
            await RemoveAsync(request.Id, files);
        }
    }

    [Fact]
    public async Task Two_requests_do_not_keep_the_same_ticket()
    {
        var requester = Guid.CreateVersion7();
        var first = NewRequest(requester, []);
        var second = NewRequest(requester, []);
        var key = "SOP-" + Random.Shared.Next(1, int.MaxValue);
        try
        {
            first.RecordTicket(key);
            await factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(first);
                return Task.CompletedTask;
            });

            second.RecordTicket(key);
            await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => factory.InTransactionAsync(services =>
            {
                services.GetRequiredService<IHelpdeskRequestRepository>().Add(second);
                return Task.CompletedTask;
            }));
        }
        finally
        {
            await RemoveAsync(first.Id, []);
        }
    }

    private static HelpdeskRequest NewRequest(Guid requester, IReadOnlyList<Guid> files) =>
        HelpdeskRequest.Create(
            HelpdeskRequestType.Improvement,
            "Exportar a planilla",
            "Quisiera bajar la lista de pedidos.",
            requester,
            "Ana Pruebas",
            "ana@example.com",
            "Pedidos",
            "/orders",
            null,
            "abc1234",
            files,
            DateTime.UnixEpoch).Value;

    private static StoredFile NewFile(Guid owner)
    {
        var key = "tests/helpdesk/" + Guid.CreateVersion7().ToString("N");
        return StoredFile.Create(owner, "captura.png", "image/png", 10, new string('0', 64), key, null);
    }

    private Task RemoveAsync(Guid requestId, IReadOnlyCollection<StoredFile> files) => factory.InTransactionAsync(async services =>
    {
        var dbContext = services.GetRequiredService<ApplicationDbContext>();
        var request = await dbContext.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == requestId, Ct);
        if (request is not null) dbContext.Remove(request);
        var ids = files.Select(file => file.Id).ToArray();
        dbContext.RemoveRange(await dbContext.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
