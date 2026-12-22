using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

/// <summary>
/// A folder of forms and catalogs (CP1-A). It only orders: it never grants or takes away access. A folder of the first level is a
/// menu of the side menu (CM1 to CM6) and a subfolder is a group of its panel; each shows its emoji (IW1-B). Its name is unique per parent without telling case apart; the two levels and the cycles are checked against the whole
/// tree by <see cref="FormFolderTree"/>. Rename, move, the icon and delete carry its revision. <see cref="SystemKey"/> remembers the
/// folder the system created (ARCA, the library), so what the system files again goes back to it even after a rename.
/// </summary>
public sealed class BusinessFormFolder : Entity, IAuditable
{
    public const int NameMaxLength = 80;
    public const int SystemKeyMaxLength = 64;
    public const int MaxDepth = 2;
    // A limit on the configuration the tree holds (ADR 0018): the menu and the placement checks walk it in every request (F47).
    public const int MaxFolders = 500;
    public const int MenuIconMaxLength = 16;

    private BusinessFormFolder() { }

    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = "";
    public string NormalizedName { get; private set; } = "";
    public string? SystemKey { get; private set; }
    /// <summary>The emoji it was given; null shows <see cref="FormIcon.Folder"/>.</summary>
    public string? Icon { get; private set; }
    /// <summary>The drawing the previous version shows. This one neither reads nor writes it: its column goes away in the next deployment.</summary>
    public string? MenuIcon { get; private set; }
    public long Revision { get; private set; } = 1;

    /// <summary>The emoji it shows.</summary>
    public string ShownIcon => Icon ?? FormIcon.Folder;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>A new folder, with its emoji or, without one, the default folder.</summary>
    public static Result<BusinessFormFolder> Create(Guid? parentId, string? name, string? icon, string? systemKey = null)
    {
        if (Clean(name) is not { } clean) return FormFolderErrors.NameInvalid;
        if (icon is not null && !FormIcon.IsValid(icon)) return FormFolderErrors.IconInvalid;
        if (systemKey is not null && (string.IsNullOrWhiteSpace(systemKey) || systemKey.Length > SystemKeyMaxLength))
            throw new ArgumentException("The system key is invalid.", nameof(systemKey));
        return new BusinessFormFolder
        {
            ParentId = parentId, Name = clean, NormalizedName = NormalizeName(clean), SystemKey = systemKey, Icon = icon,
        };
    }

    /// <summary>
    /// Renames it, moves it and changes its emoji. The same name, parent and the emoji it shows change nothing, not even the revision.
    /// </summary>
    public Result Update(long expectedRevision, string? name, Guid? parentId, string? icon)
    {
        if (CheckRevision(expectedRevision) is { IsFailure: true } stale) return stale;
        if (Clean(name) is not { } clean) return FormFolderErrors.NameInvalid;
        if (icon is not null && !FormIcon.IsValid(icon)) return FormFolderErrors.IconInvalid;
        if (clean == Name && parentId == ParentId && (icon ?? FormIcon.Folder) == ShownIcon) return Result.Success();
        Name = clean; NormalizedName = NormalizeName(clean); ParentId = parentId; Icon = icon; Revision++;
        return Result.Success();
    }

    /// <summary>
    /// The tree that is read and written (CM1 to CM6): the folders of the first two levels. Until
    /// the second deployment of FoldersAsMenus the previous version may still write below the second level; that is neither shown nor
    /// counted by the rules, and only deleting a folder above it takes it along.
    /// </summary>
    public static IReadOnlyList<BusinessFormFolder> TwoLevels(IReadOnlyCollection<BusinessFormFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var menus = folders.Where(folder => folder.ParentId is null).Select(folder => folder.Id).ToHashSet();
        return folders.Where(folder => folder.ParentId is not { } parent || menus.Contains(parent)).ToArray();
    }

    public Result CheckRevision(long expectedRevision) =>
        expectedRevision == Revision && Revision < 9007199254740991 ? Result.Success() : FormFolderErrors.RevisionConflict;

    /// <summary>A folder the system adopts as its own: a top folder with the name it would have created.</summary>
    public void AssignSystemKey(string systemKey)
    {
        if (SystemKey is not null || string.IsNullOrWhiteSpace(systemKey) || systemKey.Length > SystemKeyMaxLength)
            throw new InvalidOperationException("The folder cannot take this system key.");
        SystemKey = systemKey;
    }

    public static string NormalizeName(string name) =>
        string.Join(" ", name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>A name that is not blank once trimmed, fits <see cref="NameMaxLength"/> and can be stored.</summary>
    public static bool IsValidName(string? name) => Clean(name) is not null;

    private static string? Clean(string? name)
    {
        var clean = name?.Trim();
        return string.IsNullOrEmpty(clean) || clean.Length > NameMaxLength || !StorableText.IsStorable(clean) ? null : clean;
    }

    public override string ToString() => $"BusinessFormFolder {{ Id = {Id}, Revision = {Revision} }}";
}
