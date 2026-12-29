using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>Answers to readers' questions from the docs: Docly finds the pages and writes the instructions, and your function asks the model.</summary>
public sealed class DoclyAskAiOptions
{
    /// <summary>Asks your model, and gives the answer in pieces as they come. Set it with <c>WithAskAi</c>.</summary>
    public Func<DoclyQuestion, CancellationToken, IAsyncEnumerable<string>>? Answer { get; set; }

    /// <summary>Your own rules for the assistant, after Docly's.</summary>
    public string? Instructions { get; set; }

    /// <summary>The most characters of your docs to send with a question. Default 24000, about 6000 tokens.</summary>
    public int ContextCharacters { get; set; } = 24_000;

    /// <summary>The name of a policy from <c>AddRateLimiter</c> that limits how often a reader can ask. It needs <c>app.UseRateLimiter()</c>.</summary>
    public string? RateLimitPolicy { get; set; }
}

/// <summary>A reader's question, ready to send to a model.</summary>
/// <param name="Question">What the reader wrote.</param>
/// <param name="Language">The language of the page they are on.</param>
/// <param name="System">What to tell the model first: how to answer, and the pages to answer from.</param>
/// <param name="Messages">The last few messages, ending with the question.</param>
/// <param name="Sources">The pages in <c>System</c>, the best first.</param>
/// <param name="HttpContext">The reader's request, for your services and who is signed in.</param>
public sealed record DoclyQuestion(string Question, string Language, string System, IReadOnlyList<DoclyMessage> Messages, IReadOnlyList<DoclySource> Sources, HttpContext HttpContext);

/// <summary>A message of the conversation.</summary>
/// <param name="Role"><c>user</c> or <c>assistant</c>.</param>
/// <param name="Content">Its text.</param>
public sealed record DoclyMessage(string Role, string Content);

/// <summary>A page of the docs.</summary>
public sealed record DoclySource(string Title, string Url);
