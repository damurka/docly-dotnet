using Microsoft.Extensions.Logging;

namespace Docly.AspNetCore;

/// <summary>Says once, in the app's log, which of <see cref="DoclyOptions.Redirects"/> lead to a page that doesn't exist.</summary>
internal sealed class DoclyRedirects(DoclyOptions options, ILogger? logger, Func<string, bool> isPublicFile)
{
    private int _checked;

    /// <summary>Checks in the background, the first time only. <paramref name="input"/> is what the renderer makes pages from.</summary>
    public void Check(Func<Task<object>> input)
    {
        if (logger is null || options.Redirects.Count == 0 || Interlocked.Exchange(ref _checked, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var redirect in DoclyRenderer.Inspect(await input()).Lost.Where(r => !isPublicFile(r[1])))
                    logger.LogWarning("Docly: the redirect from \"{From}\" leads to \"{To}\", which doesn't exist.", redirect[0], redirect[1]);
            }
            catch (Exception e)
            {
                logger.LogDebug(e, "Docly couldn't check the redirects.");
            }
        });
    }
}
