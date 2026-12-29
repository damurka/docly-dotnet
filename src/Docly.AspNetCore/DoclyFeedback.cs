using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>A reader's answer to "Was this page helpful?".</summary>
/// <param name="Page">The page's address below the docs, without its language.</param>
/// <param name="Helpful">Whether it was.</param>
/// <param name="Locale">The language of the page; null when the site has one.</param>
/// <param name="At">When they answered.</param>
/// <param name="HttpContext">The reader's request, for your services. It isn't part of the JSON.</param>
public sealed record DoclyFeedback(string Page, bool Helpful, string? Locale, DateTimeOffset At, [property: JsonIgnore] HttpContext HttpContext);

/// <summary>Receives readers' answers, and keeps them in <see cref="DoclyOptions.FeedbackFile"/> or gives them to <see cref="DoclyOptions.SaveFeedback"/>.</summary>
/// <param name="options">The site's options.</param>
/// <param name="contentRoot">The app's folder.</param>
/// <param name="pages">The addresses of the guides in a language.</param>
/// <param name="logger">The app's log.</param>
/// <param name="clock">The time.</param>
internal sealed class DoclyFeedbackBox(DoclyOptions options, string contentRoot, Func<string?, Task<HashSet<string>>> pages, ILogger? logger, TimeProvider clock)
{
    private const int Most = 16 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>More than anyone reads in an hour. Without it, a script could fill the disk.</summary>
    private readonly DoclyLimit _limit = new(60, TimeSpan.FromHours(1), clock);
    private readonly SemaphoreSlim _file = new(1, 1);

    private sealed record Sent(string? Page, bool? Helpful, string? Locale);

    public async Task<IResult> Handle(HttpContext ctx)
    {
        var reader = DoclyLimit.ReaderOf(ctx);
        if (_limit.Wait(reader) > 0) return DoclySent.Refused(429, "That's enough feedback for now");
        var (json, refusal) = await DoclySent.Read(ctx, Most, "feedback");
        if (refusal is not null) return refusal;
        Sent? sent;
        try { sent = JsonSerializer.Deserialize<Sent>(json!, Json); }
        catch (JsonException) { sent = null; }
        if (sent is not { Page: not null, Helpful: { } helpful }) return DoclySent.Refused(400, "The feedback isn't complete");
        var locale = (options.Locales.FirstOrDefault(l => l.Code == sent.Locale) ?? options.Locales.FirstOrDefault())?.Code;
        var page = sent.Page.Trim('/');
        if (!(await pages(locale)).Contains(page)) return DoclySent.Refused(400, "There is no such page");

        _limit.Count(reader);
        var feedback = new DoclyFeedback(page, helpful, locale, clock.GetUtcNow(), ctx);
        try
        {
            if (options.SaveFeedback is { } save) await save(feedback, ctx.RequestAborted);
            else await Write(JsonSerializer.Serialize(feedback, Json) + "\n");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger?.LogError(e, "Docly couldn't keep a reader's feedback.");
            return DoclySent.Refused(500, "The feedback couldn't be kept");
        }
        return Results.NoContent();
    }

    private async Task Write(string line)
    {
        var path = Path.GetFullPath(Path.Combine(contentRoot, options.FeedbackFile!));
        await _file.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.AppendAllTextAsync(path, line);
        }
        finally
        {
            _file.Release();
        }
    }
}
