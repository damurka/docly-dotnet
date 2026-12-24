using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Jint;

namespace Docly.AspNetCore;

/// <summary>
/// Runs the shared renderer (<c>assets/core-text.js</c> and <c>assets/core.js</c>, embedded in this assembly) on Jint.
/// The browser and the npm package run the same files, so every host produces identical HTML and Markdown.
/// Engines aren't thread-safe; a small pool keeps one per concurrent render.
/// </summary>
internal static class DoclyRenderer
{
    private static readonly ConcurrentBag<Engine> Pool = new();
    private static readonly Lazy<string> Source = new(() => Read("core-text.js") + "\n" + Read("core.js"));

    internal sealed record Document(int Status, string Html, string Title, string? Location = null);
    internal sealed record Text(int Status, string Type, string Body, string? Location = null);
    internal sealed record PathInfo(string? Locale, string? Document, string Route, string Format);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Document RenderDocument(object input) =>
        JsonSerializer.Deserialize<Document>(Call("renderDocument", JsonSerializer.Serialize(input, Json)), Json)!;

    public static Text RenderText(object input, string format) =>
        JsonSerializer.Deserialize<Text>(Call("renderText", JsonSerializer.Serialize(input, Json), format), Json)!;

    public static PathInfo ParsePath(object config, string rest) =>
        JsonSerializer.Deserialize<PathInfo>(Call("parsePath", JsonSerializer.Serialize(config, Json), rest), Json)!;

    private static string Call(string function, params string[] args)
    {
        if (!Pool.TryTake(out var engine)) engine = Create();
        try
        {
            var fn = engine.Evaluate($"DoclyCore.json.{function}");
            return engine.Invoke(fn, args.Select(a => (object)a).ToArray()).AsString();
        }
        finally
        {
            Pool.Add(engine);
        }
    }

    private static Engine Create()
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
