using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>Finds the site's folders, and says in the app's log which of them aren't there.</summary>
internal static class DoclyFolders
{
    /// <summary>Fills in the folders that the options don't name: the parts of <see cref="DoclyOptions.ContentPath"/>, or of
    /// <c>content</c> on a site with only guides.</summary>
    public static void Resolve(DoclyOptions options, string contentRoot, bool isDevelopment, ILogger? logger)
    {
        // Such guides were below /guides in earlier versions, which didn't know the folder "content".
        options.GuidesMoved = options is { GuidesOnly: true, GuidesRouteIsSet: false, GuidesPath: not null };
        if (options.GuidesPath is not null) Check(options.GuidesPath, "guides");
        if (options.PublicPath is not null) Check(options.PublicPath, "images and other files");
        if (options.ChangelogPath is not null) Check(options.ChangelogPath, "changelog");

        var folder = options.ContentPath ?? (options.GuidesOnly && options.GuidesPath is null ? "content" : null);
        if (string.IsNullOrEmpty(folder)) return;
        Check(folder, options.GuidesPath is null ? "guides" : "images and other files");
        options.PublicIsInGuides = options.GuidesPath is null;
        options.GuidesPath ??= folder;
        options.PublicPath ??= Path.Combine(folder, "public");

        void Check(string given, string without)
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(contentRoot, given)));
            if (logger is null || Directory.Exists(full) || File.Exists(full)) return;
            var hint = Closest(Path.GetFileName(full), Path.GetDirectoryName(full)) is { } near ? $" Did you mean \"{near}\"?"
                : isDevelopment || given == "content" || Path.IsPathRooted(given) ? ""
                : $" Is it in your project? To publish it with the app, add <DoclyContent>{given}</DoclyContent> to a PropertyGroup in the project file.";
            logger.LogWarning("There is no \"{Path}\", so the docs have no {Without}. Docly looked for {Full}.{Hint}", given, without, full, hint);
        }
    }

    /// <summary>The name in a folder that is most like <paramref name="name"/>, or null when none is close.</summary>
    private static string? Closest(string name, string? folder)
    {
        if (!Directory.Exists(folder)) return null;
        var found = Directory.EnumerateFileSystemEntries(folder)
            .Select(entry => Path.GetFileName(entry))
            .Select(other => (Name: other, Far: Distance(name.ToLowerInvariant(), other.ToLowerInvariant())))
            .OrderBy(other => other.Far).FirstOrDefault();
        return found.Name is not null && found.Far <= (name.Length + 2) / 3 ? found.Name : null;
    }

    /// <summary>How many letters to add, remove or change to get from one text to the other.</summary>
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var next = new int[row.Length];
            next[0] = i;
            for (var j = 1; j <= b.Length; j++) next[j] = Math.Min(Math.Min(row[j], next[j - 1]) + 1, row[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            row = next;
        }
        return row[^1];
    }
}
