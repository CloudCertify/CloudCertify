using System.Net.Http.Json;
using API.Entities;
using Microsoft.AspNetCore.Mvc;
using Moq;
using static API.Tests.QuizBuilder;

namespace API.Tests.Controllers;

/// <summary>What a refused attempt request looks like on the wire.</summary>
public class AttemptRefusalTests : IAsyncLifetime
{
    private AttemptApi _api = null!;

    public async Task InitializeAsync() => _api = await AttemptApi.Start();
    public async Task DisposeAsync() => await _api.DisposeAsync();

    private static readonly object Answer = new { submissionId = 5, questionId = 100, answerIds = new[] { 7 } };

    [Theory]
    [InlineData("/quiz/1/answer", 6, 404)]        // no such Submission
    [InlineData("/quiz/2/answer", 5, 400)]        // another Quiz
    [InlineData("/quiz/1/drills/2/check", 5, 400)] // another path
    [InlineData("/quiz/1/answer", 5, 409)]        // already finished
    public async Task ARefusedRequest_AnswersItsOwnStatus_AsProblemDetails(string path, int submissionId, int expected)
    {
        _api.Submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Mode = Mode.Exam, Email = "u@e.com", ServedQuestionIds = [100], Finished = true, Score = 720
        });

        var response = await _api.Post(path, new { submissionId, questionId = 100, answerIds = new[] { 7 } });

        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(expected, problem!.Status);
        Assert.Contains($"Submission {submissionId}", problem.Detail);
    }

    [Theory]
    [InlineData(null, 401)] // anonymous
    [InlineData(7, 409)]    // nothing to review
    public async Task AMistakesStart_KeepsTheStatusesTheWebAppBranchesOn(int? userId, int expected)
    {
        _api.Drills.Setup(r => r.GetDrillById(2)).ReturnsAsync(new Drill
        {
            Id = 2, QuizId = 1, Title = "Mistakes", DrawRule = DrawRule.Mistakes, Slug = "m", IsAvailable = true
        });
        _api.Questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync([Question(100, "D", [7], [8])]);
        _api.Submissions.Setup(r => r.GetFinishedByUserAndQuiz(7, 1)).ReturnsAsync([]);

        var response = await _api.Post("/quiz/1/drills/2/start", new { email = "u@e.com" }, userId);

        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Fact]
    public async Task ARealFault_StaysA500_IsLogged_AndTellsTheClientNothing()
    {
        // Served, but gone from the bank: the data is broken, the request is not.
        _api.Submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Mode = Mode.Exam, Email = "u@e.com", ServedQuestionIds = [100]
        });
        _api.Questions.Setup(r => r.GetQuestionsByIds(It.IsAny<List<int>>())).ReturnsAsync([]);

        var response = await _api.Post("/quiz/1/answer", Answer);

        Assert.Equal(500, (int)response.StatusCode);
        Assert.DoesNotContain("Question 100", await response.Content.ReadAsStringAsync());
        Assert.Contains(_api.Errors.Logged, e => e is InvalidOperationException && e.Message.Contains("Question 100"));
    }
}
