using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>Answers a reader's question (<see cref="DoclyOptions.AskAi"/>), and sends the answer on as the model writes it.</summary>
internal sealed class DoclyAsk(DoclyOptions options, DoclyCorpus corpus, ILogger? logger, TimeProvider clock)
{
    /// <summary>The largest question, with the page and the conversation it is about.</summary>
    private const int Most = 1024 * 1024;

    private readonly DoclyLimit? _hour = options.AskAi.PerReaderPerHour is { } hour ? new(hour, TimeSpan.FromHours(1), clock) : null;
    private readonly DoclyLimit? _day = options.AskAi.PerDay is { } day ? new(day, TimeSpan.FromDays(1), clock) : null;

    public static void Check(DoclyAskAiOptions ai)
    {
        if (ai.PerReaderPerHour < 1 || ai.PerDay < 1) throw new InvalidOperationException("AskAi.PerReaderPerHour and AskAi.PerDay must be 1 or more.");
    }

    /// <param name="ctx">The request.</param>
    /// <param name="allowed">Whether it comes from a page of another site that may ask.</param>
    public async Task<IResult> Handle(HttpContext ctx, bool allowed)
    {
        var reader = options.AskAi.Reader is { } who ? who(ctx) ?? "" : DoclyLimit.ReaderOf(ctx);
        // First, as even finding the pages is work.
        if (TooMany(ctx, reader) is { } enough) return enough;
        var (asked, refusal) = await DoclySent.Read(ctx, Most, "question", allowed);
        if (refusal is not null) return refusal;

        var stop = ctx.RequestAborted;
        try
        {
            var ready = await corpus.Prepare(ctx, asked!, options.AskAi.Rules, options.AskAi.Instructions, options.AskAi.ContextCharacters, stop);
            if (ready.Error is not null) return DoclySent.Refused(400, ready.Error);
            // Others may have asked in the meantime.
            if (TooMany(ctx, reader, count: true) is { } late) return late;
            var question = new DoclyQuestion(ready.Question, ready.Language, ready.System, ready.Messages, ready.Sources, ctx);
            await using var pieces = options.AskAi.Answer!(question, stop).GetAsyncEnumerator(stop);
            // The first piece comes before the status, so a model that doesn't answer is an error the reader can see.
            var more = await pieces.MoveNextAsync();
            while (more && pieces.Current.Length == 0) more = await pieces.MoveNextAsync();
            if (!more) throw new InvalidDataException("The model gave no text.");
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            for (; more; more = await pieces.MoveNextAsync())
            {
                await ctx.Response.WriteAsync(pieces.Current, stop);
                await ctx.Response.Body.FlushAsync(stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The reader left.
        }
        catch (Exception e)
        {
            logger?.LogError(e, "Docly couldn't answer a question.");
            if (!ctx.Response.HasStarted) return DoclySent.Refused(502, "The assistant isn't available right now.");
            ctx.Abort(); // so that half an answer doesn't look like all of it
        }
        return Results.Empty;
    }

    /// <summary>Null when there may be another question, which <paramref name="count"/> then counts.</summary>
    private IResult? TooMany(HttpContext ctx, string reader, bool count = false)
    {
        lock (this)
        {
            var seconds = Math.Max(_hour?.Wait(reader) ?? 0, _day?.Wait("") ?? 0);
            if (seconds > 0)
            {
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return DoclySent.Refused(429, "There have been too many questions. Try again later.", "limit");
            }
            if (count) { _hour?.Count(reader); _day?.Count(""); }
            return null;
        }
    }
}
