using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Docly.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Adds the API reference (and guides) to the endpoint route table.</summary>
public static class DoclyEndpointRouteBuilderExtensions
{
    private static readonly Assembly Asm = typeof(DoclyOptions).Assembly;
    private static readonly ConcurrentDictionary<string, (byte[] Body, string ETag)> AssetCache = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, string> Served = new(StringComparer.OrdinalIgnoreCase)
    {
        ["app.js"] = "text/javascript; charset=utf-8",
        ["core.js"] = "text/javascript; charset=utf-8",
        ["core-text.js"] = "text/javascript; charset=utf-8",
        ["start.js"] = "text/javascript; charset=utf-8",
        ["colours.js"] = "text/javascript; charset=utf-8",
        ["oauth2-redirect.js"] = "text/javascript; charset=utf-8",
        ["styles.css"] = "text/css; charset=utf-8",
        ["favicon.svg"] = "image/svg+xml",
    };

    /// <summary>
    /// Serves the API reference at <paramref name="pattern"/> (default <c>/docs</c>): one server-rendered page
    /// per section, guides, a changelog, Markdown for every page, <c>llms.txt</c>, <c>sitemap.xml</c> and <c>search.json</c>.
    /// Returns the route group so you can chain <c>.RequireAuthorization()</c>, <c>.RequireHost()</c> and so on.
    /// </summary>
    public static IEndpointConventionBuilder MapDocly(
        this IEndpointRouteBuilder endpoints,
        string pattern = "/docs",
        Action<DoclyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // A new one each time, with the settings that AddDocly reads.
        var options = endpoints.ServiceProvider.GetService<IOptionsFactory<DoclyOptions>>()?.Create(Options.DefaultName) ?? new DoclyOptions();
        configure?.Invoke(options);
        if (options.DocumentNames.Count == 0 && !options.GuidesOnly)
            throw new InvalidOperationException("DoclyOptions.DocumentNames must contain at least one document.");
        if (options.TryItPosition is not ("right" or "bottom"))
            throw new InvalidOperationException($"DoclyOptions.TryItPosition must be \"right\" or \"bottom\", not \"{options.TryItPosition}\".");
        if (!DoclyOptions.ThemePresets.Contains(options.ThemePreset))
            throw new InvalidOperationException($"DoclyOptions.ThemePreset \"{options.ThemePreset}\" is unknown. Use one of: {string.Join(", ", DoclyOptions.ThemePresets)}.");
        if (options.DocumentNames.Any(n => n.Contains('/')))
            throw new InvalidOperationException("DoclyOptions.DocumentNames can't contain \"/\".");
        if (options.FallThrough && !options.GuidesOnly && !(options.PrefixDefaultLocale && options.Locales.Count > 0))
            throw new InvalidOperationException("DoclyOptions.FallThrough needs GuidesOnly, or locales with PrefixDefaultLocale.");
        ValidateLocales(options);
        DoclyModel.Prepare(options.AskAi, endpoints.ServiceProvider);
        if (options.AskAi.Answer is not null && !string.IsNullOrEmpty(options.AskAiEndpoint))
            throw new InvalidOperationException("Use AskAi or AskAiEndpoint, not both.");
        DoclyAsk.Check(options.AskAi);
        if (new[] { options.SaveFeedback is not null, !string.IsNullOrEmpty(options.FeedbackFile), !string.IsNullOrEmpty(options.FeedbackEndpoint) }.Count(set => set) > 1)
            throw new InvalidOperationException("Use one of WithFeedback with a function, DoclyOptions.FeedbackFile and DoclyOptions.FeedbackEndpoint.");

        var environment = endpoints.ServiceProvider.GetService<IHostEnvironment>();
        var isDevelopment = (endpoints.ServiceProvider.GetService<IWebHostEnvironment>() ?? environment)?.IsDevelopment() == true; // as app.Environment says
        if (options.Auth.Values.Count > 0 && !isDevelopment)
        {
            options.Auth.Values.Clear();
            endpoints.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("Docly")
                .LogWarning("Auth:Values are for development, so readers don't get them here. Keep them in appsettings.Development.json.");
        }

        var contentRoot = environment?.ContentRootPath ?? AppContext.BaseDirectory;
        var logger = endpoints.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("Docly");
        DoclyFolders.Resolve(options, contentRoot, isDevelopment, logger);
        var content = new DoclyContent(options, contentRoot, isDevelopment);
        var basePath = "/" + pattern.Trim('/');
        var group = endpoints.MapGroup(basePath);
        group.ExcludeFromDescription();
        group.WithMetadata(new DoclyContent.Own());

        // A browser takes each file as the type it is sent as, never as a script it only looks like.
        group.AddEndpointFilter((context, next) =>
        {
            context.HttpContext.Response.Headers.XContentTypeOptions = "nosniff";
            return next(context);
        });

        if (!string.IsNullOrEmpty(options.CustomCss))
        {
            var css = Encoding.UTF8.GetBytes(options.CustomCss);
            var tag = $"\"{DoclyContent.Hash(options.CustomCss)}\"";
            group.MapGet("/_assets/site.css", (HttpContext ctx) => Sent(ctx, css, tag, "text/css; charset=utf-8", "public, max-age=3600"));
        }
        group.MapGet("/_assets/{file}", (HttpContext ctx, string file) => ServeAsset(ctx, file));

        group.MapGet("/oauth2-redirect", (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.Content(ReadText("oauth2-redirect.html")
                .Replace("{{ASSETS}}", ctx.Request.PathBase.Value + (basePath == "/" ? string.Empty : basePath) + "/_assets", StringComparison.Ordinal)
                .Replace("{{V_OAUTH}}", Version("oauth2-redirect.js"), StringComparison.Ordinal), "text/html; charset=utf-8");
        });

        group.MapGet("/_me", async (HttpContext ctx) =>
        {
            if (options.Personalize is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.Vary = "Cookie, Authorization";
            var data = await options.Personalize(ctx);
            return data is null ? Results.NoContent() : Results.Json(data, Json);
        });

        if (HasProxy(options)) group.MapPost("/_proxy/{document}", new DoclyProxy(options, content, isDevelopment).Handle);

        group.MapGet("/_spec/{file}", async (HttpContext ctx, string file) =>
        {
            if (options.GuidesOnly)
            {
                return file == GuidesOnlyDocument + ".json" ? Results.Text(EmptySpec(options), "application/json; charset=utf-8") : Results.NotFound();
            }
            if (options.SpecProvider is null || !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return Results.NotFound();
            var name = options.DocumentNames.FirstOrDefault(n => n.Equals(Uri.UnescapeDataString(file[..^5]), StringComparison.OrdinalIgnoreCase));
            if (name is null || await content.LoadSpec(ctx, name) is not { } text) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.Text(text, text.TrimStart().StartsWith('{') ? "application/json; charset=utf-8" : "application/yaml; charset=utf-8");
        });

        var corpus = new DoclyCorpus(options, CorpusSources);
        endpoints.ServiceProvider.GetService<DoclySearch>()?.Use(corpus, needsRequest: !options.GuidesOnly);
        var clock = endpoints.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
        if (options.AskAi.Answer is not null)
        {
            var asked = new DoclyAsk(options, corpus, logger, clock);
            var ask = group.MapPost("/_ask", (Delegate)((HttpContext ctx) => asked.Handle(ctx, allowed: false)));
            if (options.AskAi.RateLimitPolicy is { Length: > 0 } policy) ask.RequireRateLimiting(policy);
        }

        if (options.Mcp) group.MapPost("/mcp", (Delegate)new DoclyMcp(options, corpus, logger).Handle);

        if (KeepsFeedback(options)) group.MapPost("/_feedback", (Delegate)new DoclyFeedbackBox(options, contentRoot, GuidePages, logger, clock).Handle);

        // The addresses of the guides in a language. They only need the files.
        async Task<HashSet<string>> GuidePages(string? locale) => (await content.FromFiles("feedback:" + locale, () =>
        {
            var guides = content.LoadGuides().GetAwaiter().GetResult();
            return DoclyRenderer.Inspect(new { cfg = Config(options, "", "", DocumentsOf(options)[0]), specText = EmptySpec(options), guides, locale }).Files.Keys.ToHashSet(StringComparer.Ordinal);
        }))!;

        object Contents(string specText, List<DoclyContent.GuideFile>? guides, string? changelog) => new
        {
            cfg = Config(options, "", "", DocumentsOf(options)[0]), specText, guides, changelog, redirects = options.Redirects.Count > 0 ? options.Redirects : null,
        };
        var redirects = new DoclyRedirects(options, logger, to => FindPublicFile(to) is not null);
        // With an API, its document is needed too, so the first page checks them.
        if (options.GuidesOnly)
        {
            endpoints.ServiceProvider.GetService<IHostApplicationLifetime>()?.ApplicationStarted.Register(() =>
                redirects.Check(async () => Contents(EmptySpec(options), await content.LoadGuides(), await content.LoadChangelog())));
            // The first reader who asks doesn't have to wait for it.
            if (options.AskAi.Answer is not null || options.Corpus || options.Mcp)
            {
                endpoints.ServiceProvider.GetService<IHostApplicationLifetime>()?.ApplicationStarted.Register(() => _ = Task.Run(async () =>
                {
                    try { await corpus.Prepare(); }
                    catch (Exception e) { logger?.LogDebug(e, "Docly couldn't prepare the text for AI."); }
                }));
            }
        }
        group.MapGet("/", (Delegate)((HttpContext ctx) => Handle(ctx, "")));
        var page = (HttpContext ctx, string? rest) => Handle(ctx, rest ?? "");
        if (options.FallThrough)
        {
            var own = new DoclyAddresses(options, content, rest => FindPublicFile(rest) is not null,
                (guides, changelog) => DoclyRenderer.Inspect(Contents(EmptySpec(options), guides, changelog)));
            group.Map(RoutePatternFactory.Parse("/{**rest}", null, new { rest = own }), page).WithMetadata(new HttpMethodMetadata([HttpMethods.Get]));
        }
        else group.MapGet("/{**rest}", page);
        return group;

        string? FindPublicFile(string rest) => options.PublicPath is { Length: > 0 } && Path.HasExtension(rest) ? DoclyPublicFiles.Find(contentRoot, options.PublicPath, rest) : null;

        // The documents, guides and changelog, apart from the request they are for.
        async Task<DoclyCorpus.Sources> CorpusSources(HttpContext? ctx, string pathBase)
        {
            var first = DocumentsOf(options)[0];
            var texts = new List<(string Name, string Text)>();
            if (options.GuidesOnly) texts.Add((first, EmptySpec(options)));
            else foreach (var name in options.DocumentNames) if (await content.LoadSpec(ctx!, name) is { } text) texts.Add((name, text));
            var specText = texts.FirstOrDefault(t => t.Name == first).Text ?? EmptySpec(options);
            var specs = texts.Count > 1 ? texts.Select(t => new { name = t.Name, specText = t.Text }) : null;
            var (guides, changelog) = (await content.LoadGuides(), await content.LoadChangelog());
            var root = pathBase + (basePath == "/" ? string.Empty : basePath);
            var cfg = Config(options, root, pathBase, first);
            var version = DoclyContent.Hash(string.Join("|", [DoclyRenderer.Version, JsonSerializer.Serialize(new { cfg, options.CorpusFields, options.Strings, options.SiteUrl }, Json), .. texts.Select(t => DoclyContent.Hash(t.Text)), HashOf(guides), DoclyContent.Hash(changelog)]));
            var input = new
            {
                cfg, specText, specs, guides, changelog,
                strings = options.Strings.Count > 0 ? options.Strings : null, siteUrl = options.SiteUrl?.TrimEnd('/') ?? "", corpus = new { fields = options.CorpusFields, version },
            };
            return new(input, version);
        }

        async Task<IResult> CorpusFile(HttpContext ctx)
        {
            if (!options.Corpus) return Results.Text("Not found", "text/plain; charset=utf-8", Encoding.UTF8, StatusCodes.Status404NotFound);
            var (version, text) = await corpus.File(ctx);
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers.ETag = $"\"{version}\"";
            return ctx.Request.Headers.IfNoneMatch == ctx.Response.Headers.ETag ? Results.StatusCode(StatusCodes.Status304NotModified) : Results.Text(text, "application/json; charset=utf-8");
        }

        async Task<IResult> Handle(HttpContext ctx, string rest)
        {
            if (options.Mcp && rest == "mcp" && DoclyMcp.AsksForNews(ctx)) return DoclyMcp.NoNews(ctx);
            var pathBase = ctx.Request.PathBase.Value ?? string.Empty;
            var root = pathBase + (basePath == "/" ? string.Empty : basePath);
            var documents = DocumentsOf(options);
            var path = DoclyRenderer.ParsePath(Config(options, root, pathBase, documents[0]), rest);
            var strings = options.Strings.Count > 0 ? options.Strings : null;

            if (FindPublicFile(rest) is { } publicFile)
            {
                ctx.Response.Headers.CacheControl = "public, max-age=3600";
                return Results.File(publicFile, DoclyPublicFiles.ContentTypeOf(publicFile));
            }
            if (content.IsDocument(ctx)) return Results.Text("Not found", "text/plain; charset=utf-8", Encoding.UTF8, StatusCodes.Status404NotFound);
            // One file has every language.
            if (path.Format == "corpus.json") return await CorpusFile(ctx);
            // An address without its language leads to the same page in the reader's own, if there is such a page.
            string? toLocale = null;
            if (options.PrefixDefaultLocale && options.Locales.Count > 0 && path.Locale is null)
            {
                path = path with { Locale = PickedLocale(ctx, options) };
                toLocale = $"{root}/{path.Locale}{new PathString("/" + rest).ToUriComponent()}{ctx.Request.QueryString}";
            }
            var format = path.Format;
            var negotiated = format == "html" && PrefersMarkdown(ctx.Request.Headers.Accept.ToString());
            if (negotiated) format = "md";
            if (format == "html")
            {
                ctx.Response.Headers.Vary = "Accept";
                ctx.Response.Headers.Link = $"<{root}{(rest is "" or "/" ? "/index" : new PathString("/" + rest.TrimEnd('/')).ToUriComponent())}.md>; rel=\"alternate\"; type=\"text/markdown\"";
            }
            else if (negotiated) ctx.Response.Headers.Vary = "Accept";
            if (toLocale is not null) ctx.Response.Headers.Append("Vary", "Cookie");
            var doc = documents.FirstOrDefault(n => n.Equals(path.Document, StringComparison.OrdinalIgnoreCase)) ?? documents[0];
            var cfg = Config(options, root, pathBase, doc);

            string? specText = null;
            List<object>? specs = null;
            if (options.GuidesOnly)
            {
                specText = EmptySpec(options);
            }
            else if (options.ServerRendering || format != "html")
            {
                specText = await content.LoadSpec(ctx, doc);
                if (specText is not null && options.DocumentNames.Count > 1)
                {
                    specs = new List<object>();
                    foreach (var name in options.DocumentNames)
                    {
                        var text = name == doc ? specText : await content.LoadSpec(ctx, name);
                        if (text is not null) specs.Add(new { name, specText = text });
                    }
                }
            }
            var guides = await content.LoadGuides();
            var changelog = await content.LoadChangelog();
            if (specText is not null && doc == documents[0]) redirects.Check(() => Task.FromResult(Contents(specText, guides, changelog)));
            var origin = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            var siteUrl = options.SiteUrl?.TrimEnd('/') ?? origin;
            var input = new
            {
                cfg, specText, specs, guides, changelog, route = path.Route, locale = path.Locale, strings, origin, siteUrl,
                template = ReadText("index.html"),
                assets = new { @base = root + "/_assets", versions = Served.Keys.ToDictionary(k => k, Version) },
                customCss = options.CustomCss ?? string.Empty,
                analytics = options.Analytics switch
                {
                    string s => (object)s,
                    DoclyAnalytics a => a.Attributes.Concat(new[] { KeyValuePair.Create("src", a.Src) }).ToDictionary(p => p.Key, p => p.Value),
                    _ => null!
                },
                headScripts = options.HeadScripts ?? string.Empty,
                redirects = options.Redirects.Count > 0 ? options.Redirects : null,
                socialImage = options.SocialImage,
            };
            var key = string.Join("|", doc, path.Locale, path.Route, format, root, origin, siteUrl, DoclyContent.Hash(specText),
                DoclyContent.Hash(specs is null ? null : JsonSerializer.Serialize(specs, Json)),
                HashOf(guides), DoclyContent.Hash(changelog));
            ctx.Response.Headers.CacheControl = "no-cache";

            if (format != "html")
            {
                if (specText is null) return Results.Text("Couldn't load the OpenAPI document.", "text/plain; charset=utf-8", Encoding.UTF8, StatusCodes.Status503ServiceUnavailable);
                var text = (await content.Rendered(key, () => DoclyRenderer.RenderText(input, format), t => t.Status != StatusCodes.Status404NotFound))!;
                if (text.Location is not null) return Moved(ctx, text.Location, negotiated ? "" : ".md");
                if (toLocale is not null && text.Status == StatusCodes.Status200OK) return ToLocale(ctx, toLocale);
                return Results.Text(text.Body, text.Type, Encoding.UTF8, text.Status);
            }
            // A page that doesn't exist isn't kept: anyone can ask for any number of them.
            var document = (await content.Rendered(key, () => DoclyRenderer.RenderDocument(input), p => p.Status != StatusCodes.Status404NotFound))!;
            if (document.Location is not null) return Moved(ctx, document.Location);
            if (toLocale is not null && document.Status == StatusCodes.Status200OK) return ToLocale(ctx, toLocale);
            if (document.Status == StatusCodes.Status404NotFound) ctx.Response.Headers.Remove("Link");
            return Results.Text(document.Html, "text/html; charset=utf-8", Encoding.UTF8, specText is null ? StatusCodes.Status200OK : document.Status);
        }
    }

    private static string HashOf(List<DoclyContent.GuideFile>? guides) =>
        DoclyContent.Hash(guides is null ? null : string.Join("\n", guides.Select(g => g.Path + "\n" + g.Source)));

    /// <summary>A header can't have letters such as "é" in it.</summary>
    private static string Ascii(string url) => System.Text.RegularExpressions.Regex.Replace(url, "[^\\x00-\\x7f]+", m => Uri.EscapeDataString(m.Value));

    /// <summary>The language the reader picked in the menu, which keeps it in a cookie, or else the site's first.</summary>
    private static string PickedLocale(HttpContext ctx, DoclyOptions options) =>
        (options.Locales.FirstOrDefault(l => l.Code.Equals(ctx.Request.Cookies["docly-locale"], StringComparison.OrdinalIgnoreCase)) ?? options.Locales[0]).Code;

    private static IResult ToLocale(HttpContext ctx, string to)
    {
        ctx.Response.Headers.Remove("Link");
        return Results.Redirect(to);
    }

    /// <summary>To a page's new address, its query kept. Browsers ask again each time, so a redirect can be changed.</summary>
    private static IResult Moved(HttpContext ctx, string to, string extension = "")
    {
        ctx.Response.Headers.Remove("Link");
        var at = to.IndexOf('#');
        var (path, hash) = at < 0 ? (to, "") : (to[..at], to[at..]);
        var elsewhere = System.Text.RegularExpressions.Regex.IsMatch(path, "^([a-z][a-z0-9+.-]*:|//)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!elsewhere && !path.Contains('?')) path = extension.Length > 0 ? path.TrimEnd('/') + extension : path;
        var query = ctx.Request.QueryString.Value ?? "";
        if (query.Length > 1 && path.Contains('?')) query = "&" + query[1..];
        ctx.Response.Headers.Location = Ascii(path + query + hash);
        return Results.StatusCode(StatusCodes.Status301MovedPermanently);
    }

    internal static bool PrefersMarkdown(string? accept)
    {
        double md = 0, html = 0;
        foreach (var part in (accept ?? string.Empty).ToLowerInvariant().Split(','))
        {
            var bits = part.Trim().Split(';');
            var q = 1.0;
            foreach (var p in bits.Skip(1))
            {
                var t = p.Trim();
                if (t.StartsWith("q=")) q = double.TryParse(t[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
            }
            if (bits[0] is "text/markdown" or "text/x-markdown") md = Math.Max(md, q);
            else if (bits[0] == "text/html") html = Math.Max(html, q);
        }
        return md > 0 && md >= html;
    }

    private static bool KeepsFeedback(DoclyOptions options) => options.SaveFeedback is not null || !string.IsNullOrEmpty(options.FeedbackFile);

    private static bool HasProxy(DoclyOptions options) => options is { TryItProxy: true, EnableTryIt: true, GuidesOnly: false };

    private static object Config(DoclyOptions options, string root, string pathBase, string documentName) => new
    {
        title = options.Title,
        accentColor = options.AccentColor,
        theme = options.Theme,
        themePreset = options.ThemePreset,
        headerLinks = options.HeaderLinks.Select(l => new { text = TextOf(options, l.Text, l.Translations), url = l.Url, primary = l.Primary, icon = l.Icon }),
        helpLinks = options.HelpLinks.Select(l => new { text = TextOf(options, l.Text, l.Translations), url = l.Url }),
        footerText = string.IsNullOrWhiteSpace(options.FooterText) ? null : options.FooterText,
        signInUrl = options.SignInUrl is null ? null : Local(pathBase, options.SignInUrl),
        signUpUrl = options.SignUpUrl is null ? null : Local(pathBase, options.SignUpUrl),
        locales = options.Locales.Count == 0 ? null : options.Locales.Select(l => new { code = l.Code, name = l.Name }),
        versionLabel = string.IsNullOrWhiteSpace(options.VersionLabel) ? null : options.VersionLabel,
        logoUrl = options.LogoUrl,
        faviconUrl = options.FaviconUrl,
        languages = options.Languages,
        enableTryIt = options.EnableTryIt,
        tryItPosition = options.TryItPosition,
        askAi = options.AskAi.Answer is null && string.IsNullOrEmpty(options.AskAiEndpoint) && !options.AskAiOwnModel ? null
            : new { endpoint = options.AskAi.Answer is not null ? root + "/_ask" : string.IsNullOrEmpty(options.AskAiEndpoint) ? null : Local(pathBase, options.AskAiEndpoint), ownModel = options.AskAiOwnModel },
        openInAi = options.OpenInAi,
        feedback = KeepsFeedback(options) ? new { endpoint = root + "/_feedback" } : string.IsNullOrEmpty(options.FeedbackEndpoint) ? null : new { endpoint = Local(pathBase, options.FeedbackEndpoint) },
        guidesRoute = options.GuidesRoute.Trim('/'),
        guidesMoved = options.GuidesMoved,
        guideVersions = options.GuideVersions.Count > 0 ? options.GuideVersions : null,
        prefixDefaultLocale = options.PrefixDefaultLocale,
        allowHtml = options.AllowHtml,
        tocPlacement = options.TocPlacement == "sidebar" ? "sidebar" : "aside",
        pageLinks = options.PageLinks,
        responseObjects = options.ResponseObjects == "inline" ? "inline" : "link",
        responses = options.Responses == "returns" ? "returns" : "list",
        mermaidUrl = options.MermaidUrl,
        editUrl = options.EditUrl,
        apiReferenceUrl = options.ApiReferenceUrl,
        llmsInstructions = options.LlmsInstructions,
        contentSignal = options.ContentSignal,
        mcp = options.Mcp ? root + "/mcp" : null,
        personalize = options.Personalize is not null ? new { endpoint = root + "/_me" }
            : string.IsNullOrEmpty(options.PersonalizeEndpoint) ? null : new { endpoint = Local(pathBase, options.PersonalizeEndpoint) },
        oauth = new
        {
            clientId = options.OAuth.ClientId,
            scopes = options.OAuth.Scopes,
            usePkce = options.OAuth.UsePkce,
            additionalQueryParameters = options.OAuth.AdditionalQueryParameters,
        },
        auth = options.Auth is { Preferred: null, Remember: false, Values.Count: 0 } ? null
            : new { preferred = options.Auth.Preferred, remember = options.Auth.Remember, values = options.Auth.Values },
        proxy = HasProxy(options) ? root + "/_proxy" : null,
        serverUrl = options.ServerUrl,
        splitPages = options.SplitPages,
        docsRoot = root,
        currentDocument = documentName,
        documents = DocumentsOf(options).Select(name => new
        {
            name,
            specUrl = options.SpecProvider is not null || options.GuidesOnly ? $"{root}/_spec/{Uri.EscapeDataString(name)}.json" : pathBase + options.OpenApiRoutePattern.Replace("{documentName}", name),
        }),
    };

    /// <summary>A link's text, or one for each language when it has translations. The text itself is the first language's.</summary>
    private static object TextOf(DoclyOptions options, string text, Dictionary<string, string> translations)
    {
        if (translations.Count == 0 || options.Locales.Count == 0) return text;
        var all = options.Locales.ToDictionary(l => l.Code, _ => text);
        foreach (var (code, translation) in translations)
            if (options.Locales.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) is { } locale) all[locale.Code] = translation;
        return all;
    }

    private static string Local(string pathBase, string url) => url.StartsWith('/') ? pathBase + url : url;

    private const string GuidesOnlyDocument = "docs";
    private static IReadOnlyList<string> DocumentsOf(DoclyOptions options) => options.GuidesOnly ? [GuidesOnlyDocument] : [.. options.DocumentNames];
    private static string EmptySpec(DoclyOptions options) =>
        JsonSerializer.Serialize(new { openapi = "3.1.0", info = new { title = options.Title, version = "" }, paths = new { } });

    private static readonly string[] ReservedSegments = { "guides", "changelog", "schemas", "specs", "_assets", "_spec", "_me", "_ask", "_feedback", "_proxy", "oauth2-redirect" };
    private static void ValidateLocales(DoclyOptions options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in options.Locales)
        {
            if (string.IsNullOrEmpty(l.Code) || !System.Text.RegularExpressions.Regex.IsMatch(l.Code, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$"))
                throw new InvalidOperationException($"DoclyOptions.Locales: \"{l.Code}\" isn't valid. Use a language tag like \"fr\" or \"pt-BR\".");
            if (!seen.Add(l.Code))
                throw new InvalidOperationException($"DoclyOptions.Locales: \"{l.Code}\" is listed twice.");
            if (options.DocumentNames.Contains(l.Code, StringComparer.OrdinalIgnoreCase) || ReservedSegments.Contains(l.Code, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"DoclyOptions.Locales: \"{l.Code}\" clashes with a document name or a reserved path.");
        }
    }

    private static IResult ServeAsset(HttpContext ctx, string file)
    {
        if (!Served.TryGetValue(file, out var contentType)) return Results.NotFound();
        var entry = LoadAsset(file);
        if (entry.Body.Length == 0) return Results.NotFound();
        return Sent(ctx, entry.Body, entry.ETag, contentType,
            ctx.Request.Query["v"] == entry.ETag.Trim('"') ? "public, max-age=31536000, immutable" : "public, max-age=3600");
    }

    private static IResult Sent(HttpContext ctx, byte[] body, string tag, string contentType, string cacheControl)
    {
        if (ctx.Request.Headers.IfNoneMatch == tag) return Results.StatusCode(StatusCodes.Status304NotModified);
        ctx.Response.Headers.ETag = tag;
        ctx.Response.Headers.CacheControl = cacheControl;
        return Results.Bytes(body, contentType);
    }

    private static (byte[] Body, string ETag) LoadAsset(string file) => AssetCache.GetOrAdd(file, f =>
    {
        using var stream = Asm.GetManifestResourceStream("Docly.Assets." + f);
        if (stream is null) return (Array.Empty<byte>(), string.Empty);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        return (bytes, "\"" + Convert.ToHexString(SHA256.HashData(bytes))[..16] + "\"");
    });

    private static string Version(string file) => LoadAsset(file).ETag.Trim('"');

    private static string ReadText(string file)
    {
        using var stream = Asm.GetManifestResourceStream("Docly.Assets." + file)
            ?? throw new InvalidOperationException($"Embedded asset '{file}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
