using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantOperationsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // AB-432: a channel asks for a narrower question by the neutral code, so it has to be the one the engine fails with.
    [Fact]
    public void The_neutral_code_of_a_turn_over_its_limits_is_the_engine_one()
    {
        Assert.Equal(AssistantOperationFailures.LimitExceeded, AiAssistantErrors.LimitExceeded.Code);
    }

    [Theory]
    [InlineData("notConfigured")]
    [InlineData("paused")]
    [InlineData("available")]
    public async Task Availability_is_local_and_does_not_require_the_Home_permission(string state)
    {
        var fixture = new AssistantOperationsFixture();
        if (state == "notConfigured") fixture.Store.Connection = fixture.Store.Connection with { ProtectedApiKey = null };
        if (state == "paused") fixture.Store.Connection = fixture.Store.Connection with { Enabled = false };
        var response = await fixture.Service.GetAvailabilityAsync(Ct);
        Assert.Equal(state, response.State);
        Assert.DoesNotContain(ArtificialIntelligencePermissions.AssistantUse, fixture.Permissions.Permissions[fixture.ActorId]);
        Assert.Equal(1, fixture.Store.ConnectionReads);
        Assert.Equal(0, fixture.Work.Transactions);
        Assert.Equal(0, fixture.Source.Executions);
    }

    // I7: a saved key the installation cannot decrypt leaves the assistant unavailable, probed locally and without the provider, so no
    // interpretation, audio or document is accepted to fail later after taking its quota.
    [Fact]
    public async Task An_unreadable_saved_key_is_not_available_and_accepts_nothing()
    {
        var fixture = new AssistantOperationsFixture(audioQualified: true, documentQualified: true);
        var available = await fixture.Service.GetAvailabilityAsync(Ct);
        Assert.Equal("available", available.State);
        Assert.True(available.ReadsDocuments);
        fixture.Store.Connection = fixture.Store.Connection with { ProtectedApiKey = FictionalCredentials.UnreadableKey };

        var unavailable = await fixture.Service.GetAvailabilityAsync(Ct);
        Assert.Equal("notConfigured", unavailable.State);
        Assert.False(unavailable.ReadsDocuments);
        var request = fixture.Request();
        var audio = request with { Text = "", Context = request.Context with { SubjectUserId = null, RequiredPermissions = new(["fictional.channel.read"], []),
            AllowedCapabilities = [], AllowedTerminals = [] },
            Audio = new("audio/private-object", "audio.ogg", "audio/ogg; codecs=opus", 42, new string('a', 64), request.ContentExpiresAtUtc) };
        foreach (var submitted in new[] { request, audio, AiAssistantDocumentOperationsTests.DocumentRequest(fixture) })
            Assert.Equal(AiAssistantErrors.Unavailable, (await fixture.Service.SubmitAsync(submitted, Ct)).Error);
        Assert.Empty(fixture.Store.Turns);
        Assert.Empty(fixture.Store.Receipts);
        Assert.Equal(0, fixture.Work.Commits);
    }

    // I17, review: a copy whose key ring does not match the other copies' (or could not verify it yet) offers nothing to the channels and
    // accepts nothing, before any lock or decryption: it would encrypt with a key the others do not have, and its worker takes no turn.
    [Fact]
    public async Task A_key_ring_that_does_not_match_is_not_available_and_accepts_nothing()
    {
        var fixture = new AssistantOperationsFixture(audioQualified: true, documentQualified: true);
        fixture.KeyRing.Matches = false;

        var unavailable = await fixture.Service.GetAvailabilityAsync(Ct);
        Assert.Equal(("notConfigured", false), (unavailable.State, unavailable.ReadsDocuments));
        var request = fixture.Request();
        var audio = request with { Text = "", Context = request.Context with { SubjectUserId = null, RequiredPermissions = new(["fictional.channel.read"], []),
            AllowedCapabilities = [], AllowedTerminals = [] },
            Audio = new("audio/private-object", "audio.ogg", "audio/ogg; codecs=opus", 42, new string('a', 64), request.ContentExpiresAtUtc) };
        foreach (var submitted in new[] { request, audio, AiAssistantDocumentOperationsTests.DocumentRequest(fixture) })
            Assert.Equal(AiAssistantErrors.Unavailable, (await fixture.Service.SubmitAsync(submitted, Ct)).Error);
        Assert.Empty(fixture.Store.Turns);
        Assert.Empty(fixture.Store.Receipts);
        Assert.Equal(0, fixture.Work.Commits);
        Assert.Equal(0, fixture.Secrets.Probes);
    }

    // I7, review: the checks in memory go before decrypting the saved key, and a request probes it once even when the assistant and the
    // documents both need it.
    [Fact]
    public async Task Availability_probes_the_saved_key_once_and_only_after_the_checks_in_memory()
    {
        var fixture = new AssistantOperationsFixture(documentQualified: true);
        var available = await fixture.Service.GetAvailabilityAsync(Ct);
        Assert.Equal(("available", true), (available.State, available.ReadsDocuments));
        Assert.Equal(1, fixture.Secrets.Probes);

        // ADR 0046: a model without a listed profile is as available as any other; the key is probed once, after the checks in memory.
        var unlisted = new AssistantOperationsFixture(qualified: false);
        Assert.Equal("available", (await unlisted.Service.GetAvailabilityAsync(Ct)).State);
        Assert.Equal(1, unlisted.Secrets.Probes);
        var paused = new AssistantOperationsFixture();
        paused.Store.Connection = paused.Store.Connection with { Enabled = false };
        Assert.Equal("paused", (await paused.Service.GetAvailabilityAsync(Ct)).State);
        Assert.Equal(0, paused.Secrets.Probes);
    }

    // Task 8 of the documents: a channel reads a PDF or a photo only where Home would (documentReading), without the person's part.
    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public async Task Availability_says_whether_the_installation_reads_documents(bool qualified, bool enabled, bool withKey, bool reads)
    {
        var fixture = new AssistantOperationsFixture(documentQualified: qualified);
        if (!enabled) fixture.Store.Connection = fixture.Store.Connection with { Enabled = false };
        if (!withKey) fixture.Store.Connection = fixture.Store.Connection with { ProtectedApiKey = null };

        var response = await fixture.Service.GetAvailabilityAsync(Ct);

        Assert.Equal(reads, response.ReadsDocuments);
        Assert.DoesNotContain("readsDocuments", JsonSerializer.Serialize(response, JsonSerializerOptions.Web), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_manual_channel_accepts_separate_actor_and_subject_permissions_without_Home_and_seals_the_owner_expiry()
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        var result = await fixture.Service.SubmitAsync(request, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(request.RequestId, result.Value.RequestId);
        Assert.Equal("pending", result.Value.State);
        var turn = Assert.Single(fixture.Store.Turns);
        Assert.Equal(request.Context.ActorUserId, turn.OwnerUserId);
        Assert.Equal(request.ContentExpiresAtUtc, turn.ContentExpiresAtUtc);
        Assert.Equal(request.Context.ChannelId, Assert.Single(fixture.Store.Conversations).ChannelId);
        Assert.Equal(1, fixture.Work.Transactions);
        Assert.Equal(1, fixture.Work.Commits);
        Assert.Equal(CommitPolicy.OnSuccess, fixture.Work.LastPolicy);
        Assert.Equal(0, fixture.Source.Executions);
        Assert.DoesNotContain(ArtificialIntelligencePermissions.AssistantUse, fixture.Permissions.Permissions[fixture.ActorId]);
        using var profile = JsonDocument.Parse(turn.ExecutionProfileJson!);
        Assert.Equal("capabilities-v1", profile.RootElement.GetProperty("instructionsId").GetString());
        Assert.Equal(1, profile.RootElement.GetProperty("instructionsVersion").GetInt32());
        Assert.Equal(request.OccurredAtUtc, profile.RootElement.GetProperty("occurredAtUtc").GetDateTime());
        var context = profile.RootElement.GetProperty("channelContext");
        Assert.Equal(fixture.ActorId, context.GetProperty("actorUserId").GetGuid());
        Assert.Equal(fixture.SubjectId, context.GetProperty("subjectUserId").GetGuid());
        Assert.Contains(context.GetProperty("requiredPermissions").GetProperty("subject").EnumerateArray(), permission => permission.GetString() == "formrecords.create");
    }

    [Fact]
    public async Task An_active_channel_does_not_block_the_same_person_in_another_channel()
    {
        var fixture = new AssistantOperationsFixture();
        var first = fixture.Request();
        Assert.True((await fixture.Service.SubmitAsync(first, Ct)).IsSuccess);
        var second = fixture.Request() with { Context = fixture.Context with { ChannelId = "another-operation-channel" } };
        var accepted = await fixture.Service.SubmitAsync(second, Ct);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(2, fixture.Store.Turns.Count);
    }

    [Fact]
    public async Task A_pending_Home_conversation_does_not_block_a_channel_operation()
    {
        var fixture = new AssistantOperationsFixture();
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        var home = AiConversation.Create(fixture.ActorId, now);
        fixture.Store.Conversations.Add(home);
        fixture.Store.Turns.Add(AiAssistantTurn.Create(fixture.ActorId, home.Id, Guid.NewGuid(), 1, "", "en", "UTC",
            AiProvider.OpenAI, "model", 1, now, now.AddHours(1)));
        var accepted = await fixture.Service.SubmitAsync(fixture.Request(), Ct);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(2, fixture.Store.Turns.Count);
    }

    [Fact]
    public async Task An_active_operation_is_explicitly_retryable_without_accepting_a_second_receipt()
    {
        var fixture = new AssistantOperationsFixture();
        Assert.True((await fixture.Service.SubmitAsync(fixture.Request(), Ct)).IsSuccess);
        var accepted = await fixture.Service.SubmitAsync(fixture.Request(), Ct);
        Assert.Equal(AiAssistantErrors.ActiveTurn, accepted.Error);
        Assert.True(accepted.Error.Metadata?.TryGetValue("retryable", out var retryable) == true && retryable is true);
        Assert.Single(fixture.Store.Receipts);
    }

    [Fact]
    public async Task Capacity_rejection_is_retryable_and_the_same_request_can_be_accepted_after_capacity_is_released()
    {
        var fixture = new AssistantOperationsFixture();
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < fixture.Limits.PendingCapacity; i++)
        {
            var conversation = AiConversation.Create(fixture.ActorId, now);
            fixture.Store.Conversations.Add(conversation);
            fixture.Store.Turns.Add(AiAssistantTurn.Create(fixture.ActorId, conversation.Id, Guid.NewGuid(), 1, "", "en", "UTC",
                AiProvider.OpenAI, "model", 1, now, now.AddHours(1)));
        }
        var request = fixture.Request();
        var blocked = await fixture.Service.SubmitAsync(request, Ct);
        Assert.Equal(AiAssistantErrors.CapacityLimited(2).Code, blocked.Error.Code);
        Assert.True(blocked.Error.Metadata?.TryGetValue("retryable", out var retryable) == true && retryable is true);
        Assert.Empty(fixture.Store.Receipts);
        Assert.True(fixture.Store.Turns[0].Claim(Guid.NewGuid(), now.AddMinutes(1)).IsSuccess);
        var accepted = await fixture.Service.SubmitAsync(request, Ct);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(request.RequestId, Assert.Single(fixture.Store.Receipts).RequestId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canceling_an_owner_operation_uses_its_captured_context_and_never_cancels_another_channel(bool running)
    {
        var fixture = new AssistantOperationsFixture();
        var first = fixture.Request();
        var second = fixture.Request() with { Context = fixture.Context with { ChannelId = "another-operation-channel" } };
        Assert.True((await fixture.Service.SubmitAsync(first, Ct)).IsSuccess);
        Assert.True((await fixture.Service.SubmitAsync(second, Ct)).IsSuccess);
        var turn = fixture.Store.Turns.Single(row => row.RequestId == first.RequestId);
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        if (running) Assert.True(turn.Claim(Guid.NewGuid(), now.AddMinutes(1)).IsSuccess);
        fixture.Permissions.Permissions[fixture.ActorId] = [];
        var canceled = await fixture.Service.CancelAsync(first.Context, first.RequestId, Ct);
        Assert.True(canceled.IsSuccess);
        Assert.Equal(now, turn.CancelRequestedAtUtc);
        Assert.Equal(running ? AiAssistantTurnState.Running : AiAssistantTurnState.Canceled, turn.State);
        if (running) Assert.Equal(AiAssistantErrors.Canceled, turn.BeginProviderStep(turn.Fence, now, 4).Error);
        Assert.Equal(AiAssistantTurnState.Pending, fixture.Store.Turns.Single(row => row.RequestId == second.RequestId).State);
        Assert.Null(fixture.Store.Turns.Single(row => row.RequestId == second.RequestId).CancelRequestedAtUtc);
        Assert.Equal(0, fixture.Protector.Reads);
    }

    [Theory]
    [InlineData("subject")]
    [InlineData("channel")]
    [InlineData("culture")]
    [InlineData("source")]
    public async Task A_different_scope_cannot_cancel_a_captured_operation(string changed)
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        Assert.True((await fixture.Service.SubmitAsync(request, Ct)).IsSuccess);
        var context = changed switch {
            "subject" => request.Context with { SubjectUserId = Guid.NewGuid() },
            "channel" => request.Context with { ChannelId = "another-channel" },
            "source" => request.Context with { SourceRecordId = Guid.NewGuid() },
            _ => request.Context with { Culture = "es" },
        };
        var canceled = await fixture.Service.CancelAsync(context, request.RequestId, Ct);
        Assert.Equal(AiAssistantErrors.NotFound, canceled.Error);
        Assert.Null(Assert.Single(fixture.Store.Turns).CancelRequestedAtUtc);
    }

    [Fact]
    public void A_null_source_preserves_the_previous_context_JSON_and_a_real_source_roundtrips()
    {
        var fixture = new AssistantOperationsFixture();
        var json = JsonSerializer.Serialize(fixture.Context, JsonSerializerOptions.Web);
        Assert.DoesNotContain("sourceRecordId", json, StringComparison.Ordinal);
        var source = Guid.NewGuid();
        var captured = JsonSerializer.Deserialize<AssistantChannelContext>(JsonSerializer.Serialize(
            fixture.Context with { SourceRecordId = source }, JsonSerializerOptions.Web), JsonSerializerOptions.Web);
        Assert.Equal(source, captured!.SourceRecordId);
    }

    [Fact]
    public async Task Recovery_cannot_change_the_captured_source_record_of_a_channel_operation()
    {
        var fixture = new AssistantOperationsFixture();
        var completed = fixture.SeedCompleted();
        var result = await fixture.Service.GetAsync(fixture.Context with { SourceRecordId = Guid.NewGuid() }, completed.Turn.RequestId, Ct);
        Assert.Equal(AiAssistantErrors.NotFound, result.Error);
        Assert.Equal(0, fixture.Protector.Reads);
    }

    [Theory]
    [InlineData("actorPermission")]
    [InlineData("subjectPermission")]
    [InlineData("actorInactive")]
    [InlineData("subjectInactive")]
    public async Task Acceptance_revalidates_both_accounts_and_never_borrows_permissions(string change)
    {
        var fixture = new AssistantOperationsFixture();
        if (change == "actorPermission") fixture.Permissions.Permissions[fixture.ActorId] = ["formrecords.create"];
        if (change == "subjectPermission")
        {
            fixture.Permissions.Permissions[fixture.ActorId] = ["fictional.channel.read", "fictional.channel.send", "formrecords.create"];
            fixture.Permissions.Permissions[fixture.SubjectId] = [];
        }
        if (change == "actorInactive") await fixture.Users.SetActiveAsync(fixture.ActorId, false, Ct);
        if (change == "subjectInactive") await fixture.Users.SetActiveAsync(fixture.SubjectId, false, Ct);
        var request = fixture.Request();
        if (change == "subjectPermission") request = request with { Context = request.Context with { RequiredPermissions = new(request.Context.RequiredPermissions.Actor, ["formrecords.create"]) } };
        var result = await fixture.Service.SubmitAsync(request, Ct);
        Assert.True(result.IsFailure);
        Assert.Empty(fixture.Store.Turns);
        Assert.Empty(fixture.Store.Receipts);
        Assert.Equal(0, fixture.Work.Commits);
        Assert.Equal(0, fixture.Source.Executions);
    }

    [Fact]
    public async Task Identical_replay_recovers_the_receipt_before_connection_changes_or_another_quota_check()
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        var first = await fixture.Service.SubmitAsync(request, Ct);
        Assert.True(first.IsSuccess);
        fixture.Store.Connection = fixture.Store.Connection with { Enabled = false, Revision = 2 };
        fixture.Profiles[0] = fixture.Profiles[0] with { Version = 99 };
        var repeated = await fixture.Service.SubmitAsync(request, Ct);
        Assert.True(repeated.IsSuccess);
        Assert.Equal(first.Value, repeated.Value);
        Assert.Single(fixture.Store.Turns);
        Assert.Single(fixture.Store.Receipts);
        Assert.Equal(1, fixture.Store.BudgetReads);
        Assert.Equal(2, fixture.Work.Transactions);
    }

    [Theory]
    [InlineData("subject")]
    [InlineData("text")]
    [InlineData("expiry")]
    [InlineData("occurredAt")]
    public async Task Reusing_the_request_identifier_with_changed_owner_input_is_a_conflict(string change)
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        Assert.True((await fixture.Service.SubmitAsync(request, Ct)).IsSuccess);
        var other = fixture.Users.AddUser("another-subject-operations@example.test");
        fixture.Permissions.Permissions[other.Id] = ["formrecords.create"];
        var changed = change switch
        {
            "subject" => request with { Context = request.Context with { SubjectUserId = other.Id } },
            "text" => request with { Text = "A different fictitious visit" },
            "expiry" => request with { ContentExpiresAtUtc = request.ContentExpiresAtUtc.AddMinutes(1) },
            _ => request with { OccurredAtUtc = request.OccurredAtUtc.AddSeconds(1) },
        };
        var result = await fixture.Service.SubmitAsync(changed, Ct);
        Assert.Equal(AiAssistantErrors.RequestReused, result.Error);
        Assert.Single(fixture.Store.Turns);
        Assert.Single(fixture.Store.Receipts);
        Assert.Equal(1, fixture.Store.BudgetReads);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("subject")]
    [InlineData("channel")]
    [InlineData("culture")]
    [InlineData("timeZone")]
    [InlineData("capability")]
    [InlineData("terminal")]
    [InlineData("requirements")]
    public async Task A_different_requested_context_is_not_found_before_any_content_decryption(string change)
    {
        var fixture = new AssistantOperationsFixture();
        var completed = fixture.SeedCompleted();
        var context = change switch
        {
            "actor" => fixture.Context with { ActorUserId = Guid.NewGuid() },
            "subject" => fixture.Context with { SubjectUserId = Guid.NewGuid() },
            "channel" => fixture.Context with { ChannelId = "another-owner-channel" },
            "culture" => fixture.Context with { Culture = "es" },
            "timeZone" => fixture.Context with { TimeZoneId = "America/Argentina/Buenos_Aires" },
            // Another capability; an earlier version of the sealed one is still found (I4, AiAssistantSealedVersionTests).
            "capability" => fixture.Context with { AllowedCapabilities = [new("fixture.other", 1)] },
            // Another terminal, beside the sealed one; an earlier version of the sealed one is still found (I4, review).
            "terminal" => fixture.Context with { AllowedTerminals = [new("assistant_proposal", 1), new("assistant_answer", 1)] },
            _ => fixture.Context with { RequiredPermissions = new(["fictional.unaccepted.permission"], []) },
        };
        var result = await fixture.Service.GetAsync(context, completed.Turn.RequestId, Ct);
        Assert.Equal(AiAssistantErrors.NotFound, result.Error);
        Assert.Equal(0, fixture.Protector.Reads);
        Assert.Equal(context.ActorUserId, fixture.Store.LastReadActor);
        Assert.Equal(completed.Turn.RequestId, fixture.Store.LastReadRequest);
        Assert.Equal(0, fixture.Work.Transactions);
    }

    [Theory]
    [InlineData("actorPermission")]
    [InlineData("subjectPermission")]
    [InlineData("actorInactive")]
    [InlineData("subjectInactive")]
    public async Task Recovery_revalidates_the_captured_identities_before_decryption(string change)
    {
        var fixture = new AssistantOperationsFixture();
        var completed = fixture.SeedCompleted();
        if (change == "actorPermission") fixture.Permissions.Permissions[fixture.ActorId] = [];
        if (change == "subjectPermission") fixture.Permissions.Permissions[fixture.SubjectId] = [];
        if (change == "actorInactive") await fixture.Users.SetActiveAsync(fixture.ActorId, false, Ct);
        if (change == "subjectInactive") await fixture.Users.SetActiveAsync(fixture.SubjectId, false, Ct);
        var result = await fixture.Service.GetAsync(fixture.Context, completed.Turn.RequestId, Ct);
        Assert.True(result.IsFailure);
        Assert.Equal(0, fixture.Protector.Reads);
        Assert.Equal(0, fixture.Source.Executions);
        Assert.Equal(0, fixture.Work.Transactions);
    }

    [Fact]
    public async Task Confirmed_recovery_returns_the_typed_proposal_and_sealed_provenance_without_using_current_profiles()
    {
        var fixture = new AssistantOperationsFixture();
        var completed = fixture.SeedCompleted();
        fixture.Profiles[0] = fixture.Profiles[0] with { Id = "replacement-current-profile", Version = 99 };
        fixture.Store.Connection = fixture.Store.Connection with { Enabled = false, Revision = 2 };
        var result = await fixture.Service.GetAsync(fixture.Context, completed.Turn.RequestId, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal("completed", result.Value.State);
        Assert.NotNull(result.Value.Proposal);
        Assert.Equal(completed.Proposal.Id, result.Value.Proposal.Id);
        Assert.Equal(new RoundtripAssistantPayload(fixture.Source.ResourceId, fixture.Source.PrivateText), result.Value.Proposal.Payload);
        Assert.Equal(new AssistantOperationProvenance("fixture-profile", 3, "capabilities-v1", 1, completed.OccurredAtUtc, fixture.Context.ChannelId), result.Value.Provenance);
        Assert.True(fixture.Source.ParseCalls > 0);
        Assert.Equal(0, fixture.Source.Executions);
        Assert.Equal(0, fixture.Work.Transactions);
        Assert.Equal(0, fixture.Store.ConnectionReads);
    }

    [Fact]
    public async Task Owner_content_expiry_hides_the_proposal_before_the_durable_receipt_expires()
    {
        var fixture = new AssistantOperationsFixture();
        var completed = fixture.SeedCompleted();
        fixture.Clock.Advance(TimeSpan.FromHours(2));
        var result = await fixture.Service.GetAsync(fixture.Context, completed.Turn.RequestId, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal("completed", result.Value.State);
        Assert.Null(result.Value.Proposal);
        Assert.Equal(0, fixture.Protector.Reads);
        Assert.True(Assert.Single(fixture.Store.Receipts).ExpiresAtUtc > fixture.Clock.GetUtcNow().UtcDateTime);
    }

    [Theory]
    [InlineData("no request id")]
    [InlineData("Home")]
    [InlineData("occurred at without UTC")]
    [InlineData("expiry without UTC")]
    [InlineData("expired before it occurred")]
    public async Task A_malformed_operation_is_rejected_without_saving(string malformed)
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        request = malformed switch
        {
            "no request id" => request with { RequestId = Guid.Empty },
            "Home" => request with { Context = request.Context with { ChannelId = "home" } },
            "occurred at without UTC" => request with { OccurredAtUtc = DateTime.SpecifyKind(request.OccurredAtUtc, DateTimeKind.Unspecified) },
            "expiry without UTC" => request with { ContentExpiresAtUtc = DateTime.SpecifyKind(request.ContentExpiresAtUtc, DateTimeKind.Unspecified) },
            _ => request with { ContentExpiresAtUtc = request.OccurredAtUtc },
        };

        var result = await fixture.Service.SubmitAsync(request, Ct);

        Assert.Equal(AiAssistantErrors.Invalid, result.Error);
        AssertNothingSaved(fixture);
        Assert.Equal(0, fixture.Work.Transactions);
    }

    [Fact]
    public async Task A_continuation_with_a_document_is_rejected()
    {
        var fixture = new AssistantOperationsFixture(documentQualified: true);
        var previous = fixture.SeedCompleted().Turn;
        var request = AiAssistantDocumentOperationsTests.DocumentRequest(fixture) with { PreviousRequestId = previous.RequestId };

        var result = await fixture.Service.SubmitAsync(request, Ct);

        Assert.Equal(AiAssistantErrors.Invalid, result.Error);
        AssertNothingSaved(fixture, earlier: 1);
        Assert.Equal(0, fixture.Work.Transactions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_text_too_long_or_closed_by_another_channel_is_rejected(bool tooLong)
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        request = tooLong ? request with { Text = new string('a', fixture.Limits.QuestionCharacters + 1) }
            : request with { Context = request.Context with { AllowedTerminals = [new("assistant_answer", 2)] } };

        var result = await fixture.Service.SubmitAsync(request, Ct);

        Assert.Equal(AiAssistantErrors.Invalid, result.Error);
        AssertNothingSaved(fixture);
        Assert.Equal(0, fixture.Work.Transactions);
    }

    [Fact]
    public async Task A_repeated_operation_whose_conversation_is_gone_is_not_found()
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        Assert.True((await fixture.Service.SubmitAsync(request, Ct)).IsSuccess);
        fixture.Store.Conversations.Clear();

        var result = await fixture.Service.SubmitAsync(request, Ct);

        Assert.Equal(AiAssistantErrors.NotFound, result.Error);
        // Only the first acceptance was saved.
        Assert.Equal((1, 1, 0, 1), (fixture.Store.Turns.Count, fixture.Store.Receipts.Count, fixture.Store.Conversations.Count, fixture.Work.Commits));
        Assert.Equal(0, fixture.Protector.Reads);
    }

    [Fact]
    public async Task A_source_that_already_expired_is_rejected()
    {
        var fixture = new AssistantOperationsFixture();
        var request = fixture.Request();
        fixture.Clock.SetUtcNow(new DateTimeOffset(request.ContentExpiresAtUtc));

        var result = await fixture.Service.SubmitAsync(request, Ct);

        Assert.Equal(AiAssistantErrors.Expired, result.Error);
        AssertNothingSaved(fixture);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Canceling_an_unknown_operation_changes_nothing(bool withoutId)
    {
        var fixture = new AssistantOperationsFixture();
        Assert.True((await fixture.Service.SubmitAsync(fixture.Request(), Ct)).IsSuccess);
        var turn = Assert.Single(fixture.Store.Turns);
        var revision = turn.Revision;

        var result = await fixture.Service.CancelAsync(fixture.Context, withoutId ? Guid.Empty : Guid.NewGuid(), Ct);

        // An operation that never arrived is as good as canceled; one without an id was never one.
        Assert.Equal(withoutId ? AiAssistantErrors.NotFound : null, result.IsFailure ? result.Error : null);
        Assert.Equal((AiAssistantTurnState.Pending, (DateTime?)null, revision), (turn.State, turn.CancelRequestedAtUtc, turn.Revision));
        Assert.Equal((1, 1, 1), (fixture.Store.Turns.Count, fixture.Store.Receipts.Count, fixture.Store.Conversations.Count));
        Assert.Equal(0, fixture.Protector.Reads);
    }

    // Whatever was there before stays alone: no turn, receipt or conversation of the rejected request, no commit and nothing decrypted.
    private static void AssertNothingSaved(AssistantOperationsFixture fixture, int earlier = 0)
    {
        Assert.Equal((earlier, earlier, earlier), (fixture.Store.Turns.Count, fixture.Store.Receipts.Count, fixture.Store.Conversations.Count));
        Assert.Equal((0, 0), (fixture.Work.Commits, fixture.Protector.Reads));
    }
}
