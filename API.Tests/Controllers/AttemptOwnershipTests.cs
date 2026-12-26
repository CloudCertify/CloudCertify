using API.Entities;
using Moq;
using static API.Tests.QuizBuilder;

namespace API.Tests.Controllers;

/// <summary>
/// Who may act on a Submission, asked of all four endpoints that write to one: User 7 started it
/// logged in, an anonymous visitor started it, or a visitor started it and User 7 has Claimed it since.
/// </summary>
public class AttemptOwnershipTests : IAsyncLifetime
{
    private AttemptApi _api = null!;

    public async Task InitializeAsync() => _api = await AttemptApi.Start();
    public async Task DisposeAsync() => await _api.DisposeAsync();

    public static TheoryData<string, string?, int?, int?, bool> Callers()
    {
        var cases = new TheoryData<string, string?, int?, int?, bool>();
        foreach (var action in new[] { "answer", "submit", "drills/2/check", "drills/2/finish" })
        {
            //        action, Email,     UserId, caller, allowed
            cases.Add(action, null,      7,      7,      true);  // the owner
            cases.Add(action, null,      7,      8,      false); // a different User
            cases.Add(action, null,      7,      null,   false); // no token, or an expired one
            cases.Add(action, "u@e.com", null,   null,   true);  // anonymous
            cases.Add(action, "u@e.com", null,   8,      true);  // anonymous, then logged in mid-attempt
            cases.Add(action, "u@e.com", 7,      null,   true);  // Claimed by a login elsewhere
            cases.Add(action, "u@e.com", 7,      7,      true);  // Claimed, its own User
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task OnlyItsUser_MayActOnAnAttemptStartedLoggedIn(
        string action, string? email, int? ownerId, int? callerId, bool allowed)
    {
        var practice = action.StartsWith("drills");
        var submission = new Submission
        {
            Id = 5, QuizId = 1, DrillId = practice ? 2 : null, Mode = practice ? Mode.Practice : Mode.Exam,
            Email = email, UserId = ownerId, ServedQuestionIds = [100]
        };
        _api.Submissions.Setup(r => r.GetById(5)).ReturnsAsync(submission);
        _api.Submissions.Setup(r => r.RecordAnswer(It.IsAny<RecordedAnswer>())).ReturnsAsync((RecordedAnswer answer) => answer);
        _api.Quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(new Quiz { Id = 1, Slug = "XYZ-C99" });
        _api.Questions.Setup(r => r.GetQuestionsByIds(It.IsAny<List<int>>())).ReturnsAsync([Question(100, "D", [7], [8])]);

        var response = await _api.Post($"/quiz/1/{action}",
            new { submissionId = 5, questionId = 100, answerIds = new[] { 7 } }, callerId);

        // Never 401: the web app would drop a session that is still good.
        Assert.Equal(allowed ? (action == "answer" ? 204 : 200) : 403, (int)response.StatusCode);
        var writes = _api.Submissions.Invocations.Count(i => i.Method.Name != "GetById");
        Assert.Equal(allowed ? 1 : 0, writes);
    }

    [Theory]
    [InlineData("submit", Mode.Exam)]
    [InlineData("drills/2/check", Mode.Practice)]
    [InlineData("drills/2/finish", Mode.Practice)]
    public async Task AFinishedAttempt_IsReadBackOnlyToItsUser(string action, Mode mode)
    {
        _api.Submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, DrillId = mode == Mode.Practice ? 2 : null, Mode = mode, UserId = 7,
            ServedQuestionIds = [100], RecordedAnswers = [Stamped(100, true, 7)], Finished = true, Score = 100
        });
        _api.Quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(new Quiz { Id = 1, Slug = "XYZ-C99" });
        _api.Questions.Setup(r => r.GetQuestionsByIds(It.IsAny<List<int>>())).ReturnsAsync([Question(100, "D", [7], [8])]);
        var body = new { submissionId = 5, questionId = 100, answerIds = new[] { 8 } };

        Assert.Equal(200, (int)(await _api.Post($"/quiz/1/{action}", body, userId: 7)).StatusCode);
        Assert.Equal(403, (int)(await _api.Post($"/quiz/1/{action}", body, userId: 8)).StatusCode);
        Assert.Equal(403, (int)(await _api.Post($"/quiz/1/{action}", body)).StatusCode);
    }
}
