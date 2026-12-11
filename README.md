# Docly.AspNetCore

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

## Publishing

Releases are automated via [NuGet trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) — no API keys stored anywhere.

Pushing a `v*` tag triggers `.github/workflows/publish.yml`, which exchanges a GitHub OIDC token for a temporary NuGet key and pushes the package.

```bash
# Update <Version> in src/Docly.AspNetCore/Docly.AspNetCore.csproj
git add -A && git commit -m "Bump to v0.2.1"
git tag v0.2.1
git push --follow-tags
```

### One-time setup

1. **nuget.org** — [Trusted Publishing](https://www.nuget.org/account/trusted-publishing) → Create policy:
   - Repository owner: `damurka`
   - Repository: `docly-dotnet`
   - Workflow file: `publish.yml`
   - Environment: `nuget`
   - Glob pattern: `Docly.AspNetCore`

2. **GitHub** — create an environment called `nuget` at [repo settings](https://github.com/damurka/docly-dotnet/settings/environments):
   - Add secret `NUGET_USER` with your nuget.org profile name (e.g. `Damurka`)

## Documentation

See the full options reference in the [npm package README](https://github.com/damurka/docly-js).
