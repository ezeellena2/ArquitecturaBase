using ArquitecturaBase.Api.Modules.BusinessForms;
using ArquitecturaBase.Api.Modules.BusinessForms.Contracts;
using Microsoft.AspNetCore.Http;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed class FormEntryUploadMappingTests
{
    [Fact]
    public async Task Entry_upload_slots_are_limited_per_person_and_copy_and_are_reusable()
    {
        using var limiter = new FormEntryUploadLimiter();
        var ct = TestContext.Current.CancellationToken;
        var firstPerson = Guid.NewGuid();
        var thirdPerson = Guid.NewGuid();
        using (var first = await limiter.AcquireAsync(firstPerson, ct))
        using (var second = await limiter.AcquireAsync(Guid.NewGuid(), ct))
        {
            using var duplicate = await limiter.AcquireAsync(firstPerson, ct);
            using var exhausted = await limiter.AcquireAsync(thirdPerson, ct);
            Assert.True(first.IsAcquired);
            Assert.True(second.IsAcquired);
            Assert.False(duplicate.IsAcquired);
            Assert.False(exhausted.IsAcquired);
        }
        using var available = await limiter.AcquireAsync(thirdPerson, ct);
        Assert.True(available.IsAcquired);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mapping_the_multipart_uses_only_attachment_metadata(bool correction)
    {
        using var content = new MemoryStream([1, 2, 3]);
        var file = new FormFile(content, 0, content.Length, "files", "example.pdf")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf",
        };
        var fieldId = Guid.NewGuid();
        var files = correction
            ? FormEntryRequestMapping.Map(new CorrectFormEntryHttpRequest { Answers = "[]", Files = [file], FileFieldIds = [fieldId] }).Files
            : FormEntryRequestMapping.Map(new SubmitFormEntryHttpRequest { Answers = "[]", Files = [file], FileFieldIds = [fieldId] }).Files;

        var mapped = Assert.Single(files!);
        Assert.Equal(fieldId, mapped.FieldId);
        Assert.Equal(file.Length, mapped.Length);
        Assert.Equal(0, content.Position);
    }
}
