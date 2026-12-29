using Microsoft.AspNetCore.StaticFiles;

namespace Docly.AspNetCore;

/// <summary>Finds the files of <see cref="DoclyOptions.PublicPath"/>, and never one outside it or a hidden one.</summary>
internal static class DoclyPublicFiles
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    public static string ContentTypeOf(string file) => ContentTypes.TryGetContentType(file, out var type) ? type : "application/octet-stream";

    /// <summary>The full path of the file at an address, or null when there is none that may be served.</summary>
    public static string? Find(string contentRoot, string folder, string requestPath)
    {
        var rootDir = Path.GetFullPath(Path.Combine(contentRoot, folder));
        var relative = Uri.UnescapeDataString(requestPath).TrimStart('/', '\\');
        // Files and folders such as .env and .git are never served, except .well-known.
        if (IsHidden(relative)) return null;
        var full = Path.GetFullPath(Path.Combine(rootDir, relative));
        var inside = full.StartsWith(rootDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        if (!inside || !File.Exists(full)) return null;
        // Windows also finds ".env.txt" as "ENV~1.TXT", and GetFullPath gives the real name of some of those.
        var found = Path.GetRelativePath(rootDir, full);
        return IsHidden(found) || !HasRealNames(rootDir, found) ? null : full;
    }

    private static bool IsHidden(string relative) => relative.Split('/', '\\').Any(part => part.StartsWith('.') && part != ".well-known");

    /// <summary>Whether each part is the real name of a file or folder, and not a short one.</summary>
    private static bool HasRealNames(string folder, string relative)
    {
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            if (part.Contains('~') && !Directory.EnumerateFileSystemEntries(folder).Any(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase))) return false;
            folder = Path.Combine(folder, part);
        }
        return true;
    }
}
