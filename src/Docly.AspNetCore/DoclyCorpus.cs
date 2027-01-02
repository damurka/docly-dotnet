using System.Text.Json;
using Jint;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>
/// All of the site's text in sections, for AI: the file at <c>ai/corpus.json</c>, the search in it and what the model is told.
/// It can be large, so it stays inside the engine that made it instead of going in with every question.
/// </summary>
internal sealed class DoclyCorpus(DoclyOptions options, Func<HttpContext?, string, Task<DoclyCorpus.Sources>> load, int most = 4)
{
    /// <summary>What the site is made of. <c>Input</c> is for the renderer, and <c>Key</c> changes when anything in it does.</summary>
    /// <param name="Input">What to give the renderer, or the finished text (a string) of docs in another app.</param>
    /// <param name="Key">Changes when anything in it does.</param>
    internal sealed record Sources(object Input, string Key);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    // Readers can each have their own API document, so by default there can be a few.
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
                if (!_ready && input is string text) DoclyRenderer.Call(_engine, "loadCorpus", text);
                else if (!_ready) DoclyRenderer.Call(_engine, "holdCorpus", JsonSerializer.Serialize(input, Json));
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

    internal DoclyOptions Options => options;

    /// <summary>The site's name for the assistant. Null for the one that comes with the pages.</summary>
    public string? Title { get; init; } = options.Title;

    public async Task<IReadOnlyList<DoclySearchResult>> Search(HttpContext? ctx, string question, string? language, int budget)
    {
        var (made, input) = await For(ctx);
        var found = JsonSerializer.Deserialize<List<Excerpt>>(await made.Ask(input, ctx?.RequestAborted ?? default, "searchCorpus", question, JsonSerializer.Serialize(new { language, budget }, Json)), Json)!;
        return [.. found.Select(e => new DoclySearchResult(e.Page.Title, e.Page.Url, e.Page.Lang, e.Score,
            [.. e.Sections.Select(s => new DoclySearchSection(s.Heading, s.Anchor.Length > 0 ? $"{e.Page.Url}#{s.Anchor}" : e.Page.Url, s.Text))]))];
    }

    /// <param name="ctx">The reader's request.</param>
    /// <param name="asked">What the browser sent, as JSON.</param>
    /// <param name="rules">The site's own rules instead of Docly's.</param>
    /// <param name="instructions">More rules.</param>
    /// <param name="budget">The most characters of the docs.</param>
    /// <param name="stop">Stops the work.</param>
    public async Task<DoclyPreparedQuestion> Prepare(HttpContext? ctx, string asked, string? rules, string? instructions, int budget, CancellationToken stop)
    {
        var (made, input) = await For(ctx);
        var settings = JsonSerializer.Serialize(new { title = Title, rules, instructions, budget }, Json);
        return JsonSerializer.Deserialize<DoclyPreparedQuestion>(await made.Ask(input, stop, "prepareAnswer", asked, settings), Json)!;
    }

    /// <summary>What to answer an AI tool that searches the docs or reads a page.</summary>
    public async Task<DoclyMcp.Answer> AnswerMcp(HttpContext ctx, string message, string context)
    {
        var (made, input) = await For(ctx);
        return DoclyRenderer.ReadMcp(await made.Ask(input, ctx.RequestAborted, "answerMcp", message, context));
    }

    private async Task<(Made Made, object Input)> For(HttpContext? ctx)
    {
        var sources = await load(ctx, ctx?.Request.PathBase.Value ?? "");
        lock (_made)
        {
            var made = _made.Find(m => m.Key == sources.Key);
            if (made is not null) _made.Remove(made);
            _made.Insert(0, made ??= new Made(sources.Key));
            if (_made.Count > most) _made.RemoveAt(most);
            return (made, sources.Input);
        }
    }

    private sealed record Excerpt(Page Page, double Score, List<Section> Sections);
    private sealed record Page(string Title, string Url, string Lang);
    private sealed record Section(string Anchor, string Heading, string Text);
}
