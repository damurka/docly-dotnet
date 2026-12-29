using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;

namespace Docly.AspNetCore;

/// <summary>Loads the inputs a page needs (OpenAPI documents, guides, changelog) and caches them.</summary>
internal sealed class DoclyContent(DoclyOptions options, string contentRoot, bool isDevelopment)
{
    // How long to keep what pages are made from. While someone writes, a page they reload has their last change.
    private readonly TimeSpan _sources = isDevelopment && !options.CacheDurationIsSet ? TimeSpan.FromSeconds(1) : options.CacheDuration;
    // Shared by every reader, so it keeps no cookies and follows redirects itself (FetchLoopback).
    private static readonly HttpClient Loopback = new(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ConcurrentDictionary<string, (DateTime At, object? Value)> _cache = new();
    // Apart from the pages: each reader can have their own copy of a document, and it can be large.
    private readonly ConcurrentDictionary<string, (DateTime At, object? Value)> _specs = new();

    private Task<T?> Cached<T>(string key, Func<Task<T?>> load) => Cached(_cache, 1000, key, load, _sources);

    private async Task<T?> Cached<T>(ConcurrentDictionary<string, (DateTime At, object? Value)> cache, int most, string key, Func<Task<T?>> load, TimeSpan ttl, Func<T, bool>? keep = null)
    {
        if (ttl > TimeSpan.Zero && cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < ttl) return (T?)hit.Value;
        var value = await load();
        if (ttl > TimeSpan.Zero && (keep is null || value is null || keep(value)))
        {
            if (cache.Count >= most)
            {
                foreach (var (old, entry) in cache) if (DateTime.UtcNow - entry.At >= ttl) cache.TryRemove(old, out _);
                if (cache.Count >= most) cache.Clear();
            }
            cache[key] = (DateTime.UtcNow, value);
        }
        return value;
    }

    /// <summary>What is made from the sources. <paramref name="key"/> must change when they do.</summary>
    public Task<T?> Rendered<T>(string key, Func<T?> render, Func<T, bool>? keep = null) =>
        Cached(_cache, 1000, "render:" + key, () => Task.FromResult(render()), options.CacheDuration, keep);

    /// <summary>What is made from the guides and the changelog, for as long as they are kept.</summary>
    public Task<T?> FromFiles<T>(string key, Func<T?> make) => Cached("files:" + key, () => Task.FromResult(make()));

    public static string Hash(string? text) =>
        text is null ? "-" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    public async Task<string?> LoadSpec(HttpContext ctx, string documentName)
    {
        // It gets the request, so it can answer each one differently: its answer isn't kept.
        if (options.SpecProvider is { } provider) return await provider(ctx, documentName);

        var path = options.OpenApiRoutePattern.Replace("{documentName}", documentName);
        // Part of each key: the request's Host is in the document ("servers"), and anyone can send any Host.
        var origin = $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}";
        var reader = Hash(ctx.Request.Headers.Cookie.ToString() + "|" + ctx.Request.Headers.Authorization.ToString() + "|" + ctx.User.Identity?.Name);
        var endpoint = FindEndpoint(ctx, path, out var routeValues);
        if (endpoint is not null)
        {
            if (!await IsAuthorized(ctx, endpoint)) return null;
            // The endpoint sees who is signed in, but not the request's headers.
            var user = ctx.User.Identities.Any(i => i.IsAuthenticated) ? reader : "";
            return await Cached(_specs, 100, $"endpoint:{documentName}:{origin}:{user}", () => InvokeEndpoint(ctx, endpoint, path, routeValues!), _sources);
        }
        return await Cached(_specs, 100, $"loopback:{documentName}:{origin}:{reader}", () => FetchLoopback(ctx, path), _sources);
    }

    /// <summary>Whether a document is fetched from the host that the request names, rather than made in this app.</summary>
    public bool ComesFromHost(HttpContext ctx, string documentName) =>
        options.SpecProvider is null && FindEndpoint(ctx, options.OpenApiRoutePattern.Replace("{documentName}", documentName), out _) is null;

    /// <summary>Marks Docly's own addresses.</summary>
    internal sealed record Own;

    /// <summary>
    /// Whether the request is for where the app has its OpenAPI document. It's never a page: with the docs at the top of the site,
    /// making one would ask for the document, which would ask for the page again, without end.
    /// </summary>
    public bool IsDocument(HttpContext ctx) => !options.GuidesOnly && options.SpecProvider is null
        && options.DocumentNames.Any(name => ctx.Request.Path.Equals(options.OpenApiRoutePattern.Replace("{documentName}", name), StringComparison.OrdinalIgnoreCase));

    private static RouteEndpoint? FindEndpoint(HttpContext ctx, string path, out RouteValueDictionary? values)
    {
        values = null;
        var source = ctx.RequestServices.GetService<EndpointDataSource>();
        if (source is null) return null;
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>();
            if (methods is not null && methods.HttpMethods.Count > 0 && !methods.HttpMethods.Contains("GET", StringComparer.OrdinalIgnoreCase)) continue;
            if (endpoint.RoutePattern.RawText is not { } raw || endpoint.RequestDelegate is null || endpoint.Metadata.GetMetadata<Own>() is not null) continue;
            var candidate = new RouteValueDictionary();
            if (new TemplateMatcher(TemplateParser.Parse(raw.TrimStart('/', '~')), new RouteValueDictionary()).TryMatch(path, candidate))
            {
                values = candidate;
                return endpoint;
            }
        }
        return null;
    }

    private static async Task<bool> IsAuthorized(HttpContext ctx, Endpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) return true;
        var data = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var policies = endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>();
        if (data.Count == 0 && policies.Count == 0) return true;
        var provider = ctx.RequestServices.GetService<IAuthorizationPolicyProvider>();
        var service = ctx.RequestServices.GetService<IAuthorizationService>();
        if (provider is null || service is null) return false;
        var policy = await AuthorizationPolicy.CombineAsync(provider, data, policies);
        return policy is null || (await service.AuthorizeAsync(ctx.User, endpoint, policy)).Succeeded;
    }

    private static async Task<string?> InvokeEndpoint(HttpContext ctx, RouteEndpoint endpoint, string path, RouteValueDictionary values)
    {
        var inner = new DefaultHttpContext { RequestServices = ctx.RequestServices, User = ctx.User };
        inner.Request.Method = HttpMethods.Get;
        inner.Request.Scheme = ctx.Request.Scheme;
        inner.Request.Host = ctx.Request.Host;
        inner.Request.PathBase = ctx.Request.PathBase;
        inner.Request.Path = path;
        inner.Request.RouteValues = values;
        inner.SetEndpoint(endpoint);
        using var body = new MemoryStream();
        inner.Response.Body = body;
        try
        {
            await endpoint.RequestDelegate!(inner);
            await inner.Response.CompleteAsync();
        }
        catch
        {
            return null;
        }
        return inner.Response.StatusCode is >= 200 and < 300 ? Encoding.UTF8.GetString(body.ToArray()) : null;
    }

    private static async Task<string?> FetchLoopback(HttpContext ctx, string path)
    {
        try
        {
            var start = new Uri($"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}{path}");
            var url = start;
            for (var hop = 0; hop < 5; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("Accept", "application/json, application/yaml;q=0.9, */*;q=0.5");
                foreach (var name in new[] { "Cookie", "Authorization" })
                    if (ctx.Request.Headers.TryGetValue(name, out var v)) request.Headers.TryAddWithoutValidation(name, v.ToString());
                using var response = await Loopback.SendAsync(request, ctx.RequestAborted);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    url = new Uri(url, location);
                    // A request can name any host, and a redirect could lead to a server that only this one can reach.
                    if (url.Host != start.Host || url.Scheme != Uri.UriSchemeHttps && (url.Scheme != start.Scheme || url.Port != start.Port)) return null;
                    continue;
                }
                return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ctx.RequestAborted) : null;
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    public Task<List<GuideFile>?> LoadGuides() => options.GuidesPath is not { } dir ? Task.FromResult<List<GuideFile>?>(null) : Cached("guides", () =>
    {
        var root = Path.GetFullPath(Path.Combine(contentRoot, dir));
        if (!Directory.Exists(root)) return Task.FromResult<List<GuideFile>?>(null);
        var files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mdx", StringComparison.OrdinalIgnoreCase))
            .Select(f => new GuideFile(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)))
            .Where(g => !g.Path.Split('/').Any(seg => seg.StartsWith('.')) && !(options.PublicIsInGuides && g.Path.StartsWith("public/", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(g => g.Path, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<List<GuideFile>?>(files);
    });

    public Task<string?> LoadChangelog() => options.ChangelogPath is not { } file ? Task.FromResult<string?>(null) : Cached("changelog", () =>
    {
        var path = Path.GetFullPath(Path.Combine(contentRoot, file));
        return Task.FromResult(File.Exists(path) ? File.ReadAllText(path) : null);
    });

    internal sealed record GuideFile(string Path, string Source);
}
