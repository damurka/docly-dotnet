using System.Text.Json;
using Jint;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>
/// All of the site's text in sections, for AI: the file at <c>ai/corpus.json</c>, the search in it and what the model is told.
/// It can be large, so it stays inside the engine that made it instead of going in with every question.
/// </summary>
internal sealed class DoclyCorpus(DoclyOptions options, Func<HttpContext?, string, Task<DoclyCorpus.Sources>> load)
{
    /// <summary>What the site is made of. <c>Input</c> is for the renderer, and <c>Key</c> changes when anything in it does.</summary>
    internal sealed record Sources(object Input, string Key);

    /// <summary>What to send the model, or why the question can't be asked.</summary>
    internal sealed record Prepared(string? Error, string Question, string Language, string System, List<DoclyMessage> Messages, List<DoclySource> Sources);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // Readers can each have their own API document, so there can be a few.
    private const int Most = 4;
    private readonly List<Made> _made = [];

    /// <summary>One version of the text.</summary>
    private sealed class Made(string key)
    {
        public string Key { get; } = key;
        // An engine does one thing at a time. Making the text of a large site takes seconds, so the others wait without a thread.
        private readonly SemaphoreSlim _free = new(1, 1);
        private Engine? _engine;
        private bool _ready;
        private (string Origin, string Text) _file;

        public Task<string> Ask(object input, CancellationToken stop, string function, params string[] args) => Use(input, stop, engine => DoclyRenderer.Call(engine, function, args));

        public Task<string> File(object input, CancellationToken stop, string origin) => Use(input, stop, engine =>
        {
            if (_file.Text is null || _file.Origin != origin) _file = (origin, DoclyRenderer.Call(engine, "corpusAt", origin));
            return _file.Text;
        });

        private async Task<string> Use(object input, CancellationToken stop, Func<Engine, string> work)
        {
            await _free.WaitAsync(stop);
            try
            {
                _engine ??= DoclyRenderer.Create();
                if (!_ready) DoclyRenderer.Call(_engine, "holdCorpus", JsonSerializer.Serialize(input, Json));
                _ready = true;
                return work(_engine);
            }
            finally
            {
                _free.Release();
            }
        }
    }

    /// <summary>Makes the text before anyone asks. It needs no request on a site with only guides.</summary>
    public async Task Prepare()
    {
        var (made, input) = await For(null);
        await made.Ask(input, CancellationToken.None, "searchCorpus", "", "{}");
    }

    public async Task<(string Version, string Text)> File(HttpContext ctx)
    {
        var (made, input) = await For(ctx);
        // With a SiteUrl the addresses in it are always the same, whatever host was asked for.
        return (made.Key, await made.File(input, ctx.RequestAborted, options.SiteUrl is null ? $"{ctx.Request.Scheme}://{ctx.Request.Host}" : ""));
    }

    public async Task<IReadOnlyList<DoclySearchResult>> Search(HttpContext? ctx, string question, string? language, int budget)
    {
        var (made, input) = await For(ctx);
        var found = JsonSerializer.Deserialize<List<Excerpt>>(await made.Ask(input, ctx?.RequestAborted ?? default, "searchCorpus", question, JsonSerializer.Serialize(new { language, budget }, Json)), Json)!;
        return [.. found.Select(e => new DoclySearchResult(e.Page.Title, e.Page.Url, e.Page.Lang, e.Score,
            [.. e.Sections.Select(s => new DoclySearchSection(s.Heading, s.Anchor.Length > 0 ? $"{e.Page.Url}#{s.Anchor}" : e.Page.Url, s.Text))]))];
    }

    /// <param name="ctx">The reader's request.</param>
    /// <param name="asked">What the browser sent, as JSON.</param>
    public async Task<Prepared> Prepare(HttpContext ctx, string asked)
    {
        var (made, input) = await For(ctx);
        var settings = JsonSerializer.Serialize(new { title = options.Title, instructions = options.AskAi.Instructions, budget = options.AskAi.ContextCharacters }, Json);
        return JsonSerializer.Deserialize<Prepared>(await made.Ask(input, ctx.RequestAborted, "prepareAnswer", asked, settings), Json)!;
    }

    private async Task<(Made Made, object Input)> For(HttpContext? ctx)
    {
        var sources = await load(ctx, ctx?.Request.PathBase.Value ?? "");
        lock (_made)
        {
            var made = _made.Find(m => m.Key == sources.Key);
            if (made is not null) _made.Remove(made);
            _made.Insert(0, made ??= new Made(sources.Key));
            if (_made.Count > Most) _made.RemoveAt(Most);
            return (made, sources.Input);
        }
    }

    private sealed record Excerpt(Page Page, double Score, List<Section> Sections);
    private sealed record Page(string Title, string Url, string Lang);
    private sealed record Section(string Anchor, string Heading, string Text);
}
