using Docly.AspNetCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Reads the docs' settings from the app's configuration.</summary>
public static class DoclyServiceCollectionExtensions
{
    /// <summary>
    /// Reads the settings of <see cref="DoclyOptions"/> from <paramref name="section"/> of <c>appsettings.json</c> or any other
    /// configuration, when the app starts. What <c>MapDocly</c> sets in code comes after, so it wins.
    /// A setting that doesn't exist is an error, so a typing mistake shows at once.
    /// It also registers <see cref="DoclySearch"/>.
    /// </summary>
    public static IServiceCollection AddDocly(this IServiceCollection services, string section = "Docly")
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<DoclyOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var settings = configuration.GetSection(section);
            // These two have a default, which a list in the file replaces. The binder would add to it.
            if (settings.GetSection(nameof(DoclyOptions.DocumentNames)).GetChildren().Any()) options.DocumentNames.Clear();
            if (settings.GetSection(nameof(DoclyOptions.Languages)).GetChildren().Any()) options.Languages.Clear();
            settings.Bind(options, binder => binder.ErrorOnUnknownConfiguration = true);
        });
        services.TryAddSingleton<DoclySearch>();
        return services;
    }
}
