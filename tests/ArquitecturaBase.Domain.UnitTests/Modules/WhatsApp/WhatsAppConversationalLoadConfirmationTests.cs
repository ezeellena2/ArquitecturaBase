using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>
/// AB-365, the adversarial review: what the capture of a receipt depends on is sealed when the receipt is taken, a rejected revision
/// is spent, the expiry is the tap's time, and a confirmation that keeps failing gives up with the window of the files, keeping a
/// receipt the owner may have saved.
/// </summary>
public sealed class WhatsAppConversationalLoadConfirmationTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Field = Guid.Parse("0193a5c2-0000-7000-8000-000000000011");
    private static readonly Guid Tap = Guid.Parse("0193a5c2-0000-7000-8000-000000000012");

    [Fact]
    public void Taking_the_receipt_seals_what_the_capture_of_each_file_depends_on()
    {
        var load = WithPhoto();
        var sealedFiles = WhatsAppConversationalLoadTests.Sealed(load);

        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.tap", sealedFiles, Now, Now).IsSuccess);

        Assert.Equal(sealedFiles, load.ConfirmingFiles);
    }

    [Fact]
    public void The_sealed_files_are_the_files_of_the_revision()
    {
        var load = WithPhoto();
        var other = WhatsAppConversationalLoadTests.Sealed(load).Select(file => file with { MessageId = Guid.NewGuid() }).ToArray();

        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues, load.BeginConfirm(load.Revision, Tap, "wamid.tap", other, Now, Now).Error);
        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues, load.BeginConfirm(load.Revision, Tap, "wamid.tap", [], Now, Now).Error);
    }

    [Fact]
    public void Confirming_or_rejecting_lets_the_sealed_files_go()
    {
        var confirmed = Confirming();
        var rejected = Confirming();

        confirmed.Confirm(confirmed.ReceiptId, Guid.NewGuid(), 7, Now);
        rejected.Reject(rejected.ReceiptId, "Forms.Record.InvalidResponse", null, null, Now);

        Assert.Empty(confirmed.ConfirmingFiles);
        Assert.Empty(rejected.ConfirmingFiles);
    }

    [Fact]
    public void An_owner_that_could_not_take_it_leaves_the_same_summary_to_confirm_again()
    {
        var load = Confirming();
        var (revision, receipt) = (load.Revision, load.ReceiptId);

        Assert.True(load.ReturnUnsaved(receipt, WhatsAppConversationalLoadErrors.OwnerUnavailable.Code, Now).IsSuccess);

        Assert.Equal((WhatsAppConversationalLoadState.InProgress, revision, receipt, false, WhatsAppConversationalLoadErrors.OwnerUnavailable.Code),
            (load.State, load.Revision, load.ReceiptId, load.ReceiptSpent, load.ReasonCode));
        Assert.Empty(load.ConfirmingFiles);
        Assert.True(load.BeginConfirm(revision, Tap, "wamid.again", WhatsAppConversationalLoadTests.Sealed(load), Now, Now).IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptMismatch, load.ReturnUnsaved(Guid.NewGuid(), "x", Now).Error);
    }

    [Fact]
    public void A_rejected_revision_is_spent_and_its_summary_is_an_old_one()
    {
        var load = Confirming();
        load.Reject(load.ReceiptId, "Forms.Catalog.Unavailable", null, null, Now);

        Assert.True(load.ReceiptSpent);
        Assert.Equal(WhatsAppConversationalLoadErrors.StaleSummary,
            load.BeginConfirm(load.Revision, Tap, "wamid.tap", WhatsAppConversationalLoadTests.Sealed(load), Now, Now).Error);
    }

    [Fact]
    public void Reissuing_shows_the_same_values_in_another_revision_with_another_receipt()
    {
        var load = Confirming();
        var receipt = load.ReceiptId;
        var revision = load.Revision;
        load.Reject(receipt, "Forms.Catalog.Unavailable", null, null, Now);

        Assert.True(load.Reissue(Now.AddMinutes(1), 12).IsSuccess);

        Assert.False(load.ReceiptSpent);
        Assert.Equal(revision + 1, load.Revision);
        Assert.NotEqual(receipt, load.ReceiptId);
        Assert.Equal(Now.AddMinutes(1).AddHours(12), load.ExpiresAtUtc);
        Assert.Equal("Persiana", load.Values["motivo"]);
        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.tap", WhatsAppConversationalLoadTests.Sealed(load), Now, Now).IsSuccess);
    }

    [Fact]
    public void A_tap_that_arrived_in_time_confirms_although_it_is_attended_later()
    {
        var load = WithPhoto();
        var sealedFiles = WhatsAppConversationalLoadTests.Sealed(load);

        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.tap", sealedFiles, load.ExpiresAtUtc.AddTicks(-1), load.ExpiresAtUtc.AddMinutes(5)).IsSuccess);
    }

    [Fact]
    public void A_confirmation_that_keeps_failing_gives_up_with_five_failures_and_fifteen_minutes_and_keeps_its_receipt()
    {
        var load = Confirming();
        var (receipt, revision, sealedFiles) = (load.ReceiptId, load.Revision, load.ConfirmingFiles);

        for (var failure = 0; failure < 4; failure++) Assert.False(load.RegisterConfirmFailure(receipt, Now).Value);
        Assert.False(load.RegisterConfirmFailure(receipt, Now.AddMinutes(14)).Value);
        Assert.Equal(5, load.ConfirmFailureCount);
        Assert.True(load.RegisterConfirmFailure(receipt, Now.AddMinutes(15)).Value);

        Assert.True(load.GiveUpConfirming(receipt, Now.AddMinutes(15)).IsSuccess);
        // The owner may have saved it: the receipt is not spent and its files stay sealed for the next «Confirmar».
        Assert.Equal((WhatsAppConversationalLoadState.Paused, revision, receipt, false, true),
            (load.State, load.Revision, load.ReceiptId, load.ReceiptSpent, load.ReceiptUncertain));
        Assert.Equal(sealedFiles, load.ConfirmingFiles);
        Assert.Equal(WhatsAppConversationalLoadErrors.ConfirmFailed.Code, load.ReasonCode);
        Assert.Equal("Persiana", load.Values["motivo"]);
        Assert.True(load.Discard(Guid.NewGuid(), Now.AddMinutes(15)).IsSuccess);
        Assert.False(load.ReceiptUncertain);
    }

    [Fact]
    public void A_receipt_whose_confirmation_gave_up_is_confirmed_again_as_it_was_sealed()
    {
        var load = GaveUp();
        var (receipt, revision, sealedFiles) = (load.ReceiptId, load.Revision, load.ConfirmingFiles);
        Assert.True(load.Resume());
        var other = sealedFiles.Select(file => file with { Sha256 = new string('b', 64) }).ToArray();

        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues, load.BeginConfirm(revision, Tap, "wamid.again", other, Now, Now).Error);
        Assert.True(load.BeginConfirm(revision, Tap, "wamid.again", sealedFiles, Now, Now).IsSuccess);

        Assert.Equal((WhatsAppConversationalLoadState.Confirming, receipt, revision), (load.State, load.ReceiptId, load.Revision));
        Assert.True(load.Confirm(receipt, Guid.NewGuid(), 8, Now).IsSuccess);
        Assert.False(load.ReceiptUncertain);
    }

    [Fact]
    public void A_receipt_that_may_be_saved_is_never_replaced_by_another_revision()
    {
        var load = GaveUp();
        Assert.True(load.Resume());

        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptInUse, load.Reissue(Now, 24).Error);
        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptInUse, load.Propose(load.Values, load.Files, Now, 24).Error);
        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptInUse, load.RemoveFiles([load.Files[0].MessageId], Now, 24).Error);
    }

    [Fact]
    public void A_receipt_that_may_be_saved_does_not_expire_and_its_summary_still_confirms_after_its_time()
    {
        var load = GaveUp();
        var late = load.ExpiresAtUtc.AddHours(1);

        Assert.False(load.Expire(late));
        Assert.True(load.Resume());
        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.late", load.ConfirmingFiles, late, late).IsSuccess);
    }

    [Fact]
    public void Only_a_refused_revision_is_shown_again_with_another_receipt()
    {
        var load = WithPhoto();

        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptInUse, load.Reissue(Now, 24).Error);
    }

    [Fact]
    public void Only_the_receipt_being_confirmed_counts_its_failures()
    {
        var load = Confirming();

        Assert.Equal(WhatsAppConversationalLoadErrors.ReceiptMismatch, load.RegisterConfirmFailure(Guid.NewGuid(), Now).Error);
        Assert.Equal(0, load.ConfirmFailureCount);
    }

    [Fact]
    public void Completing_forgets_the_failures()
    {
        var load = Confirming();
        load.RegisterConfirmFailure(load.ReceiptId, Now);

        load.Confirm(load.ReceiptId, Guid.NewGuid(), 3, Now);

        Assert.Equal(0, load.ConfirmFailureCount);
        Assert.Null(load.ConfirmFirstFailureAtUtc);
    }

    private static WhatsAppConversationalLoad WithPhoto()
    {
        var load = WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "es", Now, 24);
        Assert.True(load.Propose(new Dictionary<string, string> { ["motivo"] = "Persiana" }, [new(Field, 0, Guid.NewGuid(), "photo")], Now, 24).IsSuccess);
        return load;
    }

    private static WhatsAppConversationalLoad GaveUp()
    {
        var load = Confirming();
        for (var failure = 0; failure < 5; failure++) load.RegisterConfirmFailure(load.ReceiptId, Now.AddMinutes(failure * 4));
        Assert.True(load.GiveUpConfirming(load.ReceiptId, Now.AddMinutes(16)).IsSuccess);
        return load;
    }

    private static WhatsAppConversationalLoad Confirming()
    {
        var load = WithPhoto();
        Assert.True(load.BeginConfirm(load.Revision, Tap, "wamid.tap", WhatsAppConversationalLoadTests.Sealed(load), Now, Now).IsSuccess);
        return load;
    }
}
