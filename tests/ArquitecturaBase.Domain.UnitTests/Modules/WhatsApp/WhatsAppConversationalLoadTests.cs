using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>
/// AB-338, E2 (rule 2): the load in course of a conversation. Each change seals a revision with its receipt and the expiry of that
/// moment (CC-D8); confirming goes through «confirmando» with that receipt (rule 4); confirming, cancelling or expiring empties the
/// values and keeps the row for the origin.
/// </summary>
public sealed class WhatsAppConversationalLoadTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 15, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Photo = Guid.Parse("0193a5c2-0000-7000-8000-000000000001");
    private static readonly Guid Note = Guid.Parse("0193a5c2-0000-7000-8000-000000000002");
    private static readonly Guid Tap = Guid.Parse("0193a5c2-0000-7000-8000-000000000003");

    [Fact]
    public void Starting_seals_the_first_revision_with_a_receipt_and_the_expiry_of_the_setting()
    {
        var load = Start(lifetimeHours: 24);

        Assert.Equal(WhatsAppConversationalLoadState.InProgress, load.State);
        Assert.Equal(1, load.Revision);
        Assert.NotEqual(Guid.Empty, load.ReceiptId);
        Assert.Equal(24, load.LifetimeHours);
        Assert.Equal(Now.AddHours(24), load.ExpiresAtUtc);
        Assert.Empty(load.Values);
        Assert.Empty(load.Files);
    }

    [Fact]
    public void Each_change_is_another_revision_with_another_receipt_and_the_setting_of_that_moment()
    {
        var load = Start(lifetimeHours: 24);
        var first = load.ReceiptId;

        var changed = load.Propose(Values(("motivo", "Se rompió la persiana")), [new(Photo, 0, Guid.NewGuid(), "photo")], Now.AddHours(2), 48);

        Assert.True(changed.IsSuccess);
        Assert.Equal(2, load.Revision);
        Assert.NotEqual(first, load.ReceiptId);
        Assert.Equal(48, load.LifetimeHours);
        Assert.Equal(Now.AddHours(50), load.ExpiresAtUtc);
        Assert.Equal("Se rompió la persiana", load.Values["motivo"]);
        Assert.Single(load.Files);
    }

    [Fact]
    public void A_load_speaks_spanish_or_english()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "pt", Now, 24));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(169)]
    public void The_lifetime_stays_within_the_setting(int hours)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Start(lifetimeHours: hours));
    }

    [Fact]
    public void Proposing_rejects_repeated_files_and_more_than_ten()
    {
        var load = Start();
        var message = Guid.NewGuid();

        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues,
            load.Propose(Values(), [new(Photo, 0, message, "photo"), new(Photo, 1, message, "photo")], Now, 24).Error);
        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues,
            load.Propose(Values(), [.. Enumerable.Range(0, 11).Select(index => new WhatsAppConversationalLoadFile(Photo, index, Guid.NewGuid(), "photo"))], Now, 24).Error);
        Assert.Equal(1, load.Revision);
    }

    [Fact]
    public void The_questions_to_review_last_until_the_next_change_or_the_end()
    {
        var load = Start();
        load.Propose(Values(("motivo", "Persiana")), [], Now, 24);
        load.MarkToReview([Note, Note]);
        Assert.Equal([Note], load.ReviewFieldIds);

        load.Propose(Values(("motivo", "Vidrio")), [], Now, 24);
        Assert.Empty(load.ReviewFieldIds);

        // A summary reissued after a refused receipt shows the same values, so it keeps what to review.
        load.MarkToReview([Note]);
        load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now, Now);
        load.Reject(load.ReceiptId, "Forms.Record.InvalidResponse", null, null, Now);
        Assert.True(load.Reissue(Now, 24).IsSuccess);
        Assert.Equal([Note], load.ReviewFieldIds);

        load.MarkToReview([Note]);
        load.Cancel(null, Now);
        load.MarkToReview([Photo]);
        Assert.Empty(load.ReviewFieldIds);
    }

    [Fact]
    public void An_expired_load_takes_no_more_changes()
    {
        var load = Start(lifetimeHours: 1);

        Assert.Equal(WhatsAppConversationalLoadErrors.Expired, load.Propose(Values(("motivo", "Tarde")), [], Now.AddHours(1), 24).Error);
        Assert.Equal(1, load.Revision);
    }

    [Fact]
    public void The_receipt_keeps_when_it_was_sealed_for_every_retry()
    {
        var load = Start();
        load.Propose(Values(("motivo", "Persiana")), [], Now.AddMinutes(5), 24);
        load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now.AddMinutes(6), Now.AddMinutes(6));
        load.Reject(load.ReceiptId, "Forms.Record.AuthorizationChanged", null, null, Now.AddMinutes(7));

        Assert.Equal(Now.AddMinutes(5), load.ReceiptIssuedAtUtc);
    }

    [Fact]
    public void Confirming_takes_the_receipt_of_the_tapped_revision()
    {
        var load = Proposed();

        var begun = load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now, Now);

        Assert.True(begun.IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, load.State);
        Assert.Equal(Tap, load.ConfirmingTapId);
        Assert.Equal("wamid.tap", load.ConfirmingTapWaMessageId);
    }

    [Fact]
    public void A_button_of_another_revision_is_an_old_summary()
    {
        var load = Proposed();

        Assert.Equal(WhatsAppConversationalLoadErrors.StaleSummary, load.BeginConfirm(load.Revision - 1, Tap, "wamid.tap", Sealed(load), Now, Now).Error);
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, load.State);
    }

    [Fact]
    public void An_expired_load_is_not_confirmed()
    {
        var load = Proposed();

        Assert.Equal(WhatsAppConversationalLoadErrors.Expired, load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), load.ExpiresAtUtc, load.ExpiresAtUtc).Error);
    }

    [Fact]
    public void A_paused_load_is_not_confirmed()
    {
        var load = Proposed();
        Assert.True(load.Pause());

        Assert.Equal(WhatsAppConversationalLoadErrors.NotInProgress, load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now, Now).Error);
    }

    [Fact]
    public void Confirming_with_the_receipt_keeps_the_number_and_empties_the_values()
    {
        var load = Confirming();
        var recordId = Guid.NewGuid();

        var confirmed = load.Confirm(load.ReceiptId, recordId, 42, Now.AddMinutes(1));

        Assert.True(confirmed.IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, load.State);
        Assert.Equal(recordId, load.RecordId);
        Assert.Equal(42, load.RecordNumber);
        Assert.Null(load.ValuesJson);
        Assert.Null(load.FilesJson);
        Assert.Equal(Now.AddMinutes(1), load.FinishedAtUtc);
    }

    [Fact]
    public void Only_the_receipt_being_confirmed_completes()
    {
        var load = Confirming();

        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptMismatch, load.Confirm(Guid.NewGuid(), Guid.NewGuid(), 1, Now).Error);
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, load.State);
    }

    [Fact]
    public void A_rejection_goes_back_in_course_with_its_reason_and_keeps_the_revision()
    {
        var load = Confirming();
        var revision = load.Revision;
        var receipt = load.ReceiptId;

        var rejected = load.Reject(receipt, "Forms.Record.InvalidResponse", Note, 1, Now);

        Assert.True(rejected.IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, load.State);
        Assert.Equal(revision, load.Revision);
        Assert.Equal(receipt, load.ReceiptId);
        Assert.Equal("Forms.Record.InvalidResponse", load.ReasonCode);
        Assert.Equal(Note, load.ReasonFieldId);
        Assert.Equal(1, load.ReasonRow);
        Assert.Null(load.ConfirmingTapId);
        Assert.Equal("Se rompió la persiana", load.Values["motivo"]);
    }

    [Fact]
    public void Cancelling_in_course_empties_the_values()
    {
        var load = Proposed();

        Assert.True(load.Cancel(null, Now).IsSuccess);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, load.State);
        Assert.Null(load.ValuesJson);
        Assert.Null(load.FilesJson);
        Assert.Null(load.CancelledByUserId);
    }

    [Fact]
    public void Cancelling_does_not_win_over_a_confirmation_already_taken()
    {
        var load = Confirming();

        Assert.Equal(WhatsAppConversationalLoadErrors.NotInProgress, load.Cancel(null, Now).Error);
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, load.State);
    }

    [Fact]
    public void Pausing_and_resuming_keep_the_summary_and_its_expiry()
    {
        var load = Proposed();
        var revision = load.Revision;
        var expiry = load.ExpiresAtUtc;

        Assert.True(load.Pause());
        Assert.Equal(WhatsAppConversationalLoadState.Paused, load.State);
        Assert.True(load.Resume());

        Assert.Equal(WhatsAppConversationalLoadState.InProgress, load.State);
        Assert.Equal(revision, load.Revision);
        Assert.Equal(expiry, load.ExpiresAtUtc);
    }

    [Fact]
    public void A_confirmation_in_course_is_not_paused()
    {
        var load = Confirming();

        Assert.False(load.Pause());
        Assert.Equal(WhatsAppConversationalLoadState.Confirming, load.State);
    }

    [Fact]
    public void Only_a_paused_load_is_discarded_and_it_keeps_who_did_it()
    {
        var load = Proposed();
        var operatorId = Guid.NewGuid();

        Assert.Equal(WhatsAppConversationalLoadErrors.NotPaused, load.Discard(operatorId, Now).Error);
        load.Pause();
        Assert.True(load.Discard(operatorId, Now).IsSuccess);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, load.State);
        Assert.Equal(operatorId, load.CancelledByUserId);
        Assert.Null(load.ValuesJson);
    }

    [Fact]
    public void Expiring_empties_the_values_once_its_time_passed()
    {
        var load = Proposed();

        Assert.False(load.Expire(load.ExpiresAtUtc.AddTicks(-1)));
        Assert.True(load.Expire(load.ExpiresAtUtc));

        Assert.Equal(WhatsAppConversationalLoadState.Expired, load.State);
        Assert.Null(load.ValuesJson);
        Assert.False(load.Expire(load.ExpiresAtUtc.AddHours(1)));
    }

    [Fact]
    public void A_paused_load_expires_too_but_one_being_confirmed_does_not()
    {
        var paused = Proposed();
        paused.Pause();
        var confirming = Confirming();

        Assert.True(paused.Expire(paused.ExpiresAtUtc));
        Assert.False(confirming.Expire(confirming.ExpiresAtUtc.AddDays(1)));
    }

    [Fact]
    public void Another_version_keeps_what_follows_in_another_revision()
    {
        var load = Start();
        var photo = Guid.NewGuid();
        load.Propose(Values(("motivo", "Persiana"), ("prioridad", "Alta")), [new(Photo, 0, photo, "photo"), new(Note, 0, Guid.NewGuid(), "document")], Now, 24);
        load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now, Now);
        var receipt = load.ReceiptId;
        var version = Guid.NewGuid();

        var moved = load.MoveToVersion(receipt, version, Values(("motivo", "Persiana")), new Dictionary<Guid, string> { [Photo] = "document" },
            "Forms.Record.ConversationUnavailable", Now.AddHours(1), 12);

        Assert.True(moved.IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, load.State);
        Assert.Equal(version, load.VersionId);
        Assert.NotEqual(receipt, load.ReceiptId);
        Assert.Equal(3, load.Revision);
        Assert.Equal(["motivo"], load.Values.Keys);
        Assert.Equal(new WhatsAppConversationalLoadFile(Photo, 0, photo, "document"), Assert.Single(load.Files));
        Assert.Equal(Now.AddHours(13), load.ExpiresAtUtc);
        Assert.Equal("Forms.Record.ConversationUnavailable", load.ReasonCode);
    }

    [Fact]
    public void Without_a_version_to_converse_nothing_is_saved_and_the_values_go()
    {
        var load = Confirming();

        Assert.True(load.EndUnavailable(load.ReceiptId, "Forms.Record.ConversationUnavailable", Now).IsSuccess);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, load.State);
        Assert.Equal("Forms.Record.ConversationUnavailable", load.ReasonCode);
        Assert.Null(load.ValuesJson);
    }

    [Fact]
    public void A_file_the_retention_removed_leaves_the_load_in_another_revision()
    {
        var load = Start();
        var gone = Guid.NewGuid();
        var kept = Guid.NewGuid();
        load.Propose(Values(("motivo", "Persiana")), [new(Photo, 0, gone, "photo"), new(Photo, 1, kept, "photo")], Now, 24);
        var receipt = load.ReceiptId;

        var removed = load.RemoveFiles([gone], Now.AddHours(1), 24);

        Assert.True(removed.IsSuccess);
        Assert.Equal(3, load.Revision);
        Assert.NotEqual(receipt, load.ReceiptId);
        Assert.Equal(new WhatsAppConversationalLoadFile(Photo, 0, kept, "photo"), Assert.Single(load.Files));
        Assert.Equal(WhatsAppConversationalLoadErrors.FileUnavailable.Code, load.ReasonCode);
    }

    [Fact]
    public void A_changed_link_ends_the_load_without_mixing_data()
    {
        var load = Proposed();

        Assert.True(load.EndForLink(Now).IsSuccess);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, load.State);
        Assert.Equal(WhatsAppConversationalLoadErrors.LinkChanged.Code, load.ReasonCode);
        Assert.Null(load.ValuesJson);
    }

    private static WhatsAppConversationalLoad Start(int lifetimeHours = 24) =>
        WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "es", Now, lifetimeHours);

    private static WhatsAppConversationalLoad Proposed()
    {
        var load = Start();
        Assert.True(load.Propose(Values(("motivo", "Se rompió la persiana")), [], Now, 24).IsSuccess);
        return load;
    }

    private static WhatsAppConversationalLoad Confirming()
    {
        var load = Proposed();
        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.tap", Sealed(load), Now, Now).IsSuccess);
        return load;
    }

    internal static WhatsAppConversationalLoadSealedFile[] Sealed(WhatsAppConversationalLoad load) =>
        [.. load.Files.Select(file => new WhatsAppConversationalLoadSealedFile(file.FieldId, file.Position, file.MessageId, file.Type,
            $"whatsapp/documents/{file.MessageId:N}.jpg", "foto.jpg", "image/jpeg", new string('a', 64)))];

    private static Dictionary<string, string> Values(params (string Key, string Value)[] values) =>
        values.ToDictionary(value => value.Key, value => value.Value, StringComparer.Ordinal);
}
