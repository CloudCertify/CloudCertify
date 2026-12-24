using API.Dto;
using API.Entities;
using API.Repositories;
using API.Services;
using Moq;

namespace API.Tests.Services;

/// <summary>
/// Progress read model: Standing, trend, delta, and the 5-seen lead floor
/// (issues #61 / #73). Built from finished Submissions the way OutcomeSnapshot is.
/// </summary>
public class ProgressServiceTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Question Q(int id, string domain) => new() { Id = id, QuizId = 1, Domain = domain };

    private static readonly Question[] Bank =
    [
        Q(1, "Cloud Concepts"), Q(2, "Cloud Concepts"), Q(3, "Cloud Concepts"),
        Q(4, "Cloud Concepts"), Q(5, "Cloud Concepts"), Q(6, "Cloud Concepts"),
        Q(10, "Security"), Q(11, "Security"), Q(12, "Security"),
        Q(13, "Security"), Q(14, "Security"), Q(15, "Security"),
        Q(20, "Billing"), Q(21, "Billing"), Q(22, "Billing"), Q(23, "Billing"), Q(24, "Billing"),
    ];

    private static Submission Attempt(
        int id, DateTime at, Mode mode, params (int QuestionId, bool? Correct)[] answers) =>
        new()
        {
            Id = id,
            QuizId = 1,
            UserId = 7,
            Finished = true,
            Mode = mode,
            CreatedAt = at,
            ServedQuestionIds = answers.Select(a => a.QuestionId).ToList(),
            RecordedAnswers = answers
                .Select(a => new RecordedAnswer { QuestionId = a.QuestionId, IsCorrect = a.Correct })
                .ToList(),
        };

    private static Submission Drill(int id, DateTime at, params (int QuestionId, bool? Correct)[] answers) =>
        Attempt(id, at, Mode.Practice, answers);

    private static Submission Exam(int id, DateTime at, params (int QuestionId, bool? Correct)[] answers) =>
        Attempt(id, at, Mode.Exam, answers);

    private static DomainStandingDto Domain(ProgressDto progress, string name) =>
        Assert.Single(progress.Domains, d => d.Name == name);

    [Fact]
    public void SecondExam_SetsDeltaVersusPreviousExamStanding()
    {
        var first = Exam(1, T0,
            (1, true), (2, false), (3, false), (4, false), (5, false));
        var second = Exam(2, T0.AddDays(1),
            (1, true), (2, true), (3, true), (4, true), (5, false));

        var progress = ProgressService.Build([first, second], Bank, T0.AddDays(1));

        Assert.Equal(2, progress.FinishedExams);
        Assert.Equal(80, Domain(progress, "Cloud Concepts").Standing);
        Assert.Equal(60, Domain(progress, "Cloud Concepts").Delta);
        Assert.Equal(2, progress.Trend.Count);
        Assert.Equal(1, progress.Trend[0].SubmissionId);
        Assert.Equal(20, progress.Trend[0].Percent);
        Assert.Equal(2, progress.Trend[1].SubmissionId);
        Assert.Equal(80, progress.Trend[1].Percent);
    }

    [Fact]
    public void UnfinishedAttempt_ContributesNothing()
    {
        var abandoned = Attempt(1, T0, Mode.Practice, (1, true), (2, true));
        abandoned.Finished = false;

        var progress = ProgressService.Build([abandoned], Bank, T0);

        Assert.Equal(0, progress.FinishedDrills);
        Assert.Empty(progress.Domains);
        Assert.Null(progress.Lead);
    }

    [Fact]
    public void Lead_IsTheWeakestDomain_WithFiveSeen()
    {
        // Security is weaker still, but on four Questions it is not evidence yet.
        var progress = ProgressService.Build(
        [
            Drill(1, T0,
                (1, true), (2, true), (3, true), (4, true), (5, true),
                (20, true), (21, true), (22, false), (23, false), (24, false),
                (10, false), (11, false), (12, false), (13, false)),
        ], Bank, T0);

        Assert.Equal(100, Domain(progress, "Cloud Concepts").Standing);
        Assert.Equal(40, Domain(progress, "Billing").Standing);
        Assert.Equal((0, 4), (Domain(progress, "Security").Standing, Domain(progress, "Security").Seen));
        Assert.Equal("Billing", progress.Lead);
    }

    [Fact]
    public void Lead_TieOnStanding_PrefersMoreSeen_ThenName()
    {
        // All at 0%. Billing leads by name but has fewer seen; Security ties Cloud Concepts at 6.
        var progress = ProgressService.Build(
        [
            Drill(1, T0,
                (1, false), (2, false), (3, false), (4, false), (5, false), (6, false),
                (10, false), (11, false), (12, false), (13, false), (14, false), (15, false),
                (20, false), (21, false), (22, false), (23, false), (24, false)),
        ], Bank, T0);

        Assert.Equal(6, Domain(progress, "Security").Seen);
        Assert.Equal(5, Domain(progress, "Billing").Seen);
        Assert.Equal("Cloud Concepts", progress.Lead);
    }

    [Fact]
    public void Trend_KeepsNewestTenExams_Chronological()
    {
        var exams = Enumerable.Range(1, 12)
            .Select(i => Exam(i, T0.AddDays(i), (1, i % 2 == 0)))
            .ToList();

        var progress = ProgressService.Build(exams, Bank, T0.AddDays(12));

        Assert.Equal(12, progress.FinishedExams);
        Assert.Equal(10, progress.Trend.Count);
        Assert.Equal(3, progress.Trend[0].SubmissionId);
        Assert.Equal(12, progress.Trend[^1].SubmissionId);
    }

    [Fact]
    public async Task ListQuizzes_OnlyThoseWithAFinishedSubmission()
    {
        var submissions = new Mock<ISubmissionRepository>();
        submissions.Setup(r => r.GetByUserId(7)).ReturnsAsync(
        [
            new Submission { Id = 1, QuizId = 10, UserId = 7, Finished = true, Mode = Mode.Practice },
            new Submission { Id = 2, QuizId = 11, UserId = 7, Finished = false, Mode = Mode.Exam },
        ]);
        var quizzes = new Mock<IQuizRepository>();
        quizzes.Setup(r => r.GetQuizzes()).ReturnsAsync(
        [
            new Quiz { Id = 10, Title = "CLF", Description = "", IconName = "aws", Slug = "clf" },
            new Quiz { Id = 11, Title = "SAA", Description = "", IconName = "aws", Slug = "saa" },
        ]);

        var listed = await new ProgressService(
                submissions.Object, new Mock<IQuestionRepository>().Object, quizzes.Object, TimeProvider.System)
            .ListQuizzes(7);

        var quiz = Assert.Single(listed);
        Assert.Equal(10, quiz.Id);
        Assert.Equal("clf", quiz.Slug);
    }

    [Fact]
    public void PerfectMistakesAttempt_LeavesStandingAndDeltaUnchanged_AndStillCountsAsAFinishedDrill()
    {
        var prior = Drill(1, T0,
            (1, true), (2, true), (3, true), (4, true), (5, false));
        prior.DrawRule = DrawRule.DrillMix;
        var review = Drill(2, T0.AddMinutes(1), (5, true));
        review.DrawRule = DrawRule.Mistakes;

        var progress = ProgressService.Build([prior, review], Bank, T0.AddMinutes(1));

        Assert.Equal(80, Domain(progress, "Cloud Concepts").Standing);
        Assert.Null(Domain(progress, "Cloud Concepts").Delta);
        Assert.Equal(2, progress.FinishedDrills);
    }

    [Fact]
    public async Task Standing_IsMeanRecall_AndFallsWhenTheClockMovesWithNoAttempts()
    {
        // Q1 proved twice (half-life 3 days), Q2 proved once (1 day), Q3 missed.
        List<Submission> history =
        [
            Drill(1, T0, (1, true), (2, false), (3, false)),
            Drill(2, T0.AddDays(1), (1, true), (2, true), (3, false)),
        ];

        var submissions = new Mock<ISubmissionRepository>();
        submissions.Setup(r => r.GetFinishedByUserAndQuiz(7, 1)).ReturnsAsync(history);
        var questions = new Mock<IQuestionRepository>();
        questions.Setup(r => r.GetQuestionsByQuizId(1)).ReturnsAsync(Bank.ToList());
        var quizzes = new Mock<IQuizRepository>();
        quizzes.Setup(r => r.GetQuizById(1)).ReturnsAsync(new Quiz { Id = 1, Slug = "clf" });
        Task<ProgressDto?> ReadAt(DateTime now) =>
            new ProgressService(submissions.Object, questions.Object, quizzes.Object, new FixedClock(now)).Get(7, 1);

        var fresh = await ReadAt(T0.AddDays(1));
        var later = await ReadAt(T0.AddDays(4));

        Assert.Equal(67, Domain(fresh!, "Cloud Concepts").Standing);  // (1 + 1 + 0) / 3
        Assert.Equal(21, Domain(later!, "Cloud Concepts").Standing);  // (0.5 + 0.125 + 0) / 3
        Assert.Equal(3, Domain(later!, "Cloud Concepts").Seen);
    }
}
