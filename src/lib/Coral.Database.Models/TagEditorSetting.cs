namespace Coral.Database.Models;

/// <summary>An admin's choices in the tag editor, shared by Web and Desktop.</summary>
public class TagEditorSetting : BaseTable
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>Where tag changes go: "files" (the first time) or "coral".</summary>
    public string SaveTo { get; set; } = "files";

    /// <summary>The last templates used for Tag to filename, newest first, as a JSON list.</summary>
    public string RecentRenameTemplates { get; set; } = "[]";

    /// <summary>The last templates used for Filename to tag, newest first, as a JSON list.</summary>
    public string RecentNameTemplates { get; set; } = "[]";
}
