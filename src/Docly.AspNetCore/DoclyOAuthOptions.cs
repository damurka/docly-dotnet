namespace Docly.AspNetCore;

/// <summary>
/// Defaults for the OAuth2 / OpenID Connect sign-in started by the Authorize button.
/// Flows, endpoints and available scopes come from the OpenAPI document's security schemes.
/// </summary>
public sealed class DoclyOAuthOptions
{
    /// <summary>Prefills the client ID. Register <c>{docs}/oauth2-redirect</c> as a redirect URI for this client.</summary>
    public string? ClientId { get; set; }

    /// <summary>Scopes ticked by default. For OpenID Connect these are requested as-is (default <c>openid</c>).</summary>
    public IList<string> Scopes { get; } = new List<string>();

    /// <summary>Use PKCE (S256) for the authorization code flow. On by default; most providers require it for browser clients.</summary>
    public bool UsePkce { get; set; } = true;

    /// <summary>Extra query parameters for the authorization request, such as <c>audience</c> for Auth0.</summary>
    public IDictionary<string, string> AdditionalQueryParameters { get; } = new Dictionary<string, string>();
}
