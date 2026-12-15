using System.Globalization;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// La retención de los mensajes (sección 6.5 del spec y "Cuánto tiempo los guardamos" de la política de privacidad): a
/// los 90 días se borra el texto y queda el registro del mensaje, con su fecha, su tipo y su estado. En el arnés no corre
/// sola: los tests la llaman con <see cref="WhatsAppMessageRetentionService.ClearExpiredTextsAsync"/>. Todos los tests
/// comparten la base y una corrida vacía los mensajes viejos de todos, así que cada test mira solo sus filas.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppMessageRetentionTests(ApiFactory factory)
{
    private const int RetentionDays = 90;

    private const string CategoryName = "ArquitecturaBase.Infrastructure.Modules.WhatsApp.WhatsAppMessageRetentionService";

    private const string JobCategoryName = "ArquitecturaBase.Infrastructure.Modules.WhatsApp.WhatsAppMessageRetentionJob";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTime Now => factory.Clock.GetUtcNow().UtcDateTime;

    private DateTime Expired => Now.AddDays(-RetentionDays).AddMinutes(-1);

    [Fact]
    public async Task Inbound_and_outbound_messages_older_than_the_retention_lose_their_text_and_keep_the_rest_of_the_row()
    {
        var contact = await AddContactAsync();
        var text = Inbound(contact, "Hola, quiero entrar", Expired);
        text.MarkProcessed(Expired.AddSeconds(5));
        var button = WhatsAppMessage.Inbound(
            contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, "Crear cuenta", "CREATE_ACCOUNT", Expired);
        button.MarkProcessed(Expired.AddSeconds(6));
        var read = WhatsAppMessage.Outbound(
            contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Interactive, "[enlace de ingreso] Entrar", Expired);
        read.ApplyStatus(WhatsAppMessageStatus.Read, Expired.AddMinutes(1), errorCode: null);

        // Un código mandado a un número que nunca le escribió al bot: saliente y sin contacto.
        var failed = WhatsAppMessage.Outbound(
            contactId: null, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Template, "[código]", Expired);
        failed.ApplyStatus(WhatsAppMessageStatus.Failed, Expired.AddSeconds(2), errorCode: 131026);
        await AddAsync(text, button, read, failed);
        var before = await RowsAsync(text, button, read, failed);

        await ClearExpiredTextsAsync();

        var after = await RowsAsync(text, button, read, failed);
        Assert.All(before, row => Assert.NotNull(row.Body));
        Assert.Equal(before.Select(row => row with { Body = null }), after);
    }

    [Theory]
    [InlineData(WhatsAppFlowCaptureState.Completed)]
    [InlineData(WhatsAppFlowCaptureState.Rejected)]
    [InlineData(WhatsAppFlowCaptureState.Unrecognized)]
    public async Task Expired_processed_flow_replies_lose_the_ciphertext_and_keep_the_capture_result(
        WhatsAppFlowCaptureState state)
    {
        var contact = await AddContactAsync();
        byte[] payload = [1, 2, 3];
        var expired = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(),
            WhatsAppMessageKind.FlowReply, null, null, Expired, payload);
        var pending = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(),
            WhatsAppMessageKind.FlowReply, null, null, Expired, payload);
        var recent = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(),
            WhatsAppMessageKind.FlowReply, null, null, Now.AddDays(-1), payload);
        Guid? recordId = state == WhatsAppFlowCaptureState.Completed ? Guid.NewGuid() : null;
        var number = recordId.HasValue ? "RET-000001" : null;
        var error = recordId.HasValue ? null : "WhatsApp.FlowSession.Invalid";
        Assert.True(expired.SetFlowReplyCapture(state, recordId, number, error));
        expired.MarkProcessed(Expired.AddSeconds(1));
        Assert.True(recent.SetFlowReplyCapture(state, recordId, number, error));
        recent.MarkProcessed(Now);
        await AddAsync(expired, pending, recent);
        var before = await RowsAsync(expired, pending, recent);

        await ClearExpiredTextsAsync();

        Assert.Equal(before, await RowsAsync(expired, pending, recent));
        var ids = new[] { expired.Id, pending.Id, recent.Id };
        var rows = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>()
            .AsNoTracking().Where(message => ids.Contains(message.Id)).ToListAsync(Ct));
        var cleared = Assert.Single(rows, message => message.Id == expired.Id);
        Assert.Null(cleared.ProtectedFlowResponse);
        Assert.Equal(state, cleared.FlowCaptureState);
        Assert.Equal(recordId, cleared.FlowRecordId);
        Assert.Equal(number, cleared.FlowRecordNumber);
        Assert.Equal(error, cleared.FlowCaptureErrorCode);
        Assert.Equal(payload, Assert.Single(rows, message => message.Id == pending.Id).ProtectedFlowResponse);
        Assert.Equal(payload, Assert.Single(rows, message => message.Id == recent.Id).ProtectedFlowResponse);

        await ClearExpiredTextsAsync();

        var after = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>()
            .AsNoTracking().SingleAsync(message => message.Id == expired.Id, Ct));
        Assert.Null(after.ProtectedFlowResponse);
        Assert.Equal(number, after.FlowRecordNumber);
    }

    // W3 (task 22): what the person shared goes with the body: the point and the address of a place, and the name and the phones of a
    // contact, also a card that brought neither (its empty list). The message keeps its kind, and a younger one keeps everything.
    [Fact]
    public async Task Shared_places_and_contacts_older_than_the_retention_lose_what_was_shared_and_keep_their_kind()
    {
        var contact = await AddContactAsync();
        var place = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Location, null, null, Expired);
        place.RecordLocation(-32.947102m, -60.638955m, "Bv. Oroño 1234, Rosario");
        var card = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Contact, null, null, Expired);
        card.RecordContact("Ana Gómez", ["+54 9 341 365-4813", "+54 341 444-5566"]);
        var bare = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Contact, null, null, Expired);
        bare.RecordContact(null, []);
        var recent = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Contact, null, null, Now.AddDays(-1));
        recent.RecordContact("Bruno Díaz", ["+54 351 555-0000"]);
        await AddAsync(place, card, bare, recent);

        var first = await ClearExpiredTextsAsync();
        var second = await ClearExpiredTextsAsync();

        var after = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>().AsNoTracking()
            .Where(message => message.ContactId == contact.Id).ToDictionaryAsync(message => message.Id, Ct));
        Assert.Equal((WhatsAppMessageKind.Location, (decimal?)null, (decimal?)null, (string?)null),
            (after[place.Id].Kind, after[place.Id].Latitude, after[place.Id].Longitude, after[place.Id].LocationAddress));
        Assert.All(new[] { after[card.Id], after[bare.Id] }, message =>
            Assert.Equal((WhatsAppMessageKind.Contact, (string?)null, (string?)null), (message.Kind, message.ContactName, message.ContactPhonesJson)));
        Assert.Equal("Bruno Díaz", after[recent.Id].ContactName);
        Assert.Equal(["+54 351 555-0000"], System.Text.Json.JsonSerializer.Deserialize<string[]>(after[recent.Id].ContactPhonesJson ?? "null") ?? []);
        Assert.True(first >= 3);
        Assert.Equal(0, second);
    }

    [Fact]
    public async Task Messages_younger_than_the_retention_keep_their_text()
    {
        var contact = await AddContactAsync();
        var almost = Inbound(contact, "Casi viejo", Now.AddDays(-RetentionDays).AddMinutes(1));
        var recent = Inbound(contact, "De ayer", Now.AddDays(-1));
        var answer = WhatsAppMessage.Outbound(
            contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, "Por ahora este chat solo sirve para entrar.", Now.AddDays(-89));
        var old = Inbound(contact, "Viejo", Expired);
        await AddAsync(almost, recent, answer, old);

        await ClearExpiredTextsAsync();

        var after = await RowsAsync(almost, recent, answer, old);
        Assert.Equal(["Casi viejo", "De ayer", "Por ahora este chat solo sirve para entrar.", null], after.Select(row => row.Body));
    }

    /// <summary>La política conserva el contacto (número, identificador y nombre de perfil) hasta que la persona pida borrarlo.</summary>
    [Fact]
    public async Task Contacts_are_not_touched()
    {
        var contact = await AddContactAsync();
        await AddAsync(Inbound(contact, "Hola", Expired));
        var before = await ContactRowAsync(contact);

        await ClearExpiredTextsAsync();

        Assert.Equal(before, await ContactRowAsync(contact));
    }

    /// <summary>Deja afuera los que ya no tienen texto: la segunda corrida no encuentra nada ni cambia nada.</summary>
    [Fact]
    public async Task Running_it_twice_changes_nothing_the_second_time()
    {
        var contact = await AddContactAsync();
        var old = Inbound(contact, "Hola", Expired);
        var photo = WhatsAppMessage.Inbound(
            contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Media, body: null, replyId: null, Expired);
        await AddAsync(old, photo);

        var first = await ClearExpiredTextsAsync();
        var afterFirst = await RowsAsync(old, photo);
        var second = await ClearExpiredTextsAsync();

        Assert.True(first >= 1);
        Assert.Equal(0, second);
        Assert.Equal(afterFirst, await RowsAsync(old, photo));
    }

    [Fact]
    public async Task The_retention_days_are_the_ones_of_the_settings()
    {
        // RC3-A: «Conservar el contenido de los mensajes» of Configuración › WhatsApp, read on each run (the saved row, in
        // WhatsAppSettingsEndpointsTests, which has a base of its own).
        var contact = await AddContactAsync();
        var older = Inbound(contact, "Hace 31 días", Now.AddDays(-31));
        var younger = Inbound(contact, "Hace 29 días", Now.AddDays(-29));
        await AddAsync(older, younger);
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IWhatsAppSettingsReader>();
            services.AddScoped<IWhatsAppSettingsReader>(_ => new FixedWhatsAppSettingsReader(30));
        }));

        await api.Services.GetRequiredService<WhatsAppMessageRetentionService>().ClearExpiredTextsAsync(Ct);

        Assert.Equal([null, "Hace 29 días"], (await RowsAsync(older, younger)).Select(row => row.Body));
    }

    /// <summary>
    /// Es una obligación de la política de privacidad: la tabla puede tener mensajes de antes de apagar WhatsApp, y su
    /// texto se tiene que borrar igual. Con el servidor de Hangfire prendido (MW6, ADR 0039): el arranque registra el job
    /// recurrente aunque WhatsApp esté apagado y el trabajador en segundo plano vacía el texto vencido.
    /// </summary>
    [Fact]
    public async Task With_whatsapp_off_the_retention_still_runs_in_the_background_and_clears_old_texts()
    {
        var contact = await AddContactAsync();
        var old = Inbound(contact, "De cuando estaba prendido", Expired);
        await AddAsync(old);
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("WhatsApp:PhoneNumberId", "")
            .UseSetting("Hangfire:RunServerInBackground", "true"));

        Assert.False(api.Services.GetRequiredService<IWhatsAppAvailability>().IsEnabled);

        var retentionJob = api.Services.GetRequiredService<WhatsAppMessageRetentionJob>();
        Assert.Contains(api.Services.GetServices<IHangfireRecurringJob>(), job => ReferenceEquals(job, retentionJob));

        var storage = api.Services.GetRequiredService<JobStorage>();
        RecurringJobDto? registered = null;
        await WaitUntilAsync(() =>
        {
            using var connection = storage.GetConnection();
            registered = connection.GetRecurringJobs().SingleOrDefault(job => job.Id == WhatsAppMessageRetentionJob.Id);
            return Task.FromResult(registered?.Job is not null);
        });

        // Nadie llama a ClearExpiredTextsAsync: el trabajador de Hangfire ejecuta el job registrado al arrancar.
        _ = api.Services.GetRequiredService<IBackgroundJobClient>().Create(registered!.Job!, new EnqueuedState());
        await WaitUntilAsync(async () => (await RowsAsync(old))[0].Body is null);
    }

    /// <summary>
    /// Fuera de los tests corre desde Hangfire una vez por día en UTC (<c>30 2 * * *</c>, MW6). Con un reloj propio, así mover un
    /// día no mueve el de los demás tests.
    /// </summary>
    [Fact]
    public async Task In_the_background_it_runs_at_startup_and_then_once_a_day()
    {
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var contact = await AddContactAsync();
        var old = Inbound(contact, "Viejo", Expired);
        var almost = Inbound(contact, "Casi viejo", Now.AddDays(-RetentionDays).AddHours(1));
        await AddAsync(old, almost);

        await using var api = factory.WithWebHostBuilder(builder => builder
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }));

        await api.Services.GetRequiredService<HangfireRecurringJobRegistrar>().RegisterAllAsync(Ct);
        using (var connection = api.Services.GetRequiredService<JobStorage>().GetConnection())
        {
            var stored = Assert.Single(connection.GetRecurringJobs(), candidate => candidate.Id == WhatsAppMessageRetentionJob.Id);
            Assert.Equal("30 2 * * *", stored.Cron);
            Assert.Equal("UTC", stored.TimeZoneId);
        }

        var job = api.Services.GetRequiredService<WhatsAppMessageRetentionJob>();
        await job.RunAsync(Ct);

        Assert.Null((await RowsAsync(old))[0].Body);
        Assert.Equal("Casi viejo", (await RowsAsync(almost))[0].Body);

        // Antes de cumplir su plazo de retención, aunque corra una vuelta extra no lo vacía; al día siguiente sí.
        clock.Advance(TimeSpan.FromMinutes(59));
        await job.RunAsync(Ct);
        Assert.Equal("Casi viejo", (await RowsAsync(almost))[0].Body);

        clock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromMinutes(59));
        await job.RunAsync(Ct);
        Assert.Null((await RowsAsync(almost))[0].Body);
    }

    /// <summary>
    /// Un error (acá, una base que no existe) se registra sanitizado y la corrida siguiente vuelve a intentarlo: una falla de
    /// retención nunca apaga la Api (MW6, H10).
    /// </summary>
    [Fact]
    public async Task A_failed_run_is_logged_and_retried_the_next_day_without_stopping_the_api()
    {
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", factory.NewDatabaseConnectionString("retention"))
            .ConfigureLogging(logging => logging.AddFakeLogging())
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }));
        var collector = api.Services.GetFakeLogCollector();
        var job = api.Services.GetRequiredService<WhatsAppMessageRetentionJob>();

        _ = await Assert.ThrowsAsync<SanitizedJobException>(() => job.RunAsync(Ct));
        Assert.Equal(1, Failures(collector));

        clock.Advance(TimeSpan.FromDays(1));
        _ = await Assert.ThrowsAsync<SanitizedJobException>(() => job.RunAsync(Ct));
        Assert.Equal(2, Failures(collector));

        Assert.False(api.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
    }

    /// <summary>Dice cuántos mensajes vació y con qué plazo; nunca un texto ni un dato de la persona (reglas del plan).</summary>
    [Fact]
    public async Task The_log_says_how_many_texts_were_cleared_and_never_carries_a_text()
    {
        const string PrivateText = "Texto-privado-retencion-5521";
        var contact = await AddContactAsync();
        await AddAsync(Inbound(contact, PrivateText, Expired));
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Logging:LogLevel:Default", "Trace")
            .ConfigureLogging(logging => logging.AddFakeLogging()));

        var cleared = await api.Services.GetRequiredService<WhatsAppMessageRetentionService>().ClearExpiredTextsAsync(Ct);

        var records = api.Services.GetFakeLogCollector().GetSnapshot();
        var summary = Assert.Single(records, record => record.Category == CategoryName);
        Assert.Equal(LogLevel.Information, summary.Level);
        Assert.True(cleared >= 1);
        Assert.Equal(cleared.ToString(CultureInfo.InvariantCulture), summary.GetStructuredStateValue("Count"));
        Assert.Equal(RetentionDays.ToString(CultureInfo.InvariantCulture), summary.GetStructuredStateValue("RetentionDays"));

        string[] secrets = [PrivateText, contact.WaId!, contact.UserIdentifier!, contact.ProfileName!];
        var logged = records.Select(record => string.Join(
            "\n",
            [
                record.Message,
                record.Exception?.ToString() ?? string.Empty,
                .. record.StructuredState?.Select(pair => pair.Value ?? string.Empty) ?? [],
            ]));
        Assert.DoesNotContain(logged, text => secrets.Any(secret => text.Contains(secret, StringComparison.Ordinal)));
    }

    private static int Failures(FakeLogCollector collector) =>
        collector.GetSnapshot().Count(record => record.Category == JobCategoryName && record.Level == LogLevel.Error);

    private Task<int> ClearExpiredTextsAsync() =>
        factory.Services.GetRequiredService<WhatsAppMessageRetentionService>().ClearExpiredTextsAsync(Ct);

    private static WhatsAppMessage Inbound(WhatsAppContact contact, string body, DateTime occurredAtUtc) =>
        WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, body, replyId: null, occurredAtUtc);

    private async Task<WhatsAppContact> AddContactAsync()
    {
        var contact = WhatsAppContact.Create(MetaWebhook.UniqueWaId(), MetaWebhook.UniqueBsuid(), "Perfil Retención", Expired);
        await factory.ExecuteDbContextAsync(db =>
        {
            db.Set<WhatsAppContact>().Add(contact);
            return db.SaveChangesAsync(Ct);
        });

        return contact;
    }

    private Task<int> AddAsync(params WhatsAppMessage[] messages) =>
        factory.ExecuteDbContextAsync(db =>
        {
            db.Set<WhatsAppMessage>().AddRange(messages);
            return db.SaveChangesAsync(Ct);
        });

    /// <summary>Las filas, en el orden de <paramref name="messages"/>, tal como están en la base.</summary>
    private async Task<List<MessageRow>> RowsAsync(params WhatsAppMessage[] messages)
    {
        var ids = messages.Select(message => message.Id).ToList();
        var rows = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>()
            .AsNoTracking()
            .Where(message => ids.Contains(message.Id))
            .ToListAsync(Ct));

        return [.. ids.Select(id => MessageRow.Of(rows.Single(row => row.Id == id)))];
    }

    private Task<ContactRow> ContactRowAsync(WhatsAppContact contact) =>
        factory.ExecuteDbContextAsync(async db => ContactRow.Of(
            await db.Set<WhatsAppContact>().AsNoTracking().SingleAsync(row => row.Id == contact.Id, Ct)));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        while (!await condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private sealed record MessageRow(
        Guid Id,
        Guid? ContactId,
        WhatsAppMessageDirection Direction,
        string WaMessageId,
        WhatsAppMessageKind Kind,
        string? Body,
        string? ReplyId,
        DateTime OccurredAtUtc,
        DateTime? ProcessedAtUtc,
        WhatsAppMessageStatus? Status,
        DateTime? StatusAtUtc,
        int? ErrorCode)
    {
        public static MessageRow Of(WhatsAppMessage message) => new(
            message.Id,
            message.ContactId,
            message.Direction,
            message.WaMessageId,
            message.Kind,
            message.Body,
            message.ReplyId,
            message.OccurredAtUtc,
            message.ProcessedAtUtc,
            message.Status,
            message.StatusAtUtc,
            message.ErrorCode);
    }

    private sealed record ContactRow(string? WaId, string? UserIdentifier, string? ProfileName, Guid? UserId, DateTime LastInboundAtUtc)
    {
        public static ContactRow Of(WhatsAppContact contact) =>
            new(contact.WaId, contact.UserIdentifier, contact.ProfileName, contact.UserId, contact.LastInboundAtUtc);
    }
}
