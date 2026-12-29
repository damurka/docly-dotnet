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
                var lost = DoclyRenderer.Inspect(await input()).Lost.Where(r => !isPublicFile(r[1])).ToList();
                if (lost.Count == 0) return;
                logger.LogWarning("Docly: {Count} of the redirects lead to a page that doesn't exist: {Redirects}",
                    lost.Count, string.Join(", ", lost.Take(30).Select(r => $"{r[0]} -> {r[1]}")) + (lost.Count > 30 ? ", ..." : ""));
            }
            catch (Exception e)
            {
                logger.LogDebug(e, "Docly couldn't check the redirects.");
            }
        });
    }
}
