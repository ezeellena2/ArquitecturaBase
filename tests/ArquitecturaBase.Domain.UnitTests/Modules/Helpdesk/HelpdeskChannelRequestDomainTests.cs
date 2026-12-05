using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskChannelRequestDomainTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc);
    private static readonly Guid RequesterId = Guid.Parse("01938f2c-0000-7000-8000-000000000010");
    private static readonly Guid ProposalId = Guid.Parse("01938f2c-0000-7000-8000-000000000020");

    [Fact]
    public void App_requests_keep_app_origin_without_proposal_id()
    {
        var created = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "El listado tarda en abrir",
            "Al filtrar por fecha queda girando.",
            RequesterId,
            "Ana Gómez",
            "ana@example.com",
            "Formularios",
            "/forms",
            lastTraceId: null,
            "abc1234",
            [],
            Now);

        Assert.True(created.IsSuccess);
        Assert.Equal(HelpdeskRequestOrigin.App, created.Value.Origin);
        Assert.Null(created.Value.ProposalId);
        Assert.Equal(("Formularios", "/forms"), (created.Value.ScreenName, created.Value.ScreenPath));
    }

    [Fact]
    public void Channel_request_records_whatsapp_origin_and_proposal_id_with_empty_screen()
    {
        var firstFile = Guid.NewGuid();
        var secondFile = Guid.NewGuid();

        var created = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Improvement,
            "  Exportar listado filtrado  ",
            "  Necesito bajar en planilla lo que filtré.  ",
            RequesterId,
            "Ana Gómez",
            "ana@example.com",
            HelpdeskRequestOrigin.WhatsApp,
            ProposalId,
            "abc1234",
            [firstFile, secondFile],
            Now);

        Assert.True(created.IsSuccess);
        var request = created.Value;
        Assert.Equal(HelpdeskRequestOrigin.WhatsApp, request.Origin);
        Assert.Equal(ProposalId, request.ProposalId);
        Assert.Equal(("", ""), (request.ScreenName, request.ScreenPath));
        Assert.Null(request.LastTraceId);
        Assert.Null(request.VideoFileId);
        Assert.Equal(HelpdeskRequestType.Improvement, request.Type);
        Assert.Equal("Exportar listado filtrado", request.Title);
        Assert.Equal("Necesito bajar en planilla lo que filtré.", request.Description);
        Assert.Equal([firstFile, secondFile], request.Attachments.OrderBy(a => a.Position).Select(a => a.StoredFileId));
    }

    [Fact]
    public void Channel_request_rejects_app_origin_empty_proposal_and_invalid_fields()
    {
        var appOrigin = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem, "Título válido", "Descripción válida",
            RequesterId, "Ana Gómez", "ana@example.com", HelpdeskRequestOrigin.App, ProposalId, "abc1234", [], Now);
        Assert.True(appOrigin.IsFailure);
        Assert.Equal(HelpdeskRequestErrors.OriginInvalid, appOrigin.Error);

        // «Sistema» is not a channel: it has no person, and only CreateSystem makes one.
        var systemOrigin = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem, "Título válido", "Descripción válida",
            RequesterId, "Ana Gómez", "ana@example.com", HelpdeskRequestOrigin.System, ProposalId, "abc1234", [], Now);
        Assert.Equal(HelpdeskRequestErrors.OriginInvalid, systemOrigin.Error);

        var emptyProposal = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem, "Título válido", "Descripción válida",
            RequesterId, "Ana Gómez", "ana@example.com", HelpdeskRequestOrigin.WhatsApp, Guid.Empty, "abc1234", [], Now);
        Assert.True(emptyProposal.IsFailure);
        Assert.Equal(HelpdeskRequestErrors.ProposalInvalid, emptyProposal.Error);

        var multilineTitle = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem, "Línea uno\nLínea dos", "Descripción válida",
            RequesterId, "Ana Gómez", "ana@example.com", HelpdeskRequestOrigin.WhatsApp, ProposalId, "abc1234", [], Now);
        Assert.True(multilineTitle.IsFailure);
        Assert.Equal(HelpdeskRequestErrors.TitleInvalid, multilineTitle.Error);

        var nonStorableDescription = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem, "Título válido", "Con nulo\0adentro",
            RequesterId, "Ana Gómez", "ana@example.com", HelpdeskRequestOrigin.WhatsApp, ProposalId, "abc1234", [], Now);
        Assert.True(nonStorableDescription.IsFailure);
        Assert.Equal(HelpdeskRequestErrors.DescriptionInvalid, nonStorableDescription.Error);
    }
}
