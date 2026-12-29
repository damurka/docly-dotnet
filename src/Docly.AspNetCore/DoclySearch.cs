using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>
/// Searches the docs from your own code, such as an assistant's. <c>AddDocly</c> registers it; ask for it where you need it.
/// </summary>
public sealed class DoclySearch
{
    private DoclyCorpus? _docs;
    private bool _needsRequest;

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
        if (_docs is null) throw new InvalidOperationException("There are no docs to search yet. Call app.MapDocly first.");
        if (_needsRequest && context is null) throw new InvalidOperationException("These docs have an API, so SearchAsync needs the current HttpContext to load its OpenAPI document.");
        return _docs.Search(context, question, language, budget);
    }
}

/// <summary>A page that matches.</summary>
/// <param name="Title">The page's title.</param>
/// <param name="Url">Its address.</param>
/// <param name="Language">Its language, such as <c>en</c>.</param>
/// <param name="Score">How well it matches. Only useful to compare results of the same search.</param>
/// <param name="Sections">The parts that match, in the page's order.</param>
public sealed record DoclySearchResult(string Title, string Url, string Language, double Score, IReadOnlyList<DoclySearchSection> Sections);

/// <summary>A part of a page, with its text as Markdown.</summary>
public sealed record DoclySearchSection(string Heading, string Url, string Text);
