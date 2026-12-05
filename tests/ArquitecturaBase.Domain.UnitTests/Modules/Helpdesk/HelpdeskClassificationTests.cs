using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>
/// La clasificación del pedido con IA (fase 5): sin decidir, pedida con sus opciones, clasificada entre ellas o sin
/// clasificar con su motivo, y los topes de lo que se guarda; la espera a la IA y el rechazo de Jira en la cola del envío.
/// </summary>
public sealed class HelpdeskClassificationTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Operation = Guid.CreateVersion7();

    private static readonly HelpdeskClassificationOptions Options = new(
        [
            new("10001", "Formularios", "Cargar, guardar y publicar formularios."),
            new("10002", "Usuarios", "Cuentas, roles e ingreso."),
        ],
        [
            new("1", "Highest", "Nadie puede trabajar."),
            new("3", "Medium", "Molesta, pero hay otra forma de hacerlo."),
        ]);

    [Fact]
    public void A_new_request_starts_undecided_and_without_classification()
    {
        var request = NewRequest();

        Assert.Equal(HelpdeskClassificationState.Undecided, request.ClassificationState);
        Assert.Null(request.ClassificationOperationId);
        Assert.Null(request.ClassificationRequestedAtUtc);
        Assert.Null(request.ClassificationOptions);
        Assert.Null(request.UnclassifiedReason);
        AssertNoChoice(request);
    }

    [Fact]
    public void Requesting_the_classification_keeps_the_operation_when_it_was_requested_and_the_options()
    {
        var request = NewRequest();

        Assert.True(request.RequestClassification(Operation, Options, Now).IsSuccess);

        Assert.Equal(HelpdeskClassificationState.Requested, request.ClassificationState);
        Assert.Equal(Operation, request.ClassificationOperationId);
        Assert.Equal(Now, request.ClassificationRequestedAtUtc);
        Assert.NotNull(request.ClassificationOptions);
        Assert.Equal(Options.Components, request.ClassificationOptions.Components);
        Assert.Equal(Options.Priorities, request.ClassificationOptions.Priorities);
        Assert.Null(request.UnclassifiedReason);
        AssertNoChoice(request);
    }

    [Fact]
    public void The_classification_is_not_requested_twice()
    {
        var requested = Requested();
        AssertError(requested.RequestClassification(Guid.CreateVersion7(), Options, Now.AddSeconds(5)),
            "Helpdesk.Request.ClassificationAlreadyRequested", ErrorType.Conflict);
        Assert.Equal((Operation, Now), (requested.ClassificationOperationId, requested.ClassificationRequestedAtUtc));

        var classified = Requested();
        Assert.True(classified.Classify("10001", "3", "Falla al guardar un formulario.").IsSuccess);
        AssertError(classified.RequestClassification(Guid.CreateVersion7(), Options, Now), "Helpdesk.Request.ClassificationAlreadyRequested", ErrorType.Conflict);

        var unclassified = NewRequest();
        Assert.True(unclassified.MarkUnclassified(HelpdeskUnclassifiedReason.NoAssistant).IsSuccess);
        AssertError(unclassified.RequestClassification(Guid.CreateVersion7(), Options, Now), "Helpdesk.Request.ClassificationAlreadyRequested", ErrorType.Conflict);
        Assert.Equal(HelpdeskClassificationState.Unclassified, unclassified.ClassificationState);
    }

    [Fact]
    public void A_request_that_already_has_a_ticket_is_not_classified()
    {
        var withTicket = NewRequest();
        Assert.True(withTicket.RecordTicket("SOP-140").IsSuccess);
        AssertError(withTicket.RequestClassification(Operation, Options, Now), "Helpdesk.Request.ClassificationAfterTicket", ErrorType.Conflict);
        AssertError(withTicket.MarkUnclassified(HelpdeskUnclassifiedReason.NoAssistant), "Helpdesk.Request.ClassificationAfterTicket", ErrorType.Conflict);
        Assert.Equal(HelpdeskClassificationState.Undecided, withTicket.ClassificationState);

        var requested = Requested();
        Assert.True(requested.RecordTicket("SOP-141").IsSuccess);
        AssertError(requested.Classify("10001", "3", "Falla al guardar."), "Helpdesk.Request.ClassificationAfterTicket", ErrorType.Conflict);
        AssertError(requested.MarkUnclassified(HelpdeskUnclassifiedReason.TimedOut), "Helpdesk.Request.ClassificationAfterTicket", ErrorType.Conflict);
        Assert.Equal(HelpdeskClassificationState.Requested, requested.ClassificationState);
    }

    [Fact]
    public void Without_components_or_priorities_it_is_not_requested_but_one_list_is_enough()
    {
        var empty = NewRequest();
        AssertError(empty.RequestClassification(Operation, new([], []), Now), "Helpdesk.Request.ClassificationOptionsMissing", ErrorType.Validation);
        Assert.Equal(HelpdeskClassificationState.Undecided, empty.ClassificationState);
        Assert.Null(empty.ClassificationOptions);

        var onlyComponents = NewRequest();
        Assert.True(onlyComponents.RequestClassification(Operation, new(Options.Components, []), Now).IsSuccess);
        Assert.True(onlyComponents.Classify("10002", null, "Es un problema de ingreso.").IsSuccess);

        var onlyPriorities = NewRequest();
        Assert.True(onlyPriorities.RequestClassification(Operation, new([], Options.Priorities), Now).IsSuccess);
        Assert.True(onlyPriorities.Classify(null, "1", "Nadie puede trabajar.").IsSuccess);
    }

    [Fact]
    public void The_options_keep_up_to_fifty_of_each_with_storable_names_and_descriptions_cut_to_their_limits()
    {
        var components = Enumerable.Range(1, HelpdeskRequest.MaxClassificationOptions + 10)
            .Select(i => new HelpdeskClassificationOption($"{10000 + i}", $"Área {i}", new string('d', HelpdeskRequest.MaxClassificationOptionDescriptionLength + 50)))
            .ToList();
        var priorities = Enumerable.Range(1, HelpdeskRequest.MaxClassificationOptions + 1)
            .Select(i => new HelpdeskClassificationOption($"{i}", new string('n', HelpdeskRequest.MaxClassificationOptionNameLength + 5), "Con\0nulo"))
            .ToList();
        var request = NewRequest();

        Assert.True(request.RequestClassification(Operation, new(components, priorities), Now).IsSuccess);

        var stored = request.ClassificationOptions!;
        Assert.Equal(components.Take(HelpdeskRequest.MaxClassificationOptions).Select(x => x.Id), stored.Components.Select(x => x.Id));
        Assert.Equal(priorities.Take(HelpdeskRequest.MaxClassificationOptions).Select(x => x.Id), stored.Priorities.Select(x => x.Id));
        Assert.All(stored.Components, x => Assert.Equal(HelpdeskRequest.MaxClassificationOptionDescriptionLength, x.Description.Length));
        Assert.All(stored.Priorities, x => Assert.Equal(HelpdeskRequest.MaxClassificationOptionNameLength, x.Name.Length));
        Assert.All(stored.Priorities, x => Assert.Equal("Connulo", x.Description));
        Assert.Equal("Área 1", stored.Components[0].Name);
    }

    [Fact]
    public void An_option_without_an_id_or_a_name_or_with_a_long_id_is_a_bug_and_throws()
    {
        var longId = new string('1', HelpdeskRequest.MaxClassificationOptionIdLength + 1);

        Assert.ThrowsAny<ArgumentException>(() => NewRequest().RequestClassification(Operation, new([new(" ", "Formularios", "")], []), Now));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest().RequestClassification(Operation, new([], [new("3", "", "")]), Now));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest().RequestClassification(Operation, new([new(longId, "Formularios", "")], []), Now));
        Assert.ThrowsAny<ArgumentException>(() => NewRequest().RequestClassification(Guid.Empty, Options, Now));
    }

    [Fact]
    public void Classifying_keeps_the_chosen_ids_with_the_names_of_the_stored_options_and_the_trimmed_reason()
    {
        var request = Requested();

        Assert.True(request.Classify("10001", "3", "  Falla al guardar un formulario.  ").IsSuccess);

        Assert.Equal(HelpdeskClassificationState.Classified, request.ClassificationState);
        Assert.Equal(
            ("10001", "Formularios", "3", "Medium", "Falla al guardar un formulario."),
            (request.ClassificationComponentId, request.ClassificationComponentName, request.ClassificationPriorityId,
                request.ClassificationPriorityName, request.ClassificationReason));
        Assert.Null(request.UnclassifiedReason);
        Assert.Equal(Operation, request.ClassificationOperationId);
        Assert.NotNull(request.ClassificationOptions);
    }

    [Fact]
    public void The_assistant_may_choose_no_component_or_no_priority()
    {
        var withoutComponent = Requested();
        Assert.True(withoutComponent.Classify(null, "1", "Ningún área describe el pedido.").IsSuccess);
        Assert.Equal((null, null, "1", "Highest"), (withoutComponent.ClassificationComponentId, withoutComponent.ClassificationComponentName,
            withoutComponent.ClassificationPriorityId, withoutComponent.ClassificationPriorityName));

        var withoutEither = Requested();
        Assert.True(withoutEither.Classify(null, null, "El pedido no dice qué pasa.").IsSuccess);
        Assert.Equal(HelpdeskClassificationState.Classified, withoutEither.ClassificationState);
        AssertNoChoice(withoutEither, reason: "El pedido no dice qué pasa.");
    }

    [Theory]
    [InlineData("99999", "3")]
    [InlineData("10001", "99")]
    [InlineData("3", null)]
    [InlineData(null, "10001")]
    [InlineData(" 10001", null)]
    [InlineData("", null)]
    public void A_choice_outside_the_stored_options_is_rejected_and_the_classification_keeps_waiting(string? componentId, string? priorityId)
    {
        var request = Requested();

        AssertError(request.Classify(componentId, priorityId, "Falla al guardar."), "Helpdesk.Request.ClassificationOptionInvalid", ErrorType.Validation);

        Assert.Equal(HelpdeskClassificationState.Requested, request.ClassificationState);
        AssertNoChoice(request);
    }

    [Fact]
    public void A_reason_that_is_missing_or_cannot_be_stored_is_rejected()
    {
        foreach (var reason in new[] { null, "", "   ", "Con el nulo\0", "Medio emoji \ud83d" })
        {
            var request = Requested();

            AssertError(request.Classify("10001", "3", reason), "Helpdesk.Request.ClassificationReasonInvalid", ErrorType.Validation);
            Assert.Equal(HelpdeskClassificationState.Requested, request.ClassificationState);
        }
    }

    [Fact]
    public void The_reason_has_up_to_two_hundred_characters()
    {
        var longest = new string('m', HelpdeskRequest.MaxClassificationReasonLength);

        var tooLong = Requested();
        AssertError(tooLong.Classify("10001", "3", longest + "m"), "Helpdesk.Request.ClassificationReasonInvalid", ErrorType.Validation);

        var fits = Requested();
        Assert.True(fits.Classify("10001", "3", longest).IsSuccess);
        Assert.Equal(longest, fits.ClassificationReason);
    }

    [Fact]
    public void Only_a_requested_classification_is_classified_once()
    {
        AssertError(NewRequest().Classify("10001", "3", "Falla al guardar."), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);

        var classified = Requested();
        Assert.True(classified.Classify("10001", "3", "Falla al guardar.").IsSuccess);
        AssertError(classified.Classify("10002", "1", "Otra cosa."), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);
        Assert.Equal(("10001", "3"), (classified.ClassificationComponentId, classified.ClassificationPriorityId));

        var timedOut = Requested();
        Assert.True(timedOut.MarkUnclassified(HelpdeskUnclassifiedReason.TimedOut).IsSuccess);
        AssertError(timedOut.Classify("10001", "3", "Llegó tarde."), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);
        Assert.Equal(HelpdeskClassificationState.Unclassified, timedOut.ClassificationState);
    }

    [Theory]
    [InlineData(HelpdeskUnclassifiedReason.NoAssistant)]
    [InlineData(HelpdeskUnclassifiedReason.NoOptions)]
    [InlineData(HelpdeskUnclassifiedReason.OptionsUnavailable)]
    public void Without_assistant_or_options_or_when_jira_refuses_them_it_stays_unclassified_before_requesting(HelpdeskUnclassifiedReason reason)
    {
        var request = NewRequest();

        Assert.True(request.MarkUnclassified(reason).IsSuccess);

        Assert.Equal((HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)reason), (request.ClassificationState, request.UnclassifiedReason));
        Assert.Null(request.ClassificationOptions);
        AssertError(Requested().MarkUnclassified(reason), "Helpdesk.Request.ClassificationAlreadyRequested", ErrorType.Conflict);
    }

    [Theory]
    [InlineData(HelpdeskUnclassifiedReason.AssistantFailed)]
    [InlineData(HelpdeskUnclassifiedReason.TimedOut)]
    [InlineData(HelpdeskUnclassifiedReason.OptionsTooLong)]
    public void When_the_assistant_fails_does_not_answer_in_time_or_the_options_do_not_fit_a_requested_classification_ends_unclassified(HelpdeskUnclassifiedReason reason)
    {
        var request = Requested();

        Assert.True(request.MarkUnclassified(reason).IsSuccess);

        Assert.Equal((HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)reason), (request.ClassificationState, request.UnclassifiedReason));
        Assert.Equal((Operation, Now), (request.ClassificationOperationId, request.ClassificationRequestedAtUtc));
        Assert.NotNull(request.ClassificationOptions);
        AssertError(NewRequest().MarkUnclassified(reason), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);
        AssertError(request.MarkUnclassified(reason), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);
    }

    [Fact]
    public void When_jira_rejects_the_fields_the_classification_ends_unclassified_without_them_and_keeps_the_options()
    {
        var request = Requested();
        Assert.True(request.Classify("10001", "3", "Falla al guardar.").IsSuccess);

        Assert.True(request.MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected).IsSuccess);

        Assert.Equal((HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)HelpdeskUnclassifiedReason.JiraRejected),
            (request.ClassificationState, request.UnclassifiedReason));
        AssertNoChoice(request);
        Assert.Equal(Operation, request.ClassificationOperationId);
        Assert.NotNull(request.ClassificationOptions);
        AssertError(request.MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected), "Helpdesk.Request.ClassificationNotChosen", ErrorType.Conflict);
        AssertError(Requested().MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected), "Helpdesk.Request.ClassificationNotChosen", ErrorType.Conflict);
        AssertError(NewRequest().MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected), "Helpdesk.Request.ClassificationNotChosen", ErrorType.Conflict);
    }

    [Fact]
    public void Waiting_for_the_assistant_releases_the_reservation_without_counting_an_attempt_and_looks_again_in_three_seconds()
    {
        var request = Requested();
        Assert.True(request.Reserve(Guid.CreateVersion7(), Now.AddMinutes(30), Now).IsSuccess);

        Assert.True(request.AwaitClassification(Now).IsSuccess);

        Assert.Equal(TimeSpan.FromSeconds(3), HelpdeskRequest.ClassificationRecheckDelay);
        Assert.Equal((0, (DateTime?)Now.AddSeconds(3), (Guid?)null, (DateTime?)null, HelpdeskRequestState.Sending, false),
            (request.Attempts, request.NextAttemptAtUtc, request.LeaseOwner, request.LeaseExpiresAtUtc, request.State, request.LastAttemptUncertain));
        Assert.Equal((HelpdeskClassificationState.Requested, (Guid?)Operation), (request.ClassificationState, request.ClassificationOperationId));
    }

    [Fact]
    public void Only_a_requested_classification_without_a_ticket_is_waited_for()
    {
        AssertError(NewRequest().AwaitClassification(Now), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);

        var classified = Requested();
        Assert.True(classified.Classify("10001", null, "Falla al guardar.").IsSuccess);
        AssertError(classified.AwaitClassification(Now), "Helpdesk.Request.ClassificationNotRequested", ErrorType.Conflict);

        var withTicket = Requested();
        Assert.True(withTicket.RecordTicket("SOP-7").IsSuccess);
        AssertError(withTicket.AwaitClassification(Now), "Helpdesk.Request.ClassificationAfterTicket", ErrorType.Conflict);
        Assert.Equal((DateTime?)Now.AddMinutes(-1), withTicket.NextAttemptAtUtc);
    }

    [Fact]
    public void When_jira_rejects_the_fields_the_request_goes_out_unclassified_at_once_without_counting_an_attempt()
    {
        var request = Requested();
        Assert.True(request.Classify("10001", "3", "Falla al guardar.").IsSuccess);
        Assert.True(request.Reserve(Guid.CreateVersion7(), Now.AddMinutes(30), Now).IsSuccess);

        Assert.True(request.RecordClassificationRejected(Now).IsSuccess);

        Assert.Equal((HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)HelpdeskUnclassifiedReason.JiraRejected),
            (request.ClassificationState, request.UnclassifiedReason));
        AssertNoChoice(request);
        Assert.Equal((0, (DateTime?)Now, (Guid?)null, (DateTime?)null), (request.Attempts, request.NextAttemptAtUtc, request.LeaseOwner, request.LeaseExpiresAtUtc));

        // Without a classification chosen there is nothing Jira could have rejected: nothing changes.
        var reserved = Requested();
        var owner = Guid.CreateVersion7();
        Assert.True(reserved.Reserve(owner, Now.AddMinutes(30), Now).IsSuccess);
        AssertError(reserved.RecordClassificationRejected(Now), "Helpdesk.Request.ClassificationNotChosen", ErrorType.Conflict);
        Assert.Equal((HelpdeskClassificationState.Requested, (Guid?)owner), (reserved.ClassificationState, reserved.LeaseOwner));
    }

    [Fact]
    public void An_unknown_unclassified_reason_is_a_bug_and_throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => NewRequest().MarkUnclassified((HelpdeskUnclassifiedReason)99));

    private static void AssertError(Result result, string code, ErrorType type)
    {
        Assert.True(result.IsFailure);
        Assert.Equal((code, type), (result.Error.Code, result.Error.Type));
    }

    private static void AssertNoChoice(HelpdeskRequest request, string? reason = null) =>
        Assert.Equal(
            ((string?)null, (string?)null, (string?)null, (string?)null, reason),
            (request.ClassificationComponentId, request.ClassificationComponentName, request.ClassificationPriorityId,
                request.ClassificationPriorityName, request.ClassificationReason));

    private static HelpdeskRequest Requested()
    {
        var request = NewRequest();
        Assert.True(request.RequestClassification(Operation, Options, Now).IsSuccess);
        return request;
    }

    private static HelpdeskRequest NewRequest() =>
        HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "No guarda el formulario",
            "Al tocar Guardar aparece un error.",
            Guid.CreateVersion7(),
            "Ana Pruebas",
            "ana@example.com",
            "Formularios",
            "/forms/123",
            null,
            "abc1234",
            [],
            Now.AddMinutes(-1)).Value;
}
