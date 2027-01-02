using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>The docs' address for AI tools (<see cref="DoclyOptions.Mcp"/>): they can search the docs and read a page.</summary>
internal sealed class DoclyMcp(DoclyOptions options, DoclyCorpus corpus, ILogger? logger)
{
    /// <summary>A search is a few words.</summary>
    private const int Most = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal sealed record Answer(int Status, string Body, bool NeedsPages = false);

    private sealed record Sent(string? Version, string? Method, string? Name);

    private sealed record Context(string? Title, string Origin, Sent Headers, string? Problem = null);

    public async Task<IResult> Handle(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        // A browser says which site's page is asking. AI tools aren't pages.
        if (ctx.Request.Headers.Origin.ToString() is { Length: > 0 } from && !IsOwn(ctx, from)) return Refused(403, "Pages of other sites can't ask here");
        var type = (ctx.Request.ContentType ?? "").Split(';')[0].Trim();
        if (!type.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return Refused(415, "Send the message as application/json");
        if (await DoclySent.ReadText(ctx, Most) is not { } message) return Refused(413, "The message is too long");

        var headers = ctx.Request.Headers;
        var context = new Context(options.Title, $"{ctx.Request.Scheme}://{ctx.Request.Host}", new(headers["MCP-Protocol-Version"], headers["Mcp-Method"], headers["Mcp-Name"]));
        var answer = DoclyRenderer.AnswerMcp(message, JsonSerializer.Serialize(context, Json));
        if (answer.NeedsPages)
        {
            try
            {
                answer = await corpus.AnswerMcp(ctx, message, JsonSerializer.Serialize(context, Json));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger?.LogError(e, "Docly couldn't search the docs for an AI tool.");
                answer = DoclyRenderer.AnswerMcp(message, JsonSerializer.Serialize(context with { Problem = "The docs can't be searched right now. Try again later." }, Json));
            }
        }
        return answer.Body.Length == 0 ? Results.StatusCode(answer.Status) : Results.Text(answer.Body, "application/json", Encoding.UTF8, answer.Status);
    }

    private bool IsOwn(HttpContext ctx, string from)
    {
        if (!Uri.TryCreate(from, UriKind.Absolute, out var page)) return false;
        return page.Authority.Equals(ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase)
            || (Uri.TryCreate(options.SiteUrl, UriKind.Absolute, out var site) && page.Authority.Equals(site.Authority, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Older tools ask for a stream of news with GET. There is none.</summary>
    public static bool AsksForNews(HttpContext ctx) => ctx.Request.Headers.Accept.ToString().Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);

    public static IResult NoNews(HttpContext ctx)
    {
        ctx.Response.Headers.Allow = "POST";
        return Refused(405, "Send a message with POST");
    }

    private static IResult Refused(int status, string message) =>
        Results.Json(new { jsonrpc = "2.0", id = (object?)null, error = new { code = -32600, message } }, statusCode: status);
}
