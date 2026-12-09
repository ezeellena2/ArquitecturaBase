using System.Text.Json;
using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;

/// <summary>Maps a multipart send by hand. Unreadable answers or files without their question go as null, for the validator to reject.</summary>
internal static class FormEntryRequestMapping
{
    private static readonly JsonSerializerOptions AnswerOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static SubmitFormEntryRequest Map(SubmitFormEntryHttpRequest request) =>
        new(request.RequestId, request.VersionId, Answers(request.Answers), Files(request.Files, request.FileFieldIds));

    public static CorrectFormEntryRequest Map(CorrectFormEntryHttpRequest request) =>
        new(request.RequestId, request.VersionId, Answers(request.Answers), Files(request.Files, request.FileFieldIds),
            request.Reason, request.KeptFileIds);

    public static PreviewFormIssueRequest Map(PreviewFormIssueHttpRequest request) =>
        new(request.VersionId, request.Answers?.Select(Answer).ToArray());

    private static FormEntryAnswer[]? Answers(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<FormEntryAnswerHttpItem[]>(json, AnswerOptions)?.Select(Answer).ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // An answer and the answers of each item of the block; a null one stays null, for the validator to reject. Passing a received
    // document to its form (task 7) maps its answers the same way.
    internal static FormEntryAnswer Answer(FormEntryAnswerHttpItem? answer) => answer is null ? null! : new(answer.FieldId, answer.Value, answer.ChoiceIds,
        answer.Rows?.Select(item => item is null ? null! : (IReadOnlyList<FormEntryAnswer>)item.Select(Answer).ToArray()).ToArray());

    private static List<FormEntryFileInput>? Files(List<IFormFile> uploaded, List<Guid> fieldIds)
    {
        if (uploaded.Count != fieldIds.Count) return null;
        var files = new List<FormEntryFileInput>(uploaded.Count);
        for (var index = 0; index < uploaded.Count; index++)
        {
            var file = uploaded[index];
            var sha256 = file is FormEntryBufferedFile buffered ? buffered.Sha256 : "";
            files.Add(new(fieldIds[index], Path.GetFileName(file.FileName), file.ContentType, file.Length, sha256, file.OpenReadStream));
        }
        return files;
    }
}
