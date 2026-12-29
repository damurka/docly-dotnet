using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>How <see cref="DoclySearch"/> prepares questions about docs that another app serves.</summary>
public sealed class DoclySearchOptions
{
    /// <summary>The site's name, as Docly's rules use it. By default, the title of the docs.</summary>
    public string? Title { get; set; }

    /// <summary>Your own rules for the assistant, after Docly's.</summary>
    public string? Instructions { get; set; }

    /// <summary>Your own rules instead of Docly's. Say here that it must answer from the pages only. Docly still adds the pages.</summary>
    public string? Rules { get; set; }

    /// <summary>The most characters of the docs to send with a question. Default 24000, about 6000 tokens.</summary>
    public int ContextCharacters { get; set; } = 24_000;

    /// <summary>How long a copy of the docs is used before asking if it has changed. Default one minute.</summary>
    public TimeSpan KeepFor { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>The app's own clients, or simple ones when it has none.</summary>
internal sealed class DoclyClients : IHttpClientFactory
{
    private static readonly SocketsHttpHandler Handler = new() { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };

    public static IHttpClientFactory Of(IServiceProvider services) => (IHttpClientFactory?)services.GetService(typeof(IHttpClientFactory)) ?? new DoclyClients();

    public HttpClient CreateClient(string name) => new(Handler, disposeHandler: false);
}

/// <summary>The text of docs in another app, from its <c>ai/corpus.json</c>. The last copy is used while that app can't be reached.</summary>
internal sealed class DoclyRemoteCorpus
{
    public const string Client = "Docly";
    private const int Most = 64 * 1024 * 1024;

    private readonly Uri _url;
    private readonly DoclySearchOptions _settings;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger? _logger;
    private readonly object _lock = new();
    private Task<DoclyCorpus.Sources>? _asking;
    private DoclyCorpus.Sources? _kept;
    private EntityTagHeaderValue? _etag;
    private long _checked;

    public DoclyRemoteCorpus(Uri url, DoclySearchOptions settings, IHttpClientFactory clients, ILogger? logger)
    {
        (_url, _settings, _clients, _logger) = (url, settings, clients, logger);
        var options = new DoclyOptions { GuidesOnly = true };
        (options.AskAi.Rules, options.AskAi.Instructions, options.AskAi.ContextCharacters) = (settings.Rules, settings.Instructions, settings.ContextCharacters);
        // One, as an old copy is of no use.
        Corpus = new DoclyCorpus(options, (_, _) => Get(), most: 1) { Title = settings.Title };
    }

    public DoclyCorpus Corpus { get; }

    public static Uri Address(string corpusUrl) => Uri.TryCreate(corpusUrl, UriKind.Absolute, out var url) && url.Scheme is ("http" or "https")
        ? url
        : throw new ArgumentException($"\"{corpusUrl}\" isn't the full address of a corpus. Write it like \"https://docs.acme.dev/ai/corpus.json\".", nameof(corpusUrl));

    private bool IsNew => _kept is not null && TimeProvider.System.GetElapsedTime(_checked) < _settings.KeepFor;

    private Task<DoclyCorpus.Sources> Get()
    {
        lock (_lock)
        {
            if (_asking is { IsCompleted: false }) return _asking; // many questions at the same time need only one request
            return IsNew ? Task.FromResult(_kept!) : _asking = Ask();
        }
    }

    private async Task<DoclyCorpus.Sources> Ask()
    {
        await Task.Yield(); // so that nobody holds the lock for longer than it takes to start
        try
        {
            using var client = _clients.CreateClient(Client);
            // With a copy to use, nobody should wait long for a new one.
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(_kept is null ? 60 : 5));
            using var request = new HttpRequestMessage(HttpMethod.Get, _url);
            request.Headers.Accept.ParseAdd("application/json");
            if (_kept is not null && _etag is not null) request.Headers.IfNoneMatch.Add(_etag);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
            if (response.StatusCode != HttpStatusCode.NotModified || _kept is null)
            {
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"The answer was {(int)response.StatusCode}.{(response.StatusCode == HttpStatusCode.NotFound ? " Is Corpus turned on there?" : "")}", null, response.StatusCode);
                await response.Content.LoadIntoBufferAsync(Most);
                var text = Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(stop.Token)).TrimStart('\uFEFF');
                // Something else, such as a sign-in page, mustn't take the place of a good copy.
                using (var json = System.Text.Json.JsonDocument.Parse(text))
                    if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !json.RootElement.TryGetProperty("pages", out var pages) || pages.ValueKind != System.Text.Json.JsonValueKind.Array)
                        throw new InvalidDataException("It isn't a file with a site's text (ai/corpus.json).");
                _kept = new(text, DoclyContent.Hash(text));
                _etag = response.Headers.ETag;
            }
        }
        catch (Exception e) when (_kept is not null)
        {
            _logger?.LogWarning(e, "Docly couldn't get the docs' text from {Url}, so the last copy is used.", _url);
        }
        _checked = TimeProvider.System.GetTimestamp();
        return _kept!;
    }
}
