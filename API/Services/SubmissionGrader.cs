using API.Entities;
using API.Model.Response;
using API.Repositories;
using API.Services.Grading;

namespace API.Services;

/// <summary>
/// Single grade-and-finish flow shared by the Exam and Practice submit paths. Callers load the
/// Submission once and hand it over; this owns the lifecycle guards (ownership, Mode, finished)
/// so the two paths cannot drift apart and repeating a finish can never overwrite the Score
/// (issue #12). Correctness is read from the stamps, never the live answer key (ADR 0007).
/// </summary>
public class SubmissionGrader
{
    public SubmissionGrader(IQuestionRepository questionRepository, ISubmissionRepository submissionRepository)
    {
        _questionRepository = questionRepository;
        _submissionRepository = submissionRepository;
    }

    private readonly IQuestionRepository _questionRepository;
    private readonly ISubmissionRepository _submissionRepository;

    /// <summary>
    /// Finishes a loaded Submission: applies the lifecycle guards (ownership, Mode), grades
    /// its served set from the verdicts stamped on its Recorded Answers
    /// (ADR 0007), stores the Score and marks it finished. <paramref name="mode"/> is the path the
    /// Submission arrived on; <paramref name="drillId"/> is null for an Exam. An already finished
    /// Submission is only read: the same result comes back with its stored Score, so a lost
    /// response can be asked for again.
    /// </summary>
    /// <example><c>await grader.Finish(submission, quiz, Mode.Practice, callerUserId: 42, drillId: 2);</c></example>
    public async Task<SubmitQuizResponseDto> Finish(Submission submission, Quiz quiz, Mode mode, int? callerUserId, int? drillId = null)
    {
        EnsureBelongsTo(submission, quiz.Id, drillId, callerUserId);
        EnsureMode(submission, mode);

        // Grade against the question set served at start, not whatever the client echoes back:
        // an unanswered served question stays in the denominator and counts as wrong (issue #11).
        var questions = await _questionRepository.GetQuestionsByIds(submission.ServedQuestionIds);
        var served = ServedVerdict.ForEach(submission, questions);

        var grading = ScoringRules.For(mode, quiz)
            .Score(served.Select(v => new GradedQuestion(v.Question.Domain, v.IsCorrect)).ToList());

        if (submission.Finished)
        {
            // The stored Score is the result, even where the attempt would score differently now:
            // graded before the stamp counted (ADR 0007), or a served Question deleted since.
            grading = grading with
            {
                ScaledScore = submission.Score,
                Passed = submission.Score >= grading.PassingScore,
            };
        }
        else
        {
            submission.Score = grading.ScaledScore;
            submission.Finished = true;
            await _submissionRepository.Update(submission);
        }

        return ToResponse(grading, served, submission.Language);
    }

    /// <summary>One served Question and its Recorded Answer, null when it was never answered.</summary>
    private record ServedVerdict(Question Question, RecordedAnswer? Recorded)
    {
        /// <summary>
        /// The one definition of correct for grading: the stamp. No Recorded Answer (ADR 0001) or a
        /// null stamp (answers committed before stamping shipped) counts as wrong, as the Outcome
        /// fold already reads it.
        /// </summary>
        public bool IsCorrect => Recorded?.IsCorrect == true;

        public Confidence? Confidence => Recorded?.Confidence;

        /// <summary>
        /// In served order, which the results' numbering, replay strip and longest run all read.
        /// The repository promises no order. A Question deleted by a reseed since is skipped.
        /// </summary>
        public static List<ServedVerdict> ForEach(Submission submission, List<Question> questions)
        {
            var byId = questions.ToDictionary(q => q.Id);
            var recorded = submission.RecordedAnswers.ToDictionary(r => r.QuestionId);
            return submission.ServedQuestionIds
                .Where(byId.ContainsKey)
                .Select(id => new ServedVerdict(byId[id], recorded.GetValueOrDefault(id)))
                .ToList();
        }
    }

    private static SubmitQuizResponseDto ToResponse(GradingResult grading, List<ServedVerdict> served, Language language)
    {
        // Confidence is read back off the persisted Recorded Answers, never off the request:
        // the attempt is the source of truth for what was rated (ADR 0006). Unrated answers
        // fall through both counts.
        return new SubmitQuizResponseDto
        {
            Score = grading.ScaledScore,
            TotalQuestions = grading.TotalQuestions,
            CorrectCount = grading.CorrectCount,
            ScaledScore = grading.ScaledScore,
            Passed = grading.Passed,
            PassingScore = grading.PassingScore,
            LuckyGuessCount = served.Count(v => v is { Confidence: Confidence.Guess, IsCorrect: true }),
            MisconceptionCount = served.Count(v => v is { Confidence: Confidence.Confident, IsCorrect: false }),
            DomainBreakdown = grading.DomainBreakdown,
            Questions = served.Select(v => ToResultQuestion(v, language)).ToList()
        };
    }

    private static QuizResultQuestionDto ToResultQuestion(ServedVerdict served, Language language)
    {
        var (question, recorded) = served;
        var selected = recorded?.SelectedAnswerIds ?? [];

        // Result content follows the Submission's stored Language, never the current request
        // header, so an attempt is never mixed-language (ADR 0004).
        return new QuizResultQuestionDto
        {
            Id = question.Id,
            Text = LocalizedContent.Text(question, language),
            Type = question.Type,
            Domain = question.Domain,
            Concepts = question.Concepts,
            ServiceCategory = question.ServiceCategory,
            Services = question.Services,
            Explanation = LocalizedContent.Explanation(question, language),
            Confidence = served.Confidence,
            IsCorrect = served.IsCorrect,
            Answers = question.Answers
                .Select(a => AnswerMapper.ToResultDto(a, selected.Contains(a.Id), language))
                .ToList()
        };
    }

    /// <summary>
    /// Rejects a caller who is not the Submission's User, then a Submission addressed to the wrong
    /// quiz/drill, so a Submission id from one attempt cannot be replayed against another (issue
    /// #12). Shared by Answer, Check, Submit and Finish so the ownership rule has one definition.
    /// </summary>
    /// <remarks>
    /// A Submission with a User answers only to that User, with one exception: Claiming also stamps
    /// UserId on attempts still running in a tab that has no token, so until it is finished a
    /// Claimed one stays addressed by id. Email is what marks it, since Claiming keeps it. Once
    /// finished it is its User's history. Call this before anything sets Finished (ADR 0003).
    /// 403 and never 401: the web app drops its session on a 401.
    /// </remarks>
    /// <example><c>SubmissionGrader.EnsureBelongsTo(submission, quizId, drillId, callerUserId: 42);</c></example>
    public static void EnsureBelongsTo(Submission submission, int expectedQuizId, int? expectedDrillId, int? callerUserId)
    {
        var stillRunningClaimed = submission.Email != null && !submission.Finished;
        if (submission.UserId != null && submission.UserId != callerUserId && !stillRunningClaimed)
        {
            throw new AttemptRefusedException(StatusCodes.Status403Forbidden,
                $"Submission {submission.Id} belongs to a User; expected that User's token");
        }

        if (submission.QuizId == expectedQuizId && submission.DrillId == expectedDrillId)
        {
            return;
        }

        throw new AttemptRefusedException(StatusCodes.Status400BadRequest,
            $"Submission {submission.Id} was not started on quiz {expectedQuizId}/drill {Describe(expectedDrillId)}");
    }

    /// <summary>
    /// Rejects a Submission whose Mode does not match the path it arrived on, so an Exam attempt
    /// cannot reach a Practice-only behaviour (Check, immutable Recorded Answers) or vice versa.
    /// Mode is the discriminator; the presence of a Drill is not (ADR 0010).
    /// </summary>
    public static void EnsureMode(Submission submission, Mode expected)
    {
        if (submission.Mode == expected)
        {
            return;
        }

        throw new AttemptRefusedException(StatusCodes.Status400BadRequest,
            $"Submission {submission.Id} is a {submission.Mode} attempt, but was addressed to the {expected} path");
    }

    /// <summary>Rejects a new answer on an already-finished Submission (issue #12).</summary>
    public static void EnsureNotFinished(Submission submission)
    {
        if (!submission.Finished)
        {
            return;
        }

        throw new AttemptRefusedException(StatusCodes.Status409Conflict,
            $"Submission {submission.Id} is already finished");
    }

    /// <summary>
    /// Rejects a Question the Submission never served. Shared by the Exam answer and the drill
    /// Check: a Check returns the answer key, so without this any Question's key could be read.
    /// </summary>
    /// <example><c>SubmissionGrader.EnsureServed(submission, questionId: 100);</c></example>
    public static void EnsureServed(Submission submission, int questionId)
    {
        if (submission.ServedQuestionIds.Contains(questionId))
        {
            return;
        }

        throw new AttemptRefusedException(StatusCodes.Status400BadRequest,
            $"Question {questionId} was not served to submission {submission.Id}");
    }

    private static string Describe(int? drillId) => drillId?.ToString() ?? "none";
}
