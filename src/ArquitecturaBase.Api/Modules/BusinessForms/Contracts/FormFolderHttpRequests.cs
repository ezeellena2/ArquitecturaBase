using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;

// CP1-A, CP2-A, CP3-A and CM1 to CM6: the folders of forms and catalogs, each with its emoji (IW1-B).

/// <summary>A new folder with its emoji or, if none comes, the default folder.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateFormFolderHttpRequest(Guid? ParentId, string? Name, string? Icon)
{
    public override string ToString() => "CreateFormFolderHttpRequest { Content = [REDACTED] }";
}

/// <summary>
/// Renames, moves and changes the emoji of a folder, which keeps the one it had if none comes.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateFormFolderHttpRequest(long? ExpectedRevision, string? Name, Guid? ParentId, string? Icon)
{
    public override string ToString() => "UpdateFormFolderHttpRequest { Content = [REDACTED] }";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DeleteFormFolderHttpRequest(long? ExpectedRevision);

/// <summary>The whole set of folders of a form or a catalog, with the one that was read.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetFormItemFoldersHttpRequest(IReadOnlyList<Guid>? ExpectedFolderIds, IReadOnlyList<Guid>? FolderIds);

/// <summary>The whole set of forms directly in a folder, with the one that was read (CM2).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetFormFolderFormsHttpRequest(IReadOnlyList<Guid>? ExpectedFormIds, IReadOnlyList<Guid>? FormIds);

public sealed record FormFolderChoicesQuery(int Page = PagedRequest.DefaultPage, int PageSize = 50, string? Search = null)
{
    public override string ToString() => "FormFolderChoicesQuery { Search = [REDACTED] }";
}
