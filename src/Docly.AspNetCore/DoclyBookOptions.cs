namespace Docly.AspNetCore;

/// <summary>
/// The PDF of all your guides. The app doesn't make it: the npm command <c>docly build --config appsettings.json</c> does,
/// from these settings and the site's others.
/// </summary>
public sealed class DoclyBookOptions
{
    /// <summary>The PDF's name. Default <c>docs.pdf</c>.</summary>
    public string? File { get; set; }

    /// <summary>Sections or pages to leave out, by their folder or address, such as <c>release-notes</c>.</summary>
    public IList<string> Exclude { get; } = new List<string>();

    /// <summary>Sections in the order you want. The others follow.</summary>
    public IList<string> Order { get; } = new List<string>();

    /// <summary>Pages to put in an appendix at the end.</summary>
    public IList<string> Appendix { get; } = new List<string>();

    /// <summary>Puts a page in another section: <c>["get-started/faq"] = "reference"</c>.</summary>
    public IDictionary<string, string> Move { get; } = new Dictionary<string, string>();

    /// <summary>Make the home page the first chapter.</summary>
    public bool Introduction { get; set; }

    /// <summary>The paper: <c>A4</c> (the default), <c>Letter</c> or <c>Legal</c>.</summary>
    public string? PageSize { get; set; }

    /// <summary>The colour of chapter numbers, notes and the cover. Default: <see cref="DoclyOptions.AccentColor"/>, or green.</summary>
    public string? AccentColor { get; set; }
}
