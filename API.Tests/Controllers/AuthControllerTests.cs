using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Web;
using API.Controllers;
using API.Entities;
using API.External.OAuth;
using API.Repositories;
using API.Services.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace API.Tests.Controllers;

/// <summary>
/// The OAuth callback over real HTTP: model binding decides what a request without a code or
/// state gets, so calling the action directly would not cover it.
/// </summary>
public sealed class AuthControllerTests : IAsyncLifetime
{
    private const string FailureScreen = "https://web.test/auth/callback";

    private readonly FakeOAuthProviders _providers = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<ILogger<AuthController>> _logger = new();
    private WebApplication _app = null!;
    private HttpClient _browser = null!;

    public async Task InitializeAsync()
    {
        _users.Setup(r => r.Create(It.IsAny<User>())).ReturnsAsync((User u) => u);

        var builder = WebApplication.CreateEmptyBuilder(new() { ApplicationName = typeof(AuthController).Assembly.GetName().Name });
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        builder.Services.AddRouting().AddLogging().AddMemoryCache().AddControllers();
        builder.Services.Configure<AuthSettings>(auth =>
        {
            auth.JwtSecret = new string('s', 32);
            auth.WebAppUrl = "https://web.test/";
            auth.PublicBaseUrl = "https://api.test";
        });
        builder.Services.AddSingleton<IOAuthProviderClient>(sp =>
            new GoogleOAuthClient(new HttpClient(_providers), sp.GetRequiredService<IOptions<AuthSettings>>()));
        builder.Services.AddSingleton<IOAuthProviderClient>(sp =>
            new GitHubOAuthClient(new HttpClient(_providers), sp.GetRequiredService<IOptions<AuthSettings>>()));
        builder.Services.AddSingleton<OAuthStateStore>().AddSingleton<UserTokenIssuer>().AddSingleton<SocialLoginService>();
        builder.Services.AddSingleton(_users.Object).AddSingleton(new Mock<ISubmissionRepository>().Object);
        builder.Services.AddSingleton(_logger.Object);

        _app = builder.Build();
        _app.MapControllers();
        await _app.StartAsync();
        _browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(_app.Urls.Single()) };
    }

    public async Task DisposeAsync()
    {
        _browser.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("google")]
    [InlineData("github")]
    public async Task Callback_RedirectsWithToken_WhenLoginSucceeds(string provider)
    {
        var state = await StartLogin(provider, returnTo: "/quiz/3");

        var location = await RedirectOf($"/auth/{provider}/callback?code=good&state={state}");

        Assert.StartsWith($"{FailureScreen}?returnTo=%2fquiz%2f3#token=", location);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(location.Split("#token=")[1]);
        Assert.Equal("ana@x.com", token.Claims.Single(c => c.Type == JwtRegisteredClaimNames.Email).Value);
    }

    [Theory]
    [InlineData("google", "error=access_denied&state={state}")]
    [InlineData("github", "error=access_denied&state={state}")]
    [InlineData("google", "code=&state={state}")]
    [InlineData("google", "code=good")]
    [InlineData("github", "code=good&state=forged&returnTo=https://evil.test")]
    public async Task Callback_RedirectsToFailureScreen_WhenCodeOrStateIsUnusable(string provider, string query)
    {
        var state = await StartLogin(provider, returnTo: "https://evil.test");

        var location = await RedirectOf($"/auth/{provider}/callback?{query.Replace("{state}", state)}");

        // Exactly the configured address: nothing from the request, and no token.
        Assert.Equal(FailureScreen, location);
        _users.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("google")]
    [InlineData("github")]
    public async Task Callback_LogsAndRedirectsToFailureScreen_WhenProviderFails(string provider)
    {
        var state = await StartLogin(provider, returnTo: "/quiz/3");
        _providers.IsDown = true;

        var location = await RedirectOf($"/auth/{provider}/callback?code=good&state={state}");

        Assert.Equal(FailureScreen, location);
        _logger.Verify(l => l.Log(
            LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.Is<Exception>(e => e.Message.Contains("503")),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    /// <summary>Goes through the login endpoint and returns the state it sent to the provider.</summary>
    private async Task<string> StartLogin(string provider, string returnTo)
    {
        var consentScreen = await RedirectOf($"/auth/{provider}/login?returnTo={returnTo}");
        return HttpUtility.ParseQueryString(new Uri(consentScreen).Query)["state"]!;
    }

    private async Task<string> RedirectOf(string path)
    {
        using var response = await _browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.OriginalString;
    }

    /// <summary>Stands in for Google and GitHub: one verified identity, or 503 when down.</summary>
    private sealed class FakeOAuthProviders : HttpMessageHandler
    {
        public bool IsDown { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = request.RequestUri!.AbsolutePath switch
            {
                "/token" or "/login/oauth/access_token" => """{"access_token":"t"}""",
                "/v1/userinfo" => """{"sub":"1","email":"ana@x.com","email_verified":true,"name":"Ana"}""",
                "/user" => """{"id":1,"name":"Ana"}""",
                "/user/emails" => """[{"email":"ana@x.com","primary":true,"verified":true}]""",
                var path => throw new InvalidOperationException($"Unexpected provider path '{path}'; expected a token or profile endpoint"),
            };
            return Task.FromResult(new HttpResponseMessage(IsDown ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
