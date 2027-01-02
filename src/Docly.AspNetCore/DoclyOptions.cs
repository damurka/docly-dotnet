using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;

namespace Docly.AspNetCore;

/// <summary>Configures the API reference page served by <c>MapDocly</c>.</summary>
public sealed class DoclyOptions
{
    /// <summary>What the site set itself, of the settings with a default that depends on others.</summary>
    internal sealed record OwnSettings(string? Title, string? GuidesRoute, TimeSpan? CacheDuration);
    internal OwnSettings Own
    {
        get => new(_title, _guidesRoute, _cacheDuration);
        set => (_title, _guidesRoute, _cacheDuration) = value;
    }

    private string? _title;
    /// <summary>Page and sidebar title. Default <c>API Reference</c>, or <c>Documentation</c> with <see cref="GuidesOnly"/>.</summary>
    public string Title { get => _title ?? (GuidesOnly ? "Documentation" : "API Reference"); set => _title = value; }

    /// <summary>
    /// Route of the OpenAPI JSON. <c>{documentName}</c> is replaced with each document name.
    /// Default matches .NET 9 <c>MapOpenApi()</c>. For Swashbuckle use <c>/swagger/{documentName}/swagger.json</c>.
    /// </summary>
    public string OpenApiRoutePattern { get; set; } = "/openapi/{documentName}.json";

    /// <summary>OpenAPI document names. The first is shown by default; more than one shows a version picker.</summary>
    public IList<string> DocumentNames { get; } = new List<string> { "v1" };

    /// <summary>The built-in color presets accepted by <see cref="ThemePreset"/>.</summary>
    public static IReadOnlyList<string> ThemePresets { get; } =
        new[] { "default", "purple", "ocean", "forest", "solarized", "sunset", "mono" };

    /// <summary>
    /// Color preset, each with a light and a dark variant: <c>default</c>, <c>purple</c>, <c>ocean</c>,
    /// <c>forest</c>, <c>solarized</c>, <c>sunset</c> or <c>mono</c>. <see cref="AccentColor"/> and
    /// <see cref="CustomCss"/> still override it.
    /// </summary>
    public string ThemePreset { get; set; } = "default";

    /// <summary>Accent color used for links, active items and buttons (any CSS color). Defaults to the preset's accent.</summary>
    public string? AccentColor { get; set; }

    /// <summary>Starting light/dark mode: <c>light</c>, <c>dark</c> or <c>system</c>.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Text beside the site's name, such as your product's version.</summary>
    public string? VersionLabel { get; set; }

    /// <summary>Links shown as buttons on the right of the header, before the built-in controls.</summary>
    public IList<DoclyHeaderLink> HeaderLinks { get; } = new List<DoclyHeaderLink>();

    /// <summary>Links in the "Help" menu on the right of the guides' tab row, such as support or status pages.</summary>
    public IList<DoclyLink> HelpLinks { get; } = new List<DoclyLink>();

    /// <summary>A line at the bottom of each page, as Markdown, such as a copyright notice. A link to a guide is its file: <c>about/terms.md</c>.</summary>
    public string? FooterText { get; set; }

    /// <summary>"Sign in" link on the right of the header. Hidden once <see cref="Personalize"/> returns a user. A path starts
    /// from your app: its <c>PathBase</c> is added to it.</summary>
    public string? SignInUrl { get; set; }

    /// <summary>"Create account" link next to <see cref="SignInUrl"/>.</summary>
    public string? SignUpUrl { get; set; }

    /// <summary>
    /// Languages the docs are available in; the first is the default. Others are served under <c>{docs}/{code}</c>
    /// with the interface translated (French, German, Spanish, Portuguese and Japanese are built in) and
    /// guides read from <c>{GuidesPath}/{code}/</c>, falling back to the default language's page.
    /// A picker at the bottom of the sidebar switches between them.
    /// </summary>
    public IList<DoclyLocale> Locales { get; } = new List<DoclyLocale>();

    /// <summary>Interface text overrides by locale code and key, e.g. <c>["fr"] = { ["onThisPage"] = "Sur cette page" }</c>.
    /// Keys are listed in <c>ui/core-text.js</c>; this also adds languages that aren't built in.</summary>
    public IDictionary<string, IDictionary<string, string>> Strings { get; } = new Dictionary<string, IDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional logo image URL shown in the top bar.</summary>
    public string? LogoUrl { get; set; }

    /// <summary>The browser tab's icon. Without it, <see cref="LogoUrl"/> is used.</summary>
    public string? FaviconUrl { get; set; }

    /// <summary>Generated code sample languages, in order: curl, csharp, javascript, python, go, java, php, ruby, kotlin, swift, rust,
    /// powershell (all by default).
    /// Hand-written samples in the spec (<c>x-codeSamples</c>) add their own languages and SDK variants.</summary>
    public IList<string> Languages { get; } = new List<string> { "curl", "csharp", "javascript", "python", "go", "java", "php", "ruby", "kotlin", "swift", "rust", "powershell" };

    /// <summary>Show the try-it console. Turn off for read-only docs.</summary>
    public bool EnableTryIt { get; set; } = true;

    /// <summary>
    /// Where the try-it console lives: <c>right</c> (a drawer over the page) or <c>bottom</c>
    /// (the Workbench: a resizable panel docked under the page with an API Explorer and an
    /// Inspector that logs every request sent from the docs).
    /// </summary>
    public string TryItPosition { get; set; } = "right";

    /// <summary>
    /// Turns on "Ask AI": an endpoint (site-relative or absolute) that answers questions about the API.
    /// The page POSTs JSON <c>{ question, context: { label, markdown } | null, history: [{ role, content }], api: { title, document } }</c>
    /// and accepts either JSON <c>{ "answer": "…" }</c> or streamed <c>text/plain</c>, rendered as Markdown.
    /// Protect and rate-limit the endpoint yourself; it's called from the browser.
    /// </summary>
    public string? AskAiEndpoint { get; set; }

    /// <summary>Answer readers' questions from these docs, with your own function that asks a model. Turn it on with <c>WithAskAi</c>.
    /// Use this or <see cref="AskAiEndpoint"/>, not both.</summary>
    public DoclyAskAiOptions AskAi { get; } = new();

    /// <summary>Let readers answer Ask AI questions with their own model (Anthropic, OpenAI or an OpenAI-compatible API). They
    /// enter the provider, model and key in the panel; the key stays in their browser and goes only to that provider. Shows Ask AI
    /// even without <see cref="AskAiEndpoint"/>.</summary>
    public bool AskAiOwnModel { get; set; }

    /// <summary>"Open in ChatGPT" and "Open in Claude" on each guide page, which open the chat with the page's Markdown.</summary>
    public bool OpenInAi { get; set; }

    /// <summary>
    /// Shows "Was this page helpful?" at the bottom of guide pages. The browser POSTs JSON
    /// <c>{ page, url, helpful, locale }</c> to this endpoint (site-relative or absolute); store it however you like.
    /// </summary>
    public string? FeedbackEndpoint { get; set; }

    /// <summary>Receive those answers here, and give each to your function. Turn it on with <c>WithFeedback</c>.
    /// Use one of this, <see cref="FeedbackFile"/> and <see cref="FeedbackEndpoint"/>.</summary>
    public Func<DoclyFeedback, CancellationToken, Task>? SaveFeedback { get; set; }

    /// <summary>Receive those answers here, and add each to this file as a line of JSON. The path is relative to the app's content
    /// root. For an app on one server.</summary>
    public string? FeedbackFile { get; set; }

    private string? _guidesRoute;
    /// <summary>Where guides appear in URLs: <c>guides</c> (the default, <c>{docs}/guides/…</c>), or <c>""</c> to put them at the
    /// root (<c>{docs}/getting-started/…</c>, with the root <c>index.md</c> as the home page), the default with <see cref="GuidesOnly"/>.</summary>
    public string GuidesRoute { get => _guidesRoute ?? (GuidesOnly ? "" : "guides"); set => _guidesRoute = value; }
    internal bool GuidesRouteIsSet => _guidesRoute is not null;
    /// <summary>The guides were below <c>/guides</c> in earlier versions, so those addresses lead to the new ones.</summary>
    internal bool GuidesMoved { get; set; }

    /// <summary>Give the default locale its prefix too (<c>/en/…</c> as well as <c>/fr/…</c>); a page's address without one redirects to
    /// the default locale. Guides may then keep the default locale's pages in their own folder (<c>en/</c>).</summary>
    public bool PrefixDefaultLocale { get; set; }

    /// <summary>Leave addresses that aren't the docs' to the rest of the app, such as its fallback page and <c>wwwroot</c>. For docs at
    /// <c>/</c> that share it with an app. Needs <see cref="GuidesOnly"/> or <see cref="PrefixDefaultLocale"/>. Default off: the docs
    /// answer them with their "not found" page.</summary>
    public bool FallThrough { get; set; }

    /// <summary>Let guides include raw HTML blocks (a block that starts with a tag). Only for guides you trust.</summary>
    public bool AllowHtml { get; set; }

    /// <summary>Where a guide page lists its sections: <c>"aside"</c> (an "On this page" column on the right, the default) or
    /// <c>"sidebar"</c> (its main sections, the ## headings, also under the page's own entry in the left sidebar).</summary>
    public string TocPlacement { get; set; } = "aside";

    /// <summary>Links to the previous and next guide at the end of each one. On by default.</summary>
    public bool PageLinks { get; set; } = true;

    /// <summary>How a response that is a named object is shown in a large spec (split into pages): <c>"link"</c> ("Returns the
    /// Customer object", linking to its page, the default) or <c>"inline"</c> (its attributes under the response, as small
    /// specs always show them).</summary>
    public string ResponseObjects { get; set; } = "link";

    /// <summary>How an endpoint's answers are shown: <c>"list"</c> (a Responses list, every status code, the default) or
    /// <c>"returns"</c> (a Returns section for the success answer, naming and linking its object - "Returns the
    /// Customer object." - and the other status codes, if any, under Responses).</summary>
    public string Responses { get; set; } = "list";

    /// <summary>Where the browser loads Mermaid from, for <c>```mermaid</c> diagrams (only on pages that have one). Default: a pinned
    /// jsDelivr copy; <c>""</c> leaves the diagram source as it is.</summary>
    public string? MermaidUrl { get; set; }

    /// <summary>A documentation site without an API of its own (<see cref="GuidesOnly"/>) links its API menu here, e.g. the
    /// reference the API serves.</summary>
    public string? ApiReferenceUrl { get; set; }

    /// <summary>Instructions for AI agents, in Markdown, near the top of llms.txt: which endpoints to prefer, what's
    /// deprecated, how to get started.</summary>
    public string? LlmsInstructions { get; set; }

    /// <summary>The <c>Content-Signal</c> line of robots.txt: the site's terms for AI use, for example
    /// <c>ai-train=no, search=yes, ai-input=yes</c>. None by default.</summary>
    public string? ContentSignal { get; set; }

    /// <summary>
    /// Serve all of the site's text in one file for AI, <c>{docs}/ai/corpus.json</c>: every page in every language, in sections.
    /// Default off. Anyone who can open the docs can get it.
    /// </summary>
    public bool Corpus { get; set; }

    /// <summary>Versions of the guides, the newest first, such as <c>v2</c> and <c>v1</c>. Each is a folder of guides with that name.
    /// The newest has the plain addresses, and the others have their name in front.</summary>
    public IList<string> GuideVersions { get; } = new List<string>();

    /// <summary>The front matter to include in <see cref="Corpus"/>, such as <c>topics</c>. Other settings of a page stay out of it.</summary>
    public IList<string> CorpusFields { get; } = new List<string>();

    /// <summary>
    /// Let AI tools, such as coding assistants, search the docs at <c>{docs}/mcp</c> with the Model Context Protocol. Default off.
    /// They can read only what a reader can: what you chain to <c>MapDocly</c>, such as <c>RequireAuthorization</c>, is for it too.
    /// </summary>
    public bool Mcp { get; set; }

    /// <summary>
    /// A folder (relative to the content root) with both the guides and, in its <c>public</c> folder, the images and other files.
    /// <see cref="GuidesPath"/> and <see cref="PublicPath"/> win over it. With <see cref="GuidesOnly"/>, a folder called
    /// <c>content</c> is used when you name none.
    /// </summary>
    public string? ContentPath { get; set; }
    internal bool PublicIsInGuides { get; set; }

    /// <summary>Folder (relative to the content root) of images and other files the guides use, served at the same paths below
    /// the docs, e.g. <c>wwwroot/docs</c>.</summary>
    public string? PublicPath { get; set; }

    /// <summary>Serve guides only, with no API reference of this app's own (a documentation site). See <see cref="ApiReferenceUrl"/>.</summary>
    public bool GuidesOnly { get; set; }

    /// <summary>Defaults for the OAuth2 / OpenID Connect Authorize dialog.</summary>
    public DoclyOAuthOptions OAuth { get; } = new();

    /// <summary>How readers sign in to try the API: the scheme to prefer, whether to remember their keys, and test values.</summary>
    public DoclyAuthOptions Auth { get; } = new();

    /// <summary>Send try-it requests through this app, for an API that doesn't allow them from the docs (CORS). It reaches only the
    /// servers in your OpenAPI document. Default off.</summary>
    public bool TryItProxy { get; set; }

    /// <summary>Overrides the server URL used in samples and try-it. Defaults to the spec's first server, then the current host.</summary>
    public string? ServerUrl { get; set; }

    /// <summary>The PDF of all your guides, which <c>docly build</c> makes. The app itself doesn't use it.</summary>
    public DoclyBookOptions Book { get; } = new();

    /// <summary>Extra CSS appended to the page, e.g. to override CSS variables.</summary>
    public string? CustomCss { get; set; }

    /// <summary>
    /// Analytics script: a Google Analytics measurement ID (<c>"G-XXXXXXXXXX"</c>), a script URL, or a
    /// <see cref="DoclyAnalytics"/> with a <c>Src</c> and data attributes. Docly generates the <c>&lt;script&gt;</c> tag.
    /// </summary>
    public object? Analytics { get; set; }

    /// <summary>Raw HTML injected into <c>&lt;head&gt;</c> for scripts that <see cref="Analytics"/> doesn't cover.</summary>
    public string? HeadScripts { get; set; }

    /// <summary>
    /// Folder of Markdown guides (relative to the content root), served under <c>{docs}/guides</c>.
    /// Sub-folders become sidebar sections; front matter sets <c>title</c>, <c>description</c> and <c>order</c>.
    /// Link to API sections with <c>[text](api:operationId)</c> and to objects with <c>[text](schema:Name)</c>.
    /// </summary>
    public string? GuidesPath { get; set; }

    /// <summary>Markdown changelog (relative to the content root), shown at <c>{docs}/changelog</c> above the automatic
    /// diff between <see cref="DocumentNames"/>. With two or more documents the diff appears even without this file.</summary>
    public string? ChangelogPath { get; set; }

    /// <summary>
    /// Values for the signed-in reader, served at <c>{docs}/_me</c>: return
    /// <c>new { user = new { name }, auth = new Dictionary&lt;string, string&gt; { ["Bearer"] = key }, values = new { customer = "cus_…" } }</c>
    /// (or <c>null</c> for anonymous readers). Their credentials fill Authorize and try-it and appear in code samples.
    /// </summary>
    public Func<HttpContext, Task<object?>>? Personalize { get; set; }

    /// <summary>Like <see cref="Personalize"/>, but an endpoint of your own that returns the same JSON. For anonymous readers it
    /// returns 204, or any error. A path starts from your app, as in <see cref="SignInUrl"/>.</summary>
    public string? PersonalizeEndpoint { get; set; }

    /// <summary>Public origin used in canonical links, the sitemap and <c>llms.txt</c>, e.g. <c>https://docs.acme.dev</c>.
    /// Defaults to the request's scheme and host.</summary>
    public string? SiteUrl { get; set; }

    /// <summary>Old addresses and where they lead now, below the docs: <c>["/setup"] = "/guides/install"</c>.
    /// A guide can also list its own old addresses in its front matter, as <c>redirect_from</c>.</summary>
    public IDictionary<string, string> Redirects { get; } = new Dictionary<string, string>();

    /// <summary>Where guides are edited, with <c>{path}</c> for the file's path, e.g.
    /// <c>https://github.com/acme/docs/edit/main/guides/{path}</c>. Adds "Edit this page" to each guide.</summary>
    public string? EditUrl { get; set; }

    /// <summary>The picture shown when a page is shared (PNG or JPG, 1200 × 630): an address, or a path on this site.
    /// A guide's <c>image</c> in its front matter replaces it.</summary>
    public string? SocialImage { get; set; }

    /// <summary>One page per resource instead of one long page. Default: automatic (on above 150 operations).</summary>
    public bool? SplitPages { get; set; }

    /// <summary>Render pages on the server so search engines, AI tools and readers without JavaScript get the content. Default on.
    /// Off, the browser makes the pages of the API reference. It changes nothing with <see cref="GuidesOnly"/>, whose pages are always made here.</summary>
    public bool ServerRendering { get; set; } = true;

    private TimeSpan? _cacheDuration;
    /// <summary>How long loaded specs, guides and rendered pages are reused. Default one minute; in development, changes to your
    /// files show when you reload the page. <see cref="TimeSpan.Zero"/> disables caching.</summary>
    public TimeSpan CacheDuration { get => _cacheDuration ?? TimeSpan.FromMinutes(1); set => _cacheDuration = value; }
    internal bool CacheDurationIsSet => _cacheDuration is not null;

    /// <summary>
    /// Supplies the OpenAPI document (JSON or YAML text) for a document name, instead of Docly reading
    /// <see cref="OpenApiRoutePattern"/>. Docly then serves it to the browser at <c>{docs}/_spec/{name}.json</c>.
    /// It gets the request, so Docly calls it for every page and keeps nothing: one reader's document is never shown to another.
    /// </summary>
    public Func<HttpContext, string, Task<string?>>? SpecProvider { get; set; }

    public DoclyOptions WithTitle(string title) { Title = title; return this; }
    public DoclyOptions WithResponseObjectsInline() { ResponseObjects = "inline"; return this; }
    public DoclyOptions WithReturnsSection() { Responses = "returns"; return this; }
    public DoclyOptions WithAccentColor(string color) { AccentColor = color; return this; }
    public DoclyOptions WithThemePreset(string preset) { ThemePreset = preset; return this; }
    /// <summary><paramref name="translations"/> is the text in the site's other languages, by code: <c>new() { ["fr"] = "Télécharger" }</c>.</summary>
    public DoclyOptions AddHeaderLink(string text, string url, bool primary = false, string? icon = null, Dictionary<string, string>? translations = null)
    {
        HeaderLinks.Add(new DoclyHeaderLink(text, url, primary, icon) { Translations = translations ?? [] });
        return this;
    }
    /// <summary><paramref name="translations"/> is the text in the site's other languages, by code: <c>new() { ["fr"] = "Aide" }</c>.</summary>
    public DoclyOptions AddHelpLink(string text, string url, Dictionary<string, string>? translations = null)
    {
        HelpLinks.Add(new DoclyLink(text, url) { Translations = translations ?? [] });
        return this;
    }
    public DoclyOptions WithSignIn(string signInUrl, string? signUpUrl = null) { SignInUrl = signInUrl; SignUpUrl = signUpUrl; return this; }
    public DoclyOptions AddLocale(string code, string? name = null) { Locales.Add(new DoclyLocale(code, name)); return this; }
    public DoclyOptions WithOpenApiRoutePattern(string pattern) { OpenApiRoutePattern = pattern; return this; }
    public DoclyOptions WithAskAi(string endpoint) { AskAiEndpoint = endpoint; return this; }
    /// <summary>Answers readers' questions with the <c>IChatClient</c> your app has registered.</summary>
    public DoclyOptions WithAskAi(Action<DoclyAskAiOptions>? configure = null)
    {
        AskAi.Enabled = true;
        configure?.Invoke(AskAi);
        return this;
    }
    /// <summary>Answers readers' questions with <paramref name="answer"/>, which gives the answer in pieces as the model writes them.</summary>
    public DoclyOptions WithAskAi(Func<DoclyQuestion, CancellationToken, IAsyncEnumerable<string>> answer, Action<DoclyAskAiOptions>? configure = null)
    {
        AskAi.Answer = answer;
        configure?.Invoke(AskAi);
        return this;
    }
    /// <summary>Answers readers' questions with <paramref name="answer"/>, which gives the whole answer at once.</summary>
    public DoclyOptions WithAskAi(Func<DoclyQuestion, CancellationToken, Task<string>> answer, Action<DoclyAskAiOptions>? configure = null)
    {
        return WithAskAi(Whole, configure);
        async IAsyncEnumerable<string> Whole(DoclyQuestion question, [EnumeratorCancellation] CancellationToken stop) { yield return await answer(question, stop); }
    }
    public DoclyOptions WithCorpus(params string[] fields) { Corpus = true; foreach (var f in fields) CorpusFields.Add(f); return this; }
    /// <summary>The versions of the guides, the newest first. Each is a folder of guides with that name.</summary>
    public DoclyOptions WithGuideVersions(params string[] newestFirst) { foreach (var name in newestFirst) GuideVersions.Add(name); return this; }
    /// <summary>Lets AI tools search the docs, at <c>{docs}/mcp</c>.</summary>
    public DoclyOptions WithMcp() { Mcp = true; return this; }
    public DoclyOptions WithContent(string path = "content") { ContentPath = path; return this; }
    public DoclyOptions WithFeedback(string endpoint) { FeedbackEndpoint = endpoint; return this; }
    /// <summary>Gives each answer to "Was this page helpful?" to <paramref name="save"/>, which keeps it.</summary>
    public DoclyOptions WithFeedback(Func<DoclyFeedback, CancellationToken, Task> save) { SaveFeedback = save; return this; }
    /// <summary>Adds each answer to "Was this page helpful?" to a file, as a line of JSON.</summary>
    public DoclyOptions WithFeedbackFile(string path) { FeedbackFile = path; return this; }
    public DoclyOptions WithLlmsInstructions(string markdown) { LlmsInstructions = markdown; return this; }
    public DoclyOptions WithContentSignal(string signal) { ContentSignal = signal; return this; }
    public DoclyOptions WithTryItPosition(string position) { TryItPosition = position; return this; }
    public DoclyOptions WithTryItProxy() { TryItProxy = true; return this; }
    public DoclyOptions WithOAuth(string clientId, params string[] scopes) { OAuth.ClientId = clientId; OAuth.Scopes.Clear(); foreach (var s in scopes) OAuth.Scopes.Add(s); return this; }
    public DoclyOptions WithGuides(string path) { GuidesPath = path; return this; }
    public DoclyOptions WithChangelog(string path) { ChangelogPath = path; return this; }
    public DoclyOptions WithPersonalization(Func<HttpContext, Task<object?>> personalize) { Personalize = personalize; return this; }
    public DoclyOptions WithPersonalization(Func<HttpContext, object?> personalize) { Personalize = ctx => Task.FromResult(personalize(ctx)); return this; }
    public DoclyOptions AddRedirect(string from, string to) { Redirects[from] = to; return this; }
    public DoclyOptions WithEditUrl(string url) { EditUrl = url; return this; }
    public DoclyOptions WithSocialImage(string url) { SocialImage = url; return this; }
    public DoclyOptions WithSiteUrl(string url) { SiteUrl = url; return this; }
    public DoclyOptions WithSpecProvider(Func<HttpContext, string, Task<string?>> provider) { SpecProvider = provider; return this; }
    public DoclyOptions WithDocuments(params string[] names) { DocumentNames.Clear(); foreach (var n in names) DocumentNames.Add(n); return this; }
    public DoclyOptions WithLanguages(params string[] languages) { Languages.Clear(); foreach (var l in languages) Languages.Add(l); return this; }
    public DoclyOptions WithAnalytics(string srcOrGaId) { Analytics = srcOrGaId; return this; }
    public DoclyOptions WithAnalytics(string src, IDictionary<string, string> attributes) { Analytics = new DoclyAnalytics(src, attributes); return this; }
    public DoclyOptions WithHeadScripts(string html) { HeadScripts = html; return this; }
}

/// <summary>A link in the header.</summary>
/// <param name="Text">What the link says.</param>
/// <param name="Url">Where it goes.</param>
/// <param name="Primary">Shows it as a filled button.</param>
/// <param name="Icon">An icon's name ("github", "npm"…). The link is then the icon alone, unless it's primary.</param>
public sealed record DoclyHeaderLink(string Text, string Url, bool Primary = false, string? Icon = null)
{
    /// <summary>What the link says in the site's other languages, by code.</summary>
    public Dictionary<string, string> Translations { get; init; } = [];
}

/// <summary>A link in the Help menu.</summary>
/// <param name="Text">What the link says.</param>
/// <param name="Url">Where it goes.</param>
public sealed record DoclyLink(string Text, string Url)
{
    /// <summary>What the link says in the site's other languages, by code.</summary>
    public Dictionary<string, string> Translations { get; init; } = [];
}

public sealed record DoclyAnalytics(string Src, IDictionary<string, string> Attributes);

/// <summary>A language of the site.</summary>
/// <param name="Code">Its language tag, such as <c>fr</c> or <c>pt-BR</c>.</param>
/// <param name="Name">Its name in the language menu. Docly knows the common ones.</param>
public sealed record DoclyLocale(string Code, string? Name = null)
{
    public string Name { get; init; } = Name ?? NameOf(Code);

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "English", ["fr"] = "Français", ["de"] = "Deutsch", ["es"] = "Español", ["pt"] = "Português", ["ja"] = "日本語",
        ["it"] = "Italiano", ["nl"] = "Nederlands", ["pl"] = "Polski", ["sv"] = "Svenska", ["tr"] = "Türkçe", ["ko"] = "한국어",
        ["zh"] = "中文", ["zh-hans"] = "简体中文", ["zh-hant"] = "繁體中文", ["pt-br"] = "Português (Brasil)",
    };
    public static string NameOf(string code) =>
        Names.TryGetValue(code, out var n) ? n : Names.TryGetValue(code.Split('-')[0], out n) ? n : code;
}
