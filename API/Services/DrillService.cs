using API.Dto;
using API.Entities;
using API.Model.Request;
using API.Model.Response;
using API.Repositories;
using API.Services.Drills;
using API.Services.Grading;

namespace API.Services;

/// <summary>
/// The Practice start path and the behaviours that follow from it — Check, and the 0-100
/// grade. A Drill is a named selector: it picks the Questions, it does not decide how the
/// attempt behaves. That is <see cref="Mode"/> (ADR 0010).
/// </summary>
public class DrillService
{
    public DrillService(IDrillRepository drillRepository, IQuizRepository quizRepository, IQuestionRepository questionRepository, ISubmissionRepository submissionRepository, SubmissionGrader submissionGrader, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _drillRepository = drillRepository;
        _quizRepository = quizRepository;
        _questionRepository = questionRepository;
        _submissionRepository = submissionRepository;
        _submissionGrader = submissionGrader;
    }

    private readonly IDrillRepository _drillRepository;
    private readonly IQuizRepository _quizRepository;
    private readonly IQuestionRepository _questionRepository;
    private readonly ISubmissionRepository _submissionRepository;
    private readonly SubmissionGrader _submissionGrader;
    private readonly TimeProvider _timeProvider;

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<List<DrillDto>> GetDrillsByQuizId(int quizId)
    {
        var drills = await _drillRepository.GetDrillsByQuizId(quizId);
        return DrillListing.Ordered(drills).Select(MapDrillToDto).ToList();
    }

    /// <summary>
    /// Starts a Drill attempt for a logged-in User (userId) or anonymous visitor (email) —
    /// exactly one (ADR 0003).
    /// </summary>
    /// <remarks>
    /// A logged-in User's drill is drawn to the Drill Mix from their own Outcomes; an anonymous
    /// visitor gets an empty <see cref="OutcomeSnapshot"/>, which the same draw turns into today's
    /// uniform random 15 — signing in is what makes the drill adaptive (ADR 0008). A Mistakes
    /// Drill draws its own way and refuses to start for an anonymous visitor or an empty union
    /// (ADR 0011).
    /// </remarks>
    /// <exception cref="MistakesNotStartableException">
    /// The Drill is Mistakes and the visitor is anonymous, or has nothing to review.
    /// </exception>
    public async Task<DrillDetailDto?> StartDrill(int quizId, int drillId, string? email, int? userId, Language language = Language.EnUs)
    {
        AttemptIdentity.EnsureValid(email, userId);
        var drill = await _drillRepository.GetDrillById(drillId);

        if (drill == null || drill.QuizId != quizId)
        {
            return null;
        }

        if (!drill.IsAvailable)
        {
            throw new AttemptRefusedException(StatusCodes.Status409Conflict, $"Drill {drillId} is not available");
        }

        // The Drill's scope: its Domain's Questions, or the whole parent Quiz when Domain is
        // null (ADR 0010). Everything downstream — the Outcome snapshot and the draw — reads
        // this one pool, so a cross-Domain Drill needs no special case.
        var quizQuestions = await _questionRepository.GetQuestionsByQuizId(quizId);
        var scope = drill.Domain == null
            ? quizQuestions.ToList()
            : quizQuestions.Where(q => q.Domain == drill.Domain).ToList();

        List<Question> drillQuestions;
        // Mistakes is one bucket, so it reports no composition — the served count is the whole
        // story, and a per-seat line would be a lie on it (ADR 0011).
        DrillCompositionDto? composition = null;

        if (drill.DrawRule == DrawRule.Mistakes)
        {
            drillQuestions = await DrawMistakes(drill, scope, quizId, userId);
        }
        else
        {
            var snapshot = await MixSnapshot(scope, quizId, userId);
            drillQuestions = DrillMix.Draw(scope, snapshot);
            // Anonymous drills carry no composition: there is nothing adaptive to report, and the
            // absence is what the web app shows the sign-in pitch for.
            composition = userId == null ? null : Compose(drillQuestions, snapshot);
        }

        var submission = new Submission
        {
            Email = userId == null ? email : null,
            UserId = userId,
            QuizId = quizId,
            // Start-path invariant: a drill start is Practice with exactly one Drill (ADR 0010).
            DrillId = drillId,
            Mode = Mode.Practice,
            // Snapshot, not a join: a later reseed must not rewrite what this attempt meant (#84).
            DrawRule = drill.DrawRule,
            Finished = false,
            ServedQuestionIds = drillQuestions.Select(q => q.Id).ToList(),
            Language = language,
        };

        await _submissionRepository.Create(submission);

        return new DrillDetailDto
        {
            Id = drill.Id,
            Title = drill.Title,
            Domain = drill.Domain,
            DrawRule = drill.DrawRule,
            Slug = drill.Slug,
            CreatedAt = drill.CreatedAt,
            SubmissionId = submission.Id,
            Composition = composition,
            Questions = drillQuestions.Select(q => new QuestionDto
            {
                Id = q.Id,
                Text = LocalizedContent.Text(q, language),
                Images = q.Images,
                Type = q.Type,
                SelectCount = q.SelectCount,
                Difficulty = q.Difficulty,
                Answers = q.Answers.OrderBy(a => Guid.NewGuid()).Select(a => AnswerMapper.ToDto(a, language)).ToList()
            }).ToList()
        };
    }

    /// <summary>
    /// Commits one Question's answer (a Check) and returns instant feedback. Records an immutable
    /// Recorded Answer; rejects a Submission for the wrong quiz/drill, an already-finished one, and
    /// a Question that was never served. Repeating a Check returns the stored verdict and stored
    /// selection and ignores the new one, so a lost response can be asked for again. Practice only
    /// (ADR 0002, ADR 0010): an Exam attempt never reveals per-Question correctness.
    /// </summary>
    public async Task<CheckAnswerResponseDto> CheckAnswer(int quizId, int drillId, int submissionId, int questionId, List<int> answerIds, int? callerUserId)
    {
        var submission = await _submissionRepository.GetById(submissionId);

        if (submission == null)
        {
            throw new AttemptRefusedException(StatusCodes.Status404NotFound, $"Submission {submissionId} not found");
        }

        SubmissionGrader.EnsureBelongsTo(submission, quizId, drillId, callerUserId);
        SubmissionGrader.EnsureMode(submission, Mode.Practice);
        SubmissionGrader.EnsureServed(submission, questionId);

        var recorded = submission.RecordedAnswers.FirstOrDefault(r => r.QuestionId == questionId);
        if (recorded == null)
        {
            SubmissionGrader.EnsureNotFinished(submission);
        }

        var question = (await _questionRepository.GetQuestionsByIds(new List<int> { questionId })).FirstOrDefault();

        if (question == null)
        {
            throw new InvalidOperationException($"Question {questionId} not found for submission {submissionId}");
        }

        // Judged once, here: the verdict the visitor is shown is the verdict that is stored, and
        // it is never re-judged against a later answer key (ADR 0007).
        recorded ??= await _submissionRepository.RecordAnswer(new RecordedAnswer
        {
            SubmissionId = submissionId,
            QuestionId = questionId,
            SelectedAnswerIds = answerIds,
            IsCorrect = QuestionCorrectness.IsCorrect(question, answerIds),
        });

        return new CheckAnswerResponseDto
        {
            // An answer from before stamping has no verdict; grading counts it as wrong too (ADR 0007).
            IsCorrect = recorded.IsCorrect == true,
            CorrectAnswerIds = question.Answers.Where(a => a.IsCorrect).Select(a => a.Id).ToList(),
            SelectedAnswerIds = recorded.SelectedAnswerIds,
            // The Submission's stored Language, not the current request header (ADR 0004).
            Explanation = LocalizedContent.Explanation(question, submission.Language),
        };
    }

    /// <summary>
    /// Finishes a Drill attempt through the shared grader, which scores Practice as a 0-100
    /// percentage over the served set from the verdicts stamped at Check, so unchecked served
    /// Questions count as wrong (ADR 0001, ADR 0007) and the Submission is marked Finished. The
    /// guards and grading stay in the shared grader so Exam and Practice cannot diverge (issue #12).
    /// </summary>
    public async Task<SubmitQuizResponseDto> FinishDrill(int quizId, int drillId, int submissionId, int? callerUserId)
    {
        var quiz = await _quizRepository.GetQuizById(quizId)
            ?? throw new AttemptRefusedException(StatusCodes.Status404NotFound, $"Quiz {quizId} not found");
        var submission = await _submissionRepository.GetById(submissionId)
            ?? throw new AttemptRefusedException(StatusCodes.Status404NotFound, $"Submission {submissionId} not found");

        return await _submissionGrader.Finish(submission, quiz, Mode.Practice, callerUserId, drillId);
    }

    /// <summary>
    /// The evidence the Drill Mix draws on: an anonymous visitor has none, which the same draw
    /// turns into a uniform random 15 with no special case (ADR 0008).
    /// </summary>
    private async Task<OutcomeSnapshot> MixSnapshot(List<Question> scope, int quizId, int? userId) =>
        userId == null
            ? OutcomeSnapshot.Empty
            : OutcomeSnapshot.Build(
                await _submissionRepository.GetFinishedByUserAndQuiz(userId.Value, quizId),
                scope.Select(q => q.Id).ToHashSet(),
                Now);

    /// <summary>
    /// The review draw, plus the two gates that come with it: anonymous is locked, and an empty
    /// union does not start rather than pad itself up to length (ADR 0011).
    /// </summary>
    private async Task<List<Question>> DrawMistakes(Drill drill, List<Question> scope, int quizId, int? userId)
    {
        if (userId == null)
        {
            throw new MistakesNotStartableException(MistakesGate.SignInRequired);
        }

        var snapshot = MistakesSnapshot.Build(
            await _submissionRepository.GetFinishedByUserAndQuiz(userId.Value, quizId),
            scope.Select(q => q.Id).ToHashSet(),
            drill.Id,
            Now);

        var drawn = MistakesDraw.Draw(scope, snapshot);

        return drawn.Count > 0 ? drawn : throw new MistakesNotStartableException(MistakesGate.NothingToReview);
    }

    /// <summary>
    /// Counts the served Questions by what they were <em>going in</em>, so the visitor is told
    /// what the draw did for them before they answer anything. A Due Question is still Mastered as
    /// an Outcome; it is split out here because it is the review the draw is owed (ADR 0013).
    /// </summary>
    private static DrillCompositionDto Compose(IReadOnlyList<Question> drill, OutcomeSnapshot snapshot)
    {
        int Count(Func<int, bool> match) => drill.Count(q => match(q.Id));

        return new DrillCompositionDto
        {
            Missed = Count(id => snapshot.OutcomeOf(id) == Outcome.Missed),
            Due = Count(snapshot.IsDue),
            Unseen = Count(id => snapshot.OutcomeOf(id) == Outcome.Unseen),
            Mastered = Count(id => snapshot.OutcomeOf(id) == Outcome.Mastered && !snapshot.IsDue(id)),
        };
    }

    private static DrillDto MapDrillToDto(Drill sq)
    {
        return new DrillDto
        {
            Id = sq.Id,
            Title = sq.Title,
            Domain = sq.Domain,
            DrawRule = sq.DrawRule,
            Slug = sq.Slug,
            IsAvailable = sq.IsAvailable
        };
    }
}
