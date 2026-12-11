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
internal sealed class DoclyContent(DoclyOptions options, string contentRoot)
{
    private static readonly HttpClient Loopback = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly ConcurrentDictionary<string, (DateTime At, object? Value)> _cache = new();

    private async Task<T?> Cached<T>(string key, Func<Task<T?>> load)
    {
        var ttl = options.CacheDuration;
        if (ttl > TimeSpan.Zero && _cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < ttl) return (T?)hit.Value;
        var value = await load();
        if (ttl > TimeSpan.Zero)
        {
            if (_cache.Count > 4000) _cache.Clear();
            _cache[key] = (DateTime.UtcNow, value);
        }
        return value;
    }

    public Task<T?> Rendered<T>(string key, Func<T?> render) => Cached("render:" + key, () => Task.FromResult(render()));

    public static string Hash(string? text) =>
        text is null ? "-" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    public async Task<string?> LoadSpec(HttpContext ctx, string documentName)
    {
        if (options.SpecProvider is { } provider)
            return await Cached($"spec:provider:{documentName}", () => provider(ctx, documentName));

        var path = options.OpenApiRoutePattern.Replace("{documentName}", documentName);
        var endpoint = FindEndpoint(ctx, path, out var routeValues);
        if (endpoint is not null)
        {
            if (!await IsAuthorized(ctx, endpoint)) return null;
            return await Cached($"spec:endpoint:{documentName}", () => InvokeEndpoint(ctx, endpoint, path, routeValues!));
        }
        var creds = Hash(ctx.Request.Headers.Cookie.ToString() + "|" + ctx.Request.Headers.Authorization.ToString());
        return await Cached($"spec:loopback:{documentName}:{creds}", () => FetchLoopback(ctx, path));
    }

    private static RouteEndpoint? FindEndpoint(HttpContext ctx, string path, out RouteValueDictionary? values)
    {
        values = null;
        var source = ctx.RequestServices.GetService<EndpointDataSource>();
        if (source is null) return null;
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>();
            if (methods is not null && methods.HttpMethods.Count > 0 && !methods.HttpMethods.Contains("GET", StringComparer.OrdinalIgnoreCase)) continue;
            if (endpoint.RoutePattern.RawText is not { } raw || endpoint.RequestDelegate is null) continue;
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
        var url = $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}{path}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, application/yaml;q=0.9, */*;q=0.5");
        foreach (var name in new[] { "Cookie", "Authorization" })
            if (ctx.Request.Headers.TryGetValue(name, out var v)) request.Headers.TryAddWithoutValidation(name, v.ToString());
        try
        {
            using var response = await Loopback.SendAsync(request, ctx.RequestAborted);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ctx.RequestAborted) : null;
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
            .Where(g => !g.Path.Split('/').Any(seg => seg.StartsWith('.')))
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
