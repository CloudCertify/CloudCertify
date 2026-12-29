using API.Services;

namespace API.Tests;

/// <summary>Asserts a service refused a request with the status the visitor will be answered with.</summary>
/// <example><c>await Refusal.Of(409, () => service.SubmitQuiz(1, 5));</c></example>
internal static class Refusal
{
    public static async Task Of(int statusCode, Func<Task> request)
    {
        var refused = await Assert.ThrowsAsync<AttemptRefusedException>(request);
        Assert.Equal(statusCode, refused.StatusCode);
    }
}
