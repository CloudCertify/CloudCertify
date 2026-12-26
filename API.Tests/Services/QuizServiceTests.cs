using API.Entities;
using API.Model.Request;
using API.Model.Response;
using API.Repositories;
using API.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using static API.Tests.QuizBuilder;

namespace API.Tests.Services;

public class QuizServiceTests
{
    private readonly Mock<IQuizRepository> _quizzes = new();
    private readonly Mock<IQuestionRepository> _questions = new();
    private readonly Mock<ISubmissionRepository> _submissions = new();

    public QuizServiceTests()
    {
        // Answer-commit judges correctness against the served Question (ADR 0007), so every
        // AnswerQuestion test needs the Question graph; individual tests override this.
        _questions.Setup(r => r.GetQuestionsByIds(It.IsAny<List<int>>())).ReturnsAsync(
            (List<int> ids) => ids.Select(id => Question(id, "D", correctIds: [7], wrongIds: [8])).ToList());
    }

    private QuizService CreateService() =>
        new(_quizzes.Object, _questions.Object, _submissions.Object,
            new SubmissionGrader(_questions.Object, _submissions.Object),
            NullLogger<QuizService>.Instance);

    [Fact]
    public async Task GetQuizById_ReturnsNull_WhenQuizMissing()
    {
        _quizzes.Setup(r => r.GetCountedQuiz(99)).ReturnsAsync((CountedQuiz?)null);

        var result = await CreateService().GetQuizById(99);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetQuizById_ListsTheWholeQuizMixFirst()
    {
        // The Mix drill is seeded last on an existing catalog, so its Id is the highest; it is
        // still the main way to practice and leads the list (ADR 0013).
        var quiz = new Quiz
        {
            Id = 7, Title = "AWS CLF-C02", Slug = "CLF-C02", IsAvailable = true,
            Drills =
            [
                new Drill { Id = 1, QuizId = 7, Title = "Domain A", Domain = "A", DrawRule = DrawRule.DrillMix, Slug = "a" },
                new Drill { Id = 2, QuizId = 7, Title = "Mistakes", DrawRule = DrawRule.Mistakes, Slug = "m" },
                new Drill { Id = 3, QuizId = 7, Title = "Domain B", Domain = "B", DrawRule = DrawRule.DrillMix, Slug = "b" },
                new Drill { Id = 4, QuizId = 7, Title = "Mix", DrawRule = DrawRule.DrillMix, Slug = "mix" },
            ],
        };
        _quizzes.Setup(r => r.GetCountedQuiz(7)).ReturnsAsync(new CountedQuiz(quiz, 596));

        var result = await CreateService().GetQuizById(7);

        Assert.Equal([4, 1, 2, 3], result!.Drills!.Select(d => d.Id));
        Assert.Equal("CLF-C02", result.Slug);
        Assert.Equal(596, result.QuestionCount);
    }

    [Fact]
    public async Task GetQuizzes_ReportsEachBankSize()
    {
        _quizzes.Setup(r => r.GetQuizzes()).ReturnsAsync(
            [new CountedQuiz(new Quiz { Id = 1 }, 596), new CountedQuiz(new Quiz { Id = 2 }, 0)]);

        var listed = await CreateService().GetQuizzes();

        Assert.Equal([(1, 596), (2, 0)], listed.Select(q => (q.Id, q.QuestionCount)));
    }

    [Fact]
    public async Task StartQuiz_ReturnsNull_WhenQuizMissing()
    {
        _quizzes.Setup(r => r.GetQuizById(It.IsAny<int>())).ReturnsAsync((Quiz?)null);

        var result = await CreateService().StartQuiz(1, "user@example.com", null);

        Assert.Null(result);
        _submissions.Verify(r => r.Create(It.IsAny<Submission>()), Times.Never);
    }

    [Fact]
    public async Task StartQuiz_Throws_WhenQuizUnavailable()
    {
        var quiz = new Quiz { Id = 1, IsAvailable = false };
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(quiz);

        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartQuiz(1, "user@example.com", null));
        _submissions.Verify(r => r.Create(It.IsAny<Submission>()), Times.Never);
    }

    [Fact]
    public async Task StartQuiz_CreatesSubmission_AndReturnsDetail_WhenAvailable()
    {
        // Start-path invariant: a full-Quiz start is always Exam and never references a Drill, so
        // an adaptive or immediate-feedback exam is unreachable (ADR 0010).
        var quiz = new Quiz
        {
            Id = 1, Title = "Quiz", Slug = "q", IsAvailable = true
        };
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(quiz);
        _questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync([Question(100, "D", correctIds: [1], wrongIds: [2])]);

        var result = await CreateService().StartQuiz(1, "user@example.com", null);

        Assert.NotNull(result);
        _submissions.Verify(r => r.Create(It.Is<Submission>(s =>
            s.QuizId == 1 && s.Email == "user@example.com" && !s.Finished &&
            s.Mode == Mode.Exam && s.DrillId == null && s.DrawRule == null && s.Language == Language.EnUs &&
            s.ServedQuestionIds.SequenceEqual(new[] { 100 }))), Times.Once);
    }

    [Fact]
    public async Task AnswerQuestion_Throws_WhenSubmissionIsPractice()
    {
        // Mode is the gate, not the absence of a Drill: a Practice Recorded Answer is committed
        // at Check and immutable, so it must not be revisable here (ADR 0002, ADR 0010).
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Mode = Mode.Practice, ServedQuestionIds = [100]
        });

        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnswerQuestion(1, 5, 100, [7]));
        _submissions.Verify(r => r.SaveAnswer(It.IsAny<RecordedAnswer>()), Times.Never);
    }

    [Fact]
    public async Task StartQuiz_OwnsSubmissionByUser_AndDropsEmail_WhenLoggedIn()
    {
        var quiz = new Quiz
        {
            Id = 1, Title = "Quiz", Slug = "q", IsAvailable = true
        };
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(quiz);
        _questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync([Question(100, "D", correctIds: [1], wrongIds: [2])]);

        // A token-derived userId wins: any body email is ignored, not stored (ADR 0003).
        await CreateService().StartQuiz(1, "stale@client.com", userId: 42);

        _submissions.Verify(r => r.Create(It.Is<Submission>(s =>
            s.UserId == 42 && s.Email == null)), Times.Once);
    }

    [Fact]
    public async Task StartQuiz_Throws_WhenNoEmailAndNoUser()
    {
        // A blank email is no identity either.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService().StartQuiz(1, email: "   ", userId: null));

        Assert.Contains("identity", error.Message);
        _submissions.Verify(r => r.Create(It.IsAny<Submission>()), Times.Never);
    }

    [Fact]
    public async Task StartQuiz_ServesFixedCount_WhenMinEqualsMax()
    {
        // A fixed exam (Min == Max == 2) must serve exactly that many, never the whole bank.
        var quiz = AvailableQuizWithQuestions(min: 2, max: 2, bankSize: 5);
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(quiz);

        var served = await CaptureServedCount();

        Assert.Equal(2, served);
    }

    private Quiz AvailableQuizWithQuestions(int min, int max, int bankSize)
    {
        var bank = Enumerable.Range(1, bankSize)
            .Select(i => Question(i, "D", correctIds: [i * 10], wrongIds: [i * 10 + 1]))
            .ToList();
        _questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync(bank);
        return new Quiz
        {
            Id = 1, Title = "Quiz", Slug = "q", IsAvailable = true,
            MinQuestions = min, MaxQuestions = max
        };
    }

    private async Task<int> CaptureServedCount()
    {
        Submission? captured = null;
        _submissions.Setup(r => r.Create(It.IsAny<Submission>()))
            .Callback<Submission>(s => captured = s)
            .ReturnsAsync((Submission s) => s);

        await CreateService().StartQuiz(1, "user@example.com", null);

        Assert.NotNull(captured);
        return captured!.ServedQuestionIds.Count;
    }

    [Fact]
    public async Task StartQuiz_ServesPtContent_FallingBackToEnPerField_AndPersistsLanguage()
    {
        var question = Question(100, "D", correctIds: [1], wrongIds: [2]);
        question.Text = "What is EC2?";
        question.TextPt = "O que é EC2?";
        question.Answers.First().Text = "A server";
        question.Answers.First().TextPt = "Um servidor";
        question.Answers.Last().Text = "A bucket"; // no TextPt
        var quiz = new Quiz { Id = 1, Title = "Quiz", Slug = "q", IsAvailable = true };
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(quiz);
        _questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync([question]);

        var result = await CreateService().StartQuiz(1, "u@e.com", null, Language.PtBr);

        var served = Assert.Single(result!.Questions);
        Assert.Equal("O que é EC2?", served.Text);
        Assert.Equal(["A bucket", "Um servidor"], served.Answers.Select(a => a.Text).Order());
        _submissions.Verify(r => r.Create(It.Is<Submission>(s => s.Language == Language.PtBr)), Times.Once);
    }

    [Fact]
    public async Task AnswerQuestion_StampsEachRevision_WithItsOwnVerdictAndConfidence()
    {
        // Revising before Submit re-judges and re-rates the answer that now stands, and nothing
        // is told to the visitor (ADR 0006 + 0007).
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Email = "u@e.com", Mode = Mode.Exam, ServedQuestionIds = [100],
            RecordedAnswers = [Recorded(100, 8)]
        });
        var service = CreateService();

        await service.AnswerQuestion(1, 5, 100, [8], Confidence.Guess);
        await service.AnswerQuestion(1, 5, 100, [7]);

        _submissions.Verify(r => r.SaveAnswer(It.Is<RecordedAnswer>(a =>
            a.SubmissionId == 5 && a.QuestionId == 100 && a.SelectedAnswerIds.SequenceEqual(new[] { 8 }) &&
            a.IsCorrect == false && a.Confidence == Confidence.Guess)), Times.Once);
        _submissions.Verify(r => r.SaveAnswer(It.Is<RecordedAnswer>(a =>
            a.SubmissionId == 5 && a.QuestionId == 100 && a.SelectedAnswerIds.SequenceEqual(new[] { 7 }) &&
            a.IsCorrect == true && a.Confidence == null)), Times.Once);
    }

    [Fact]
    public async Task AnswerQuestion_Throws_WhenQuestionWasNotServed()
    {
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Email = "u@e.com", Mode = Mode.Exam, ServedQuestionIds = [100]
        });
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnswerQuestion(1, 5, 999, [7]));
        _submissions.Verify(r => r.SaveAnswer(It.IsAny<RecordedAnswer>()), Times.Never);
    }

    [Fact]
    public async Task AnswerQuestion_Throws_WhenSubmissionAlreadyFinished()
    {
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission
        {
            Id = 5, QuizId = 1, Email = "u@e.com", Mode = Mode.Exam, ServedQuestionIds = [100], Finished = true, Score = 720
        });
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnswerQuestion(1, 5, 100, [7]));
        _submissions.Verify(r => r.SaveAnswer(It.IsAny<RecordedAnswer>()), Times.Never);
    }

    [Fact]
    public async Task AnswerQuestion_Throws_WhenSubmissionMissing()
    {
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync((Submission?)null);
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnswerQuestion(1, 5, 100, [7]));
        _submissions.Verify(r => r.SaveAnswer(It.IsAny<RecordedAnswer>()), Times.Never);
    }

    [Fact]
    public async Task SubmitQuiz_Throws_WhenSubmissionMissing()
    {
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(new Quiz { Id = 1, Slug = "SAA-C03" });
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync((Submission?)null);

        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SubmitQuiz(1, 5));
    }

    [Fact]
    public async Task SubmitQuiz_Throws_WhenQuizMissing()
    {
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(new Submission { Id = 5, QuizId = 1, Email = "u@e.com" });
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync((Quiz?)null);

        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SubmitQuiz(1, 5));
    }

    [Fact]
    public async Task SubmitQuiz_FinishesTheLoadedSubmission_OnItsQuizsExamWeighting()
    {
        // Right on 30% + 26% + half of 24%: 100 + 0.68 * 900 = 712, a pass at the flat 700 and
        // a fail at SAA-C03's published 720.
        string[] domains =
        [
            "Design Secure Architectures", "Design Resilient Architectures",
            "Design High-Performing Architectures", "Design High-Performing Architectures",
            "Design Cost-Optimized Architectures",
        ];
        var served = domains.Select((d, i) => Question(100 + i, d, correctIds: [1], wrongIds: [2])).ToList();
        var submission = new Submission
        {
            Id = 5, QuizId = 1, Email = "u@e.com", Mode = Mode.Exam,
            ServedQuestionIds = served.Select(q => q.Id).ToList(),
            RecordedAnswers = served.Select((q, i) => i < 3 ? Stamped(q.Id, true, 1) : Stamped(q.Id, false, 2)).ToList()
        };
        _submissions.Setup(r => r.GetById(5)).ReturnsAsync(submission);
        _quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(new Quiz { Id = 1, Slug = "SAA-C03" });
        _questions.Setup(r => r.GetQuestionsByIds(It.IsAny<List<int>>())).ReturnsAsync(served);

        var response = await CreateService().SubmitQuiz(1, 5);

        Assert.Equal((712, false, 720), (response.ScaledScore, response.Passed, response.PassingScore));
        Assert.Equal(4, response.DomainBreakdown.Count);
        _submissions.Verify(r => r.GetById(5), Times.Once);
        _submissions.Verify(r => r.Update(It.Is<Submission>(s => s.Id == 5 && s.Finished && s.Score == 712)), Times.Once);
    }
}
