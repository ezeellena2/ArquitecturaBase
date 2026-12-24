using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// CO1-A in the files of a capture: a photo its condition hides is not required and cannot arrive; a shown one keeps its limits.
public sealed class FormConditionFileCaptureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BusinessFormCaptureFixture Fixture()
    {
        var label = new Dictionary<string, string> { ["es"] = "Pregunta" };
        var damaged = Guid.CreateVersion7();
        return new([
            new(damaged, "damaged", "boolean", label, null, true, null, null),
            new(Guid.CreateVersion7(), "photo", "photo", label, null, true, null, null, null, new(1, 3, "camera"), ShowWhen: new(damaged, ["true"])),
        ]);
    }

    private static StructuredRecordCaptureRequest Request(BusinessFormCaptureFixture f, string damaged, bool withPhoto) =>
        f.Request(new Dictionary<string, string> { ["damaged"] = damaged }) with
        {
            Files = withPhoto ? [new(f.PhotoFieldId!.Value, 0, "fictitious-media", "photo", "photo.png", "image/png", new string('a', 64), [1, 2, 3])] : [],
        };

    [Theory]
    [InlineData("false", false, "Completed")]
    [InlineData("false", true, "Rejected")]
    [InlineData("true", true, "Completed")]
    [InlineData("true", false, "Rejected")]
    public async Task A_required_photo_is_asked_for_only_while_its_condition_shows_it(string damaged, bool withPhoto, string state)
    {
        var f = Fixture();

        var result = await f.Sink.CaptureAsync(Request(f, damaged, withPhoto), Ct);

        Assert.Equal(state, result.State);
        Assert.Equal(state == "Completed" ? null : FormRecordErrors.InvalidResponse.Code, result.ErrorCode);
        Assert.Equal(state == "Completed" ? 1 : 0, f.Repository.Records.Count);
    }

    [Theory]
    [InlineData(false, "Completed")]
    [InlineData(true, "Rejected")]
    public async Task A_correction_that_hides_the_photo_does_not_keep_it(bool keepsPhoto, string state)
    {
        var f = Fixture();
        var original = await f.Sink.CaptureAsync(Request(f, "true", withPhoto: true), Ct);
        Assert.Equal("Completed", original.State);
        var photo = Assert.Single(f.Repository.FileReferences);
        var correction = Request(f, "false", withPhoto: false) with { SourceReceiptId = Guid.CreateVersion7() };

        var result = await f.Sink.CaptureCorrectionAsync(correction, new(original.RecordId!.Value, "No estaba dañado", keepsPhoto ? [photo.FileId] : []), Ct);

        Assert.Equal(state, result.State);
    }
}
