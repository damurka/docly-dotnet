using Docly.AspNetCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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
            // The binder reads every setting and writes it back, also those that aren't in the file. For settings with a default
            // that depends on the others, that would look as if the site had set them.
            var own = options.Own;
            settings.Bind(options, binder => binder.ErrorOnUnknownConfiguration = true);
            var set = options.Own;
            options.Own = new(
                settings[nameof(DoclyOptions.Title)] is null ? own.Title : set.Title,
                settings[nameof(DoclyOptions.GuidesRoute)] is null ? own.GuidesRoute : set.GuidesRoute,
                settings[nameof(DoclyOptions.CacheDuration)] is null ? own.CacheDuration : set.CacheDuration);
        });
        services.TryAddSingleton<DoclySearch>();
        return services;
    }

    /// <summary>
    /// Registers a <see cref="DoclySearch"/> for docs that another app serves, such as an API that answers questions about the
    /// docs of a website. Those docs need <see cref="DoclyOptions.Corpus"/>.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <param name="corpusUrl">The full address of their <c>ai/corpus.json</c>.</param>
    /// <param name="configure">How a question is prepared.</param>
    public static IServiceCollection AddDoclySearch(this IServiceCollection services, string corpusUrl, Action<DoclySearchOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var url = DoclyRemoteCorpus.Address(corpusUrl);
        var settings = new DoclySearchOptions();
        configure?.Invoke(settings);
        services.AddHttpClient(DoclyRemoteCorpus.Client);
        // Instead of the one that AddDocly registers for the docs of this app.
        services.Replace(ServiceDescriptor.Singleton(provider => new DoclySearch(new DoclyRemoteCorpus(
            url, settings, provider.GetRequiredService<IHttpClientFactory>(), provider.GetService<ILoggerFactory>()?.CreateLogger("Docly")).Corpus)));
        return services;
    }
}
