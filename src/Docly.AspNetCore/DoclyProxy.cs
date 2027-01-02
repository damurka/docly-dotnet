using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Docly.AspNetCore;

/// <summary>
/// Sends a reader's request on to the API (<see cref="DoclyOptions.TryItProxy"/>), for an API that browsers can't call from
/// the docs (CORS). What comes in and what goes out have the same form: a line of JSON, then the body as it is. So neither
/// the docs' own cookies nor the API's headers get mixed up with the other's.
/// </summary>
internal sealed class DoclyProxy(DoclyOptions options, DoclyContent content, bool isDevelopment)
{
    private const int Most = 10 * 1024 * 1024;
    private const string Type = "application/octet-stream";
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    // Shared by every reader: it keeps no cookies, and says nothing about the request that it works for.
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All, ActivityHeadersPropagator = null,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly HashSet<string> Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];
    // Headers about the connection itself, and those that say who is asking, which an API may trust.
    private static readonly Regex NotSent = new("^(host|connection|keep-alive|transfer-encoding|te|trailer|upgrade|expect|content-length|forwarded|via|x-real-ip|(proxy|sec|x-forwarded)-.*)$", RegexOptions.IgnoreCase);
    private static readonly Regex NotShown = new("^(set-cookie2?|connection|keep-alive|transfer-encoding|content-encoding|content-length)$", RegexOptions.IgnoreCase);
    // An answer in pieces, as AI models give it. It is sent on as it comes.
    private static readonly Regex Live = new(@"^(text/event-stream|application/(x-ndjson|ndjson|jsonl|json-seq))\z", RegexOptions.IgnoreCase);
    private static readonly Regex HeaderName = new(@"^[\w!#$%&'*+.^`|~-]+\z", RegexOptions.ECMAScript);
    private static readonly Regex Upwards = new(@"(^|/|%2f|%5c)(\.|%2e){2}(/|%2f|%5c|\z)", RegexOptions.IgnoreCase);

    private sealed record Addresses(string? Base, string[] Tokens);
    private sealed record Asked(Uri? Url, HttpMethod Method, List<(string Name, string Value)> Headers, string Line, byte[] Body);

    public async Task<IResult> Handle(HttpContext ctx, string document)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (options.DocumentNames.FirstOrDefault(n => n.Equals(document, StringComparison.OrdinalIgnoreCase)) is not { } name) return Results.NotFound();

        // A page of another site can't send this type without asking first, and gets no answer to that.
        var type = (ctx.Request.ContentType ?? "").Split(';')[0].Trim();
        if (!type.Equals(Type, StringComparison.OrdinalIgnoreCase)) return Refused(ctx, 415, "The request has the wrong type");
        if (ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site != "same-origin") return Refused(ctx, 403, "Only pages of these docs can send requests");
        if (!isDevelopment && content.ComesFromHost(ctx, name) && AnyHost(ctx))
            return Refused(ctx, 403, "To send requests, the docs need AllowedHosts in appsettings.json to name their own host");

        if (await ReadAll(ctx.Request.Body, ctx.RequestAborted) is not { } body) return Refused(ctx, 413, "The request is larger than 10 MB");
        if (Parse(body) is not { } asked) return Refused(ctx, 400, "The request isn't complete");
        if (await content.LoadSpec(ctx, name) is not { } specText) return Refused(ctx, 503, "Couldn't load the OpenAPI document");

        var rules = (await content.Rendered($"proxy:{name}:{DoclyContent.Hash(specText)}", () => DoclyRenderer.ProxyRules(new { cfg = new { serverUrl = options.ServerUrl }, specText })))!;
        var addresses = JsonSerializer.Deserialize<Addresses>(DoclyRenderer.ProxyAddresses(rules, asked.Line), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        if (asked.Url is not { } url || !IsAllowed(url, addresses.Base, addresses.Tokens) || IsOwnHost(ctx, url))
            return Refused(ctx, 403, $"This address isn't one of the servers of \"{name}\"");
        if (!isDevelopment && IsPrivate(url)) return Refused(ctx, 403, $"The docs reach {url.Host} only in development. Set ASPNETCORE_ENVIRONMENT to \"Development\"");
        return await Send(ctx, asked, url, addresses.Base);
    }

    private static async Task<IResult> Send(HttpContext ctx, Asked asked, Uri url, string? root)
    {
        var reading = asked.Method == HttpMethod.Get || asked.Method == HttpMethod.Head;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        stop.CancelAfter(Longest);
        try
        {
            for (var hop = 0; ; hop++)
            {
                using var request = RequestFor(asked, url, reading);
                using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                // A redirect within the API is followed. The reader sees any other as it is.
                if (reading && hop < 5 && (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location
                    && Uri.TryCreate(url, location, out var next) && IsAllowed(next, root, []) && !IsOwnHost(ctx, next))
                {
                    url = next;
                    continue;
                }
                var headers = response.Headers.Concat(response.Content.Headers).Where(h => !NotShown.IsMatch(h.Key))
                    .ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(", ", h.Value));
                var head = new { status = (int)response.StatusCode, statusText = response.ReasonPhrase ?? "", headers };
                var coming = await response.Content.ReadAsStreamAsync(stop.Token);
                if (Live.IsMatch(response.Content.Headers.ContentType?.MediaType ?? ""))
                {
                    stop.CancelAfter(Timeout.InfiniteTimeSpan); // it can take as long as it likes, while the reader is there
                    await SendLive(ctx, head, coming, stop.Token);
                    return Results.Empty;
                }
                if (await ReadAll(coming, stop.Token) is not { } answer) return Refused(ctx, 502, "The answer is larger than 10 MB");
                return Framed(ctx, 200, head, answer);
            }
        }
        catch (Exception) when (ctx.Response.HasStarted)
        {
            return Results.Empty; // the reader left, or the answer was cut off
        }
        catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            return Refused(ctx, 504, $"No answer within {Longest.TotalSeconds} seconds");
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            return Refused(ctx, 502, $"Can't reach {url.Authority}");
        }
    }

    /// <summary>Sends each piece on at once, up to <see cref="Most"/> bytes.</summary>
    private static async Task SendLive(HttpContext ctx, object head, Stream coming, CancellationToken cancellationToken)
    {
        ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        ctx.Response.ContentType = Type;
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        await ctx.Response.Body.WriteAsync((byte[])[.. JsonSerializer.SerializeToUtf8Bytes(head), (byte)'\n'], cancellationToken);
        await ctx.Response.Body.FlushAsync(cancellationToken);
        var part = new byte[16 * 1024];
        var sent = 0;
        for (int read; sent < Most && (read = await coming.ReadAsync(part, cancellationToken)) > 0; sent += read)
        {
            await ctx.Response.Body.WriteAsync(part.AsMemory(0, read), cancellationToken);
            await ctx.Response.Body.FlushAsync(cancellationToken);
        }
    }

    private static HttpRequestMessage RequestFor(Asked asked, Uri url, bool reading)
    {
        var request = new HttpRequestMessage(asked.Method, url);
        if (!reading) request.Content = new ByteArrayContent(asked.Body);
        foreach (var (name, value) in asked.Headers)
            if (!request.Headers.TryAddWithoutValidation(name, value)) request.Content?.Headers.TryAddWithoutValidation(name, value);
        if (!request.Headers.Contains("User-Agent")) request.Headers.TryAddWithoutValidation("User-Agent", "Docly"); // some APIs refuse requests without one
        return request;
    }

    private static Asked? Parse(byte[] body)
    {
        var end = Array.IndexOf(body, (byte)'\n');
        if (end < 0) return null;
        try
        {
            var line = Encoding.UTF8.GetString(body, 0, end);
            using var json = JsonDocument.Parse(line);
            var method = json.RootElement.GetProperty("method").GetString();
            if (method is null || !Methods.Contains(method)) return null;
            var headers = new List<(string, string)>();
            if (json.RootElement.TryGetProperty("headers", out var given))
                foreach (var header in given.EnumerateObject())
                {
                    var value = header.Value.GetString();
                    if (value is null || value.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0 || !HeaderName.IsMatch(header.Name)) return null;
                    if (!NotSent.IsMatch(header.Name)) headers.Add((header.Name, value));
                }
            Uri.TryCreate(json.RootElement.GetProperty("url").GetString(), UriKind.Absolute, out var url);
            return new Asked(url, new HttpMethod(method), headers, line, body[(end + 1)..]);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsAllowed(Uri url, string? root, string[] tokens)
    {
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0) return false;
        if (tokens.Any(t => Uri.TryCreate(t, UriKind.Absolute, out var token) && token.AbsoluteUri == url.AbsoluteUri)) return true;
        if (!Uri.TryCreate(root, UriKind.Absolute, out var from) || Upwards.IsMatch(url.AbsolutePath)) return false;
        var folder = from.AbsolutePath.TrimEnd('/');
        return url.Scheme == from.Scheme && url.Authority == from.Authority && (url.AbsolutePath == folder || url.AbsolutePath.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>
    /// The host that was asked for. ASP.NET Core writes it in the document as the server, and a request can name any host.
    /// Browsers reach the docs' own host without help.
    /// </summary>
    private static bool IsOwnHost(HttpContext ctx, Uri url) =>
        !Uri.TryCreate($"{url.Scheme}://{ctx.Request.Host}", UriKind.Absolute, out var own) || own.Authority == url.Authority;

    private static bool AnyHost(HttpContext ctx) =>
        ctx.RequestServices.GetService<IOptions<HostFilteringOptions>>()?.Value.AllowedHosts is not { Count: > 0 } hosts || hosts.Any(h => h is "*" or "[::]" or "0.0.0.0");

    /// <summary>This computer, or the address at which cloud providers give a server its keys.</summary>
    private static bool IsPrivate(Uri url)
    {
        if (url.Host is "localhost" || url.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(url.Host.Trim('[', ']'), out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetwork) return IPAddress.IsLoopback(ip) || ip.GetAddressBytes() is [0, ..] or [169, 254, ..];
        return IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.Equals(IPAddress.IPv6Any) || url.Host.StartsWith("[fd00:ec2:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null when there is too much.</summary>
    private static async Task<byte[]?> ReadAll(Stream stream, CancellationToken cancellationToken)
    {
        using var all = new MemoryStream();
        var part = new byte[81920];
        for (int read; (read = await stream.ReadAsync(part, cancellationToken)) > 0;)
        {
            if (all.Length + read > Most) return null;
            all.Write(part, 0, read);
        }
        return all.ToArray();
    }

    private static IResult Refused(HttpContext ctx, int status, string error) => Framed(ctx, status, new { error }, []);

    private static IResult Framed(HttpContext ctx, int status, object head, byte[] body)
    {
        ctx.Response.StatusCode = status;
        return Results.Bytes([.. JsonSerializer.SerializeToUtf8Bytes(head), (byte)'\n', .. body], Type);
    }
}
