using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>Answers a reader's question (<see cref="DoclyOptions.AskAi"/>), and sends the answer on as the model writes it.</summary>
internal sealed class DoclyAsk(DoclyOptions options, DoclyCorpus corpus, ILogger? logger)
{
    /// <summary>The largest question, with the page and the conversation it is about.</summary>
    private const int Most = 1024 * 1024;

    public async Task<IResult> Handle(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        // A page of another site can't send this type without asking first, and gets no answer to that.
        var type = (ctx.Request.ContentType ?? "").Split(';')[0].Trim();
        if (!type.Equals("application/json", StringComparison.OrdinalIgnoreCase)) return Refused(415, "The question has the wrong type");
        if (ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site != "same-origin") return Refused(403, "Only pages of these docs can ask");
        if (await Read(ctx) is not { } asked) return Refused(413, "The question is too long");
        try { using (JsonDocument.Parse(asked)) { } }
        catch (JsonException) { return Refused(400, "The question isn't complete"); }

        var stop = ctx.RequestAborted;
        try
        {
            var ready = await corpus.Prepare(ctx, asked);
            if (ready.Error is not null) return Refused(400, ready.Error);
            var question = new DoclyQuestion(ready.Question, ready.Language, ready.System, ready.Messages, ready.Sources, ctx);
            await using var pieces = options.AskAi.Answer!(question, stop).GetAsyncEnumerator(stop);
            // The first piece comes before the status, so a model that doesn't answer is an error the reader can see.
            var more = await pieces.MoveNextAsync();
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
            if (!ctx.Response.HasStarted) return Refused(502, "The assistant isn't available right now.");
            ctx.Abort(); // so that half an answer doesn't look like all of it
        }
        return Results.Empty;
    }

    private static IResult Refused(int status, string error) => Results.Json(new { error }, statusCode: status);

    /// <summary>Null when it's too large.</summary>
    private static async Task<string?> Read(HttpContext ctx)
    {
        using var all = new MemoryStream();
        var part = new byte[16 * 1024];
        for (int read; (read = await ctx.Request.Body.ReadAsync(part, ctx.RequestAborted)) > 0;)
        {
            if (all.Length + read > Most) return null;
            all.Write(part, 0, read);
        }
        return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }
}
