using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Docly.AspNetCore;

/// <summary>Matches only the docs' own addresses, so the rest of the app answers the others (<see cref="DoclyOptions.FallThrough"/>).</summary>
/// <param name="options">The site's options.</param>
/// <param name="content">The guides, which it finds pages in.</param>
/// <param name="isPublicFile">Whether there is a file for an address in <see cref="DoclyOptions.PublicPath"/>.</param>
/// <param name="inspect">Lists the pages and redirects of the guides and changelog it is given.</param>
internal sealed class DoclyAddresses(
    DoclyOptions options,
    DoclyContent content,
    Func<string, bool> isPublicFile,
    Func<List<DoclyContent.GuideFile>?, string?, DoclyRenderer.Site> inspect) : IRouteConstraint
{
    private static readonly HashSet<string> Files = ["llms.txt", "llms-full.txt", "sitemap.xml", "search.json", "robots.txt", "index.md"];

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        if (routeDirection == RouteDirection.UrlGeneration) return true;
        var address = (values[routeKey]?.ToString() ?? "").Trim('/');
        if (address.Length == 0 || Files.Contains(address) || options.Corpus && address == "ai/corpus.json" || address.StartsWith(".well-known/skills/", StringComparison.Ordinal) || address.StartsWith(".well-known/agent-skills/", StringComparison.Ordinal)) return true;
        var first = address.Split('/')[0];
        // Below a language or a version, a wrong address gets the docs' own "not found" page.
        if ((options.PrefixDefaultLocale ? options.Locales : options.Locales.Skip(1)).Any(l => l.Code.Equals(first, StringComparison.OrdinalIgnoreCase))) return true;
        if (!options.GuidesOnly && options.DocumentNames.Count > 1 && options.DocumentNames.Contains(first, StringComparer.OrdinalIgnoreCase)) return true;
        return isPublicFile(address) || Pages().Contains(address.EndsWith(".md", StringComparison.Ordinal) ? address[..^3] : address);
    }

    /// <summary>Every page and old address, without a language. Loading them only reads files, so nothing here waits.</summary>
    private HashSet<string> Pages() => content.FromFiles("addresses", () =>
    {
        var changelog = content.LoadChangelog().GetAwaiter().GetResult();
        var site = inspect(content.LoadGuides().GetAwaiter().GetResult(), changelog);
        var pages = site.Files.Keys.Concat(site.Redirects.Select(r => r[0]));
        return (changelog is null ? pages : pages.Append("changelog")).ToHashSet(StringComparer.Ordinal);
    }).GetAwaiter().GetResult()!;
}
