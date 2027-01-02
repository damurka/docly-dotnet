using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Jint;

namespace Docly.AspNetCore;

/// <summary>
/// Runs the shared renderer (<c>assets/core-text.js</c> and <c>assets/core-server.js</c>, embedded in this assembly) on Jint.
/// The npm package runs the same code, and browsers a part of it, so every host produces identical HTML and Markdown.
/// Engines aren't thread-safe; a small pool keeps one per concurrent render.
/// </summary>
internal static class DoclyRenderer
{
    private static readonly ConcurrentBag<Engine> Pool = new();
    private static readonly Lazy<string> Source = new(() => Read("core-text.js") + "\n" + Read("core-server.js"));

    /// <summary>Changes when what it makes can.</summary>
    public static string Version => LazyVersion.Value;

    private static readonly Lazy<string> LazyVersion = new(() => DoclyContent.Hash(Source.Value));

    internal sealed record Document(int Status, string Html, string Title, string? Location = null);
    internal sealed record Text(int Status, string Type, string Body, string? Location = null);
    internal sealed record PathInfo(string? Locale, string? Document, string Route, string Format);

    /// <summary>The file behind each guide's address, the redirects as [old address, new one], and those to a page that doesn't exist.</summary>
    internal sealed record Site(Dictionary<string, string> Files, List<string[]> Redirects, List<string[]> Lost);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Document RenderDocument(object input) =>
        JsonSerializer.Deserialize<Document>(Call("renderDocument", JsonSerializer.Serialize(input, Json)), Json)!;

    public static Text RenderText(object input, string format) =>
        JsonSerializer.Deserialize<Text>(Call("renderText", JsonSerializer.Serialize(input, Json), format), Json)!;

    public static PathInfo ParsePath(object config, string rest) =>
        JsonSerializer.Deserialize<PathInfo>(Call("parsePath", JsonSerializer.Serialize(config, Json), rest), Json)!;

    public static Site Inspect(object input) =>
        JsonSerializer.Deserialize<Site>(Call("inspect", JsonSerializer.Serialize(input, Json)), Json)!;

    /// <summary>Where <c>DoclyProxy</c> may send requests: read from a document, as JSON for <see cref="ProxyAddresses"/>.</summary>
    public static string ProxyRules(object input) => Call("proxyRules", JsonSerializer.Serialize(input, Json));

    /// <summary>What to answer an AI tool, or that the pages are needed for it.</summary>
    public static DoclyMcp.Answer AnswerMcp(string message, string context) => ReadMcp(Call("answerMcp", message, context));

    internal static DoclyMcp.Answer ReadMcp(string answer) => JsonSerializer.Deserialize<DoclyMcp.Answer>(answer, Json)!;

    public static string ProxyAddresses(string rules, string asked) => Call("proxyAddresses", rules, asked);

    private static string Call(string function, params string[] args)
    {
        if (!Pool.TryTake(out var engine)) engine = Create();
        try
        {
            return Call(engine, function, args);
        }
        finally
        {
            Pool.Add(engine);
        }
    }

    internal static string Call(Engine engine, string function, params string[] args) =>
        engine.Invoke(engine.Evaluate($"DoclyCore.json.{function}"), args.Select(a => (object)a).ToArray()).AsString();

    internal static Engine Create()
    {
        var engine = new Engine(o => o.LimitRecursion(4000));
        engine.Execute(Source.Value);
        return engine;
    }

    private static string Read(string file)
    {
        using var stream = typeof(DoclyRenderer).Assembly.GetManifestResourceStream("Docly.Assets." + file)
            ?? throw new InvalidOperationException($"Embedded asset '{file}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
