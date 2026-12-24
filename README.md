# Docly.AspNetCore

[![NuGet](https://img.shields.io/nuget/v/Docly.AspNetCore)](https://www.nuget.org/packages/Docly.AspNetCore)
[![license](https://img.shields.io/badge/license-Elastic--2.0-blue)](https://github.com/damurka/docly-dotnet/blob/master/LICENSE)

API documentation for ASP.NET Core, from your app's OpenAPI document. Supports .NET 8, 9 and 10.

**[Documentation](https://docly.damurka.com/get-started/aspnet-core)** · **[Example](https://docly.damurka.com/example)**

- API reference with code samples in eight languages and a try-it console
- Markdown guides with tabs, steps, diagrams and maths
- Search, themes, translations and a changelog
- Markdown and `llms.txt` for AI tools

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

For JavaScript, static sites and R packages, use [`@damurka/docly`](https://github.com/damurka/docly-js).

## License

[Elastic License 2.0](https://github.com/damurka/docly-dotnet/blob/master/LICENSE)
