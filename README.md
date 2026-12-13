# Docly.AspNetCore

[![NuGet](https://img.shields.io/nuget/v/Docly.AspNetCore)](https://www.nuget.org/packages/Docly.AspNetCore)
[![license](https://img.shields.io/badge/license-Elastic--2.0-blue)](https://github.com/damurka/docly-dotnet/blob/master/LICENSE)

A three-column, interactive API reference for ASP.NET Core. Server-rendered documentation for any OpenAPI document.

- **Three-column layout** with Cmd+K search, generated code samples and a try-it console.
- **Guides and changelog** in Markdown, with tabs, callouts, steps, diagrams and maths.
- **AI-ready:** `.md` for every page, `llms.txt`, agent skills and `sitemap.xml`.
- **Languages:** translated guides and interface, with a language picker.
- **Accounts:** OAuth2 with PKCE, and personalised keys for signed-in readers.

The JavaScript host is [`@damurka/docly`](https://github.com/damurka/docly-js) on npm. Both run the same renderer, so they produce identical pages from the same options.

```bash
dotnet add package Docly.AspNetCore
```

## Quick start

```csharp
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapOpenApi();
app.MapDocly();

app.Run();
```

## Options

```csharp
app.MapDocly("/docs", o =>
{
    o.Title = "Acme API";
    o.ThemePreset = "ocean";
    o.GuidesPath = "docs/guides";
    o.ChangelogPath = "docs/CHANGELOG.md";
});
```

### Analytics

```csharp
// Google Analytics
app.MapDocly(o => o.WithAnalytics("G-XXXXXXXXXX"));

// Plausible
app.MapDocly(o => o.WithAnalytics(
    "https://plausible.io/js/script.js",
    new Dictionary<string, string> { ["data-domain"] = "docs.example.com" }));

// Simple Analytics — just a URL
app.MapDocly(o => o.WithAnalytics("https://scripts.simpleanalyticscdn.com/latest.js"));
```

## Documentation

See the full options reference in the [npm package README](https://github.com/damurka/docly-js).
