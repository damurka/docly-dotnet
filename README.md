# Docly.AspNetCore

[![NuGet](https://img.shields.io/nuget/v/Docly.AspNetCore)](https://www.nuget.org/packages/Docly.AspNetCore)
[![license](https://img.shields.io/badge/license-Elastic--2.0-blue)](https://github.com/damurka/docly-dotnet/blob/main/LICENSE)

Docly is a free tool that adds a documentation site to your ASP.NET Core app, from its OpenAPI document and your Markdown files. It supports .NET 8, 9 and 10, and doesn't need Node.js.

**[Documentation](https://docly.damurka.com/get-started/aspnet-core)** · **[Example](https://docly.damurka.com/example)**

- API reference with code samples in twelve languages and a try-it console
- Markdown guides with tabs, steps, diagrams and maths
- GraphQL and AsyncAPI documents too
- Search, themes, translations, versions, a blog and a changelog
- **Ready for AI tools:** every page as Markdown, `llms.txt`, and an [MCP server](https://docly.damurka.com/configure/mcp) that lets assistants search your docs

## Why Docly

Your docs come from the files you already keep, so there's no second copy to go out of date. The reference, guides and changelog are on one site, with one search. There's no account and no service: the docs run in your app.

[More about Docly, and when to choose something else](https://docly.damurka.com/get-started/about)

## Install

```bash
dotnet add package Docly.AspNetCore
```

## Use

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();

var app = builder.Build();
app.MapOpenApi();
app.MapDocly();

app.Run();
```

Open `/docs`. On .NET 8, see [how to use it with Swashbuckle](https://docly.damurka.com/get-started/aspnet-core).

Set options in `MapDocly`:

```csharp
app.MapDocly("/docs", o => o
    .WithTitle("Acme API")
    .WithThemePreset("ocean")
    .WithGuides("docs/guides"));
```

## Learn more

- [ASP.NET Core guide](https://docly.damurka.com/get-started/aspnet-core)
- [All .NET options](https://docly.damurka.com/configure/options-dotnet)
- [Document an API](https://docly.damurka.com/api)
- [Write guides](https://docly.damurka.com/writing)
- [Authorization](https://docly.damurka.com/api/authorization)
- [Changelog](https://docly.damurka.com/changelog)

## All Docly packages

| Package | For | Code and issues |
|---|---|---|
| [`@damurka/docly`](https://www.npmjs.com/package/@damurka/docly) | The command line, Node.js and static sites | [docly-js](https://github.com/damurka/docly-js) |
| [`Docly.AspNetCore`](https://www.nuget.org/packages/Docly.AspNetCore) | ASP.NET Core | [docly-dotnet](https://github.com/damurka/docly-dotnet) |
| [Docly for R](https://docly-r.damurka.com) | R packages | [docly-r](https://github.com/damurka/docly-r) |

## Who makes it

David Kariuki ([damurka](https://github.com/damurka)). Report a problem or suggest a change in [issues](https://github.com/damurka/docly-dotnet/issues).

## License

Free to use, at work too, under the [Elastic License 2.0](https://github.com/damurka/docly-dotnet/blob/main/LICENSE). You can't offer Docly itself as a hosted service.
