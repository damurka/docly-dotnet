using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>
/// Searches the docs from your own code, such as an assistant's. <c>AddDocly</c> registers it for the docs of this app, and
/// <c>AddDoclySearch</c> for those of another. Ask for it where you need it.
/// </summary>
public sealed class DoclySearch
{
    private DoclyCorpus? _docs;
    private bool _needsRequest;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>For <c>AddDocly</c>: <c>MapDocly</c> gives it the docs.</summary>
    public DoclySearch() { }

    internal DoclySearch(DoclyCorpus docs) => _docs = docs;

    internal void Use(DoclyCorpus docs, bool needsRequest)
    {
        if (_docs is not null) return; // the first docs that were mapped
        (_docs, _needsRequest) = (docs, needsRequest);
    }

    /// <summary>The sections of the docs that best match a question, by page, the best first.</summary>
    /// <param name="question">What to look for, in the reader's own words.</param>
    /// <param name="context">The current request. Docs with an API need it, to load the OpenAPI document.</param>
    /// <param name="language">The language of the docs, such as <c>fr</c>. Pages without a translation come in the first one.</param>
    /// <param name="budget">The most characters to bring.</param>
    public Task<IReadOnlyList<DoclySearchResult>> SearchAsync(string question, HttpContext? context = null, string? language = null, int budget = 24_000)
    {
        ArgumentNullException.ThrowIfNull(question);
        return Docs(context).Search(context, question, language, budget);
    }

    /// <summary>What to send a model for a reader's question: the instructions with the best pages, and the messages. It is what
    /// <c>WithAskAi</c> gives your function, for when the question comes to an endpoint of your own.</summary>
    /// <param name="asked">The question, and what is known about it.</param>
    /// <param name="context">The current request. Docs with an API need it, to load the OpenAPI document.</param>
    /// <param name="stop">Stops the work.</param>
    public Task<DoclyPreparedQuestion> PrepareAsync(DoclyAskedQuestion asked, HttpContext? context = null, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var docs = Docs(context);
        var usual = docs.Options.AskAi;
        var sent = JsonSerializer.Serialize(new
        {
            question = asked.Question, locale = asked.Language, history = asked.History,
            context = asked.PageUrl is null && asked.PageMarkdown is null ? null : new { url = asked.PageUrl, markdown = asked.PageMarkdown },
        }, Json);
        return docs.Prepare(context, sent, asked.Rules ?? usual.Rules, asked.Instructions ?? usual.Instructions, asked.ContextCharacters ?? usual.ContextCharacters, stop);
    }

    private DoclyCorpus Docs(HttpContext? context)
    {
        if (_docs is null) throw new InvalidOperationException("There are no docs to search yet. Call app.MapDocly first.");
        if (_needsRequest && context is null) throw new InvalidOperationException("These docs have an API, so DoclySearch needs the current HttpContext to load its OpenAPI document.");
        return _docs;
    }
}

/// <summary>A reader's question, for <see cref="DoclySearch.PrepareAsync"/>.</summary>
/// <param name="Question">What the reader wrote.</param>
public sealed record DoclyAskedQuestion(string Question)
{
    /// <summary>The page they are on: its address, with or without the site.</summary>
    public string? PageUrl { get; init; }

    /// <summary>That page's text. It is used when the docs have no page at <see cref="PageUrl"/>.</summary>
    public string? PageMarkdown { get; init; }

    /// <summary>The language of that page, such as <c>fr</c>.</summary>
    public string? Language { get; init; }

    /// <summary>The conversation so far.</summary>
    public IReadOnlyList<DoclyMessage>? History { get; init; }

    /// <summary>For this question: your own rules instead of Docly's.</summary>
    public string? Rules { get; init; }

    /// <summary>For this question: more rules, after Docly's.</summary>
    public string? Instructions { get; init; }

    /// <summary>For this question: the most characters of the docs to send with it.</summary>
    public int? ContextCharacters { get; init; }
}

/// <summary>What to send a model for a question.</summary>
/// <param name="Error">Why it can't be asked, in words for the reader. The rest is then empty.</param>
/// <param name="Question">What the reader wrote.</param>
/// <param name="Language">The language the pages are in.</param>
/// <param name="System">What to tell the model first: how to answer, and the pages to answer from.</param>
/// <param name="Messages">The last few messages, ending with the question.</param>
/// <param name="Sources">The pages in <c>System</c>, the best first.</param>
public sealed record DoclyPreparedQuestion(string? Error, string Question, string Language, string System, IReadOnlyList<DoclyMessage> Messages, IReadOnlyList<DoclySource> Sources);

/// <summary>A page that matches.</summary>
/// <param name="Title">The page's title.</param>
/// <param name="Url">Its address.</param>
/// <param name="Language">Its language, such as <c>en</c>.</param>
/// <param name="Score">How well it matches. Only useful to compare results of the same search.</param>
/// <param name="Sections">The parts that match, in the page's order.</param>
public sealed record DoclySearchResult(string Title, string Url, string Language, double Score, IReadOnlyList<DoclySearchSection> Sections);

/// <summary>A part of a page, with its text as Markdown.</summary>
public sealed record DoclySearchSection(string Heading, string Url, string Text);
