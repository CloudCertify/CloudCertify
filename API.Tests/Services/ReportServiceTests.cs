using API.Entities;
using API.Model.Request;
using API.Repositories;
using API.Services;
using Moq;

namespace API.Tests.Services;

public class ReportServiceTests
{
    private readonly Mock<ISubmissionRepository> _submissions = new();
    private readonly Mock<IReportRepository> _reports = new();
    private readonly Mock<IQuestionRepository> _questions = new();

    private ReportService CreateService() => new(_submissions.Object, _reports.Object, _questions.Object);

    private void GivenSubmission(Submission submission) =>
        _submissions.Setup(r => r.GetById(submission.Id)).ReturnsAsync(submission);

    private static Submission DrillSubmission(Language language = Language.EnUs, params int[] checkedQuestionIds) =>
        new()
        {
            Id = 1,
            QuizId = 7,
            DrillId = 3,
            Mode = Mode.Practice,
            Language = language,
            Email = "anon@example.com",
            RecordedAnswers = checkedQuestionIds
                .Select(id => new RecordedAnswer { SubmissionId = 1, QuestionId = id, SelectedAnswerIds = [42] })
                .ToList(),
        };

    private static CreateReportRequestDto Request(
        List<ReportReason>? reasons = null, string? comment = null, int questionId = 10,
        SuggestionDto? suggestion = null) =>
        new()
        {
            SubmissionId = 1,
            QuestionId = questionId,
            Reasons = reasons ?? [ReportReason.WrongAnswerKey],
            Comment = comment,
            Suggestion = suggestion,
        };

    /// <summary>Question 10: pick one of A (correct) / B / C.</summary>
    private void GivenQuestion(QuestionType type = QuestionType.MultipleChoice, int selectCount = 1) =>
        _questions.Setup(r => r.GetQuestionsByIds(It.Is<List<int>>(ids => ids.Contains(10))))
            .ReturnsAsync([
                new Question
                {
                    Id = 10,
                    Text = "Which service stores objects?",
                    Type = type,
                    SelectCount = selectCount,
                    Answers =
                    [
                        new Answer { Id = 101, Text = "A", IsCorrect = true },
                        new Answer { Id = 102, Text = "B", IsCorrect = false },
                        new Answer { Id = 103, Text = "C", IsCorrect = false },
                    ],
                }
            ]);

    [Fact]
    public async Task FileReport_StoresSuggestionAsSparsePatch()
    {
        GivenSubmission(DrillSubmission(Language.EnUs, 10));
        GivenQuestion();
        _reports.Setup(r => r.Save(It.IsAny<Report>())).ReturnsAsync((Report r) => r);

        var result = await CreateService().FileReport(Request(suggestion: new SuggestionDto
        {
            QuestionText = "  Which service stores objects durably?  ",
            Answers =
            [
                new AnswerSuggestionDto { AnswerId = 101, Text = "A", IsCorrect = false },
                new AnswerSuggestionDto { AnswerId = 102, IsCorrect = true },
                new AnswerSuggestionDto { AnswerId = 103, Text = "C" }, // unchanged, dropped
            ],
        }));

        Assert.Equal(ReportOutcome.Filed, result.Outcome);
        var patch = result.Report!.Suggestion;
        Assert.NotNull(patch);
        Assert.Equal("Which service stores objects durably?", patch!.QuestionText);
        Assert.Equal([101, 102], patch.Answers.Select(a => a.AnswerId));
        // Only the fields that actually differ survive: A keeps its text, B keeps its wording.
        Assert.Null(patch.Answers[0].Text);
        Assert.False(patch.Answers[0].IsCorrect);
        Assert.Null(patch.Answers[1].Text);
        Assert.True(patch.Answers[1].IsCorrect);
    }

    [Fact]
    public async Task FileReport_StoresNullSuggestion_WhenNothingActuallyChanged()
    {
        GivenSubmission(DrillSubmission(Language.EnUs, 10));
        GivenQuestion();
        _reports.Setup(r => r.Save(It.IsAny<Report>())).ReturnsAsync((Report r) => r);

        var result = await CreateService().FileReport(Request(suggestion: new SuggestionDto
        {
            QuestionText = "Which service stores objects?",
            Answers = [new AnswerSuggestionDto { AnswerId = 101, Text = "A", IsCorrect = true }],
        }));

        Assert.Equal(ReportOutcome.Filed, result.Outcome);
        Assert.Null(result.Report!.Suggestion);
    }

    [Fact]
    public async Task FileReport_Rejects_SuggestedKeyWithWrongNumberOfCorrectAnswers()
    {
        GivenSubmission(DrillSubmission(Language.EnUs, 10));
        GivenQuestion();

        // Marking B correct without unmarking A leaves two correct answers on a single-choice.
        var result = await CreateService().FileReport(Request(suggestion: new SuggestionDto
        {
            Answers = [new AnswerSuggestionDto { AnswerId = 102, IsCorrect = true }],
        }));

        Assert.Equal(ReportOutcome.InvalidSuggestion, result.Outcome);
        _reports.Verify(r => r.Save(It.IsAny<Report>()), Times.Never);
    }

    [Fact]
    public async Task FileReport_Accepts_SuggestedKeyMatchingSelectCount()
    {
        GivenSubmission(DrillSubmission(Language.EnUs, 10));
        GivenQuestion(QuestionType.MultipleResponse, selectCount: 2);
        _reports.Setup(r => r.Save(It.IsAny<Report>())).ReturnsAsync((Report r) => r);

        var result = await CreateService().FileReport(Request(suggestion: new SuggestionDto
        {
            Answers = [new AnswerSuggestionDto { AnswerId = 102, IsCorrect = true }],
        }));

        Assert.Equal(ReportOutcome.Filed, result.Outcome);
        Assert.Single(result.Report!.Suggestion!.Answers);
    }

    [Fact]
    public async Task FileReport_Rejects_DuplicateAnswerInSuggestion()
    {
        GivenSubmission(DrillSubmission(Language.EnUs, 10));
        GivenQuestion();

        var result = await CreateService().FileReport(Request(suggestion: new SuggestionDto
        {
            Answers =
            [
                new AnswerSuggestionDto { AnswerId = 102, Text = "B prime" },
                new AnswerSuggestionDto { AnswerId = 102, Text = "B double prime" },
            ],
        }));

        Assert.Equal(ReportOutcome.InvalidSuggestion, result.Outcome);
    }
}
