using Docly.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Answers readers' questions about docs that another app serves.</summary>
public static class DoclyAskEndpointExtensions
{
    /// <summary>
    /// Answers readers' questions at <paramref name="pattern"/> about docs that another app serves, with the <c>IChatClient</c> this app has
    /// registered. Set <c>AskAiEndpoint</c> in those docs to this address.
    /// </summary>
    /// <param name="endpoints">The app.</param>
    /// <param name="pattern">Where to answer, such as <c>/docs/ask</c>.</param>
    /// <param name="corpusUrl">The full address of the docs' <c>ai/corpus.json</c>. Those docs need <c>Corpus</c>.</param>
    /// <param name="configure">Settings for the answers.</param>
    public static IEndpointConventionBuilder MapDoclyAsk(this IEndpointRouteBuilder endpoints, string pattern, string corpusUrl, Action<DoclyAskAiOptions>? configure = null) =>
        Map(endpoints, pattern, corpusUrl, options => configure?.Invoke(options.AskAi));

    /// <summary>The same with your own <paramref name="answer"/>, which gives the answer in pieces as your AI writes them.</summary>
    public static IEndpointConventionBuilder MapDoclyAsk(this IEndpointRouteBuilder endpoints, string pattern, string corpusUrl, Func<DoclyQuestion, CancellationToken, IAsyncEnumerable<string>> answer, Action<DoclyAskAiOptions>? configure = null) =>
        Map(endpoints, pattern, corpusUrl, options => options.WithAskAi(answer, configure));

    /// <summary>The same with your own <paramref name="answer"/>, which gives the whole answer at once.</summary>
    public static IEndpointConventionBuilder MapDoclyAsk(this IEndpointRouteBuilder endpoints, string pattern, string corpusUrl, Func<DoclyQuestion, CancellationToken, Task<string>> answer, Action<DoclyAskAiOptions>? configure = null) =>
        Map(endpoints, pattern, corpusUrl, options => options.WithAskAi(answer, configure));

    private static IEndpointConventionBuilder Map(IEndpointRouteBuilder endpoints, string pattern, string corpusUrl, Action<DoclyOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var services = endpoints.ServiceProvider;
        var options = services.GetService<IOptionsFactory<DoclyOptions>>()?.Create(Options.DefaultName) ?? new DoclyOptions();
        var ai = options.AskAi;
        configure(options);
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("Docly");
        DoclyModel.Prepare(ai, services, on: true);
        if (ai.Answer is null) return endpoints.MapPost(pattern, () => DoclySent.Refused(503, "The assistant isn't available right now.")).ExcludeFromDescription();
        DoclyAsk.Check(ai);

        var url = DoclyRemoteCorpus.Address(corpusUrl);
        var origins = ai.Origins.Append(corpusUrl).Select(o => Uri.TryCreate(o, UriKind.Absolute, out var at)
            ? at.GetLeftPart(UriPartial.Authority)
            : throw new InvalidOperationException($"AskAi:Origins must be full addresses, such as \"https://acme.dev\", not \"{o}\".")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var docs = new DoclyRemoteCorpus(url, new DoclySearchOptions { Title = options.Own.Title }, DoclyClients.Of(services), logger);
        var ask = new DoclyAsk(options, docs.Corpus, logger, services.GetService<TimeProvider>() ?? TimeProvider.System);

        var route = endpoints.MapMethods(pattern, [HttpMethods.Post, HttpMethods.Options], (Delegate)Handle).ExcludeFromDescription();
        if (ai.RateLimitPolicy is { Length: > 0 } policy) route.RequireRateLimiting(policy);
        return route;

        async Task<IResult> Handle(HttpContext ctx)
        {
            var origin = ctx.Request.Headers.Origin.ToString();
            var allowed = origins.Contains(origin);
            ctx.Response.Headers.Vary = "Origin";
            if (allowed) ctx.Response.Headers.AccessControlAllowOrigin = origin;
            if (!HttpMethods.IsOptions(ctx.Request.Method)) return await ask.Handle(ctx, allowed);
            // A browser asks first whether a page of another site may send a question.
            if (allowed)
            {
                ctx.Response.Headers.AccessControlAllowMethods = "POST";
                ctx.Response.Headers.AccessControlAllowHeaders = "content-type";
                ctx.Response.Headers.AccessControlMaxAge = "3600";
            }
            return Results.NoContent();
        }
    }
}
