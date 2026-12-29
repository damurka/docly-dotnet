namespace Docly.AspNetCore;

/// <summary>How readers sign in to send requests from the docs.</summary>
public sealed class DoclyAuthOptions
{
    /// <summary>The security scheme that samples and the console use when an operation accepts several, by its name in your
    /// OpenAPI document, such as <c>Bearer</c>.</summary>
    public string? Preferred { get; set; }

    /// <summary>Keep what readers enter in their browser until they clear it. By default it is gone when they close the tab.</summary>
    public bool Remember { get; set; }

    /// <summary>
    /// Values to start with, by scheme: <c>["Bearer"] = "test-key"</c>. Every reader could see them, so Docly leaves them out
    /// unless the app runs in Development. Keep them in <c>appsettings.Development.json</c>.
    /// </summary>
    public IDictionary<string, string> Values { get; } = new Dictionary<string, string>();
}
