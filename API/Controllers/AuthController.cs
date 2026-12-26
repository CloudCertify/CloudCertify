using API.Entities;
using API.External.OAuth;
using API.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace API.Controllers;

/// <summary>
/// Social login (ADR 0003): API-owned OAuth 2.0 authorization-code flow with state + PKCE.
/// The callback redirects to the SPA with the API-issued JWT in the URL fragment, which
/// never reaches server logs or Referer headers.
/// </summary>
[ApiController]
[Route("auth")]
public class AuthController(
    IEnumerable<IOAuthProviderClient> providerClients,
    OAuthStateStore stateStore,
    SocialLoginService loginService,
    UserTokenIssuer tokenIssuer,
    IOptions<AuthSettings> settings,
    ILogger<AuthController> logger) : ControllerBase
{
    private readonly AuthSettings _settings = settings.Value;

    /// <summary>
    /// Starts the OAuth round-trip for a provider ("google" or "github"),
    /// redirecting the browser to the provider's consent screen.
    /// </summary>
    [HttpGet("{provider}/login")]
    public ActionResult StartLogin(string provider, [FromQuery] string? returnTo)
    {
        var client = ResolveClient(provider);
        if (client == null) return NotFound($"Unknown provider '{provider}'; expected google or github");

        var (state, codeChallenge) = stateStore.Issue(returnTo ?? "/");
        return Redirect(client.BuildAuthorizationUrl(state, RedirectUriFor(provider), codeChallenge));
    }

    /// <summary>
    /// Provider redirect target: validates state, exchanges the code, logs the User in
    /// (upsert + auto-link + Claiming), and redirects to the SPA with `#token=...`.
    /// A cancelled, invalid or failed login redirects there without a token instead, which
    /// is what makes the SPA show its failure screen.
    /// </summary>
    [HttpGet("{provider}/callback")]
    public async Task<ActionResult> Callback(string provider, [FromQuery] string? code, [FromQuery] string? state)
    {
        var client = ResolveClient(provider);
        if (client == null) return NotFound($"Unknown provider '{provider}'; expected google or github");

        // A provider sends the visitor back without a code when they cancel at its consent screen.
        var entry = state == null ? null : stateStore.Consume(state);
        if (code == null || entry == null) return Redirect(SpaCallbackBaseUrl);

        OAuthUserProfile profile;
        try
        {
            profile = await client.FetchProfile(code, RedirectUriFor(provider), entry.CodeVerifier);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Fetching the {Kind} profile failed", client.Kind);
            return Redirect(SpaCallbackBaseUrl);
        }

        var user = await loginService.LoginWith(profile, client.Kind);
        return Redirect(SpaCallbackUrl(tokenIssuer.IssueFor(user), entry.ReturnTo));
    }

    private IOAuthProviderClient? ResolveClient(string provider)
    {
        return Enum.TryParse<ProviderKind>(provider, ignoreCase: true, out var kind)
            ? providerClients.FirstOrDefault(c => c.Kind == kind)
            : null;
    }

    private string RedirectUriFor(string provider) =>
        $"{_settings.PublicBaseUrl.TrimEnd('/')}/auth/{provider.ToLowerInvariant()}/callback";

    private string SpaCallbackBaseUrl => $"{_settings.WebAppUrl.TrimEnd('/')}/auth/callback";

    private string SpaCallbackUrl(string jwt, string returnTo)
    {
        var query = QueryStringComposer.Compose(SpaCallbackBaseUrl, new() { ["returnTo"] = returnTo });
        return $"{query}#token={jwt}";
    }
}
