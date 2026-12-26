using System.Net.Http.Json;
using System.Security.Claims;
using API.Controllers;
using API.Repositories;
using API.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

namespace API.Tests;

/// <summary>
/// The attempt endpoints behind the real HTTP pipeline on a free local port, over mocked
/// repositories, so a test can assert the status and body a visitor receives.
/// </summary>
internal sealed class AttemptApi : IAsyncDisposable
{
    private const string UserHeader = "X-Test-User";
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public Mock<IQuizRepository> Quizzes { get; } = new();
    public Mock<IDrillRepository> Drills { get; } = new();
    public Mock<IQuestionRepository> Questions { get; } = new();
    public Mock<ISubmissionRepository> Submissions { get; } = new();
    public ErrorLog Errors { get; } = new();

    public static async Task<AttemptApi> Start()
    {
        var api = new AttemptApi();
        // Empty: the default builder reads the API's appsettings.json, which binds port 8080.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().UseUrls("http://127.0.0.1:0");
        builder.Logging.AddProvider(api.Errors);
        builder.Services.AddControllers().AddApplicationPart(typeof(QuizController).Assembly);
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<AttemptRefusedHandler>();
        builder.Services.AddSingleton(api.Quizzes.Object);
        builder.Services.AddSingleton(api.Drills.Object);
        builder.Services.AddSingleton(api.Questions.Object);
        builder.Services.AddSingleton(api.Submissions.Object);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<SubmissionGrader>().AddScoped<QuizService>().AddScoped<DrillService>();

        api._app = builder.Build();
        api._app.UseExceptionHandler();
        // Stands in for the JWT middleware: the header names the User a valid token would carry.
        api._app.Use((context, next) =>
        {
            if (context.Request.Headers.TryGetValue(UserHeader, out var id))
                context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));
            return next(context);
        });
        api._app.MapControllers();
        await api._app.StartAsync();
        api._client = new HttpClient { BaseAddress = new Uri(api._app.Urls.Single()) };
        return api;
    }

    /// <summary>POSTs as the User with this id, or with no token when it is null.</summary>
    public Task<HttpResponseMessage> Post(string path, object body, int? userId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (userId != null) request.Headers.Add(UserHeader, userId.ToString());
        return _client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    /// <summary>Collects the exceptions logged as errors.</summary>
    internal sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public List<Exception> Logged { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && exception != null) Logged.Add(exception);
        }
    }
}
