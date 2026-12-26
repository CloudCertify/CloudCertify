using API.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace API.Repositories;

public class SubmissionRepository(ApplicationDbContext context) : ISubmissionRepository
{
    public async Task<Submission> Create(Submission submission)
    {
        await context.Submission.AddAsync(submission);
        await context.SaveChangesAsync();
        return submission;
    }

    public async Task<Submission> Update(Submission submission)
    {
        context.Submission.Update(submission);
        await context.SaveChangesAsync();
        return submission;
    }
    
    public async Task<Submission?> GetById(int submissionId)
    {
        return await context.Submission
            .Include(s => s.RecordedAnswers)
            .FirstOrDefaultAsync(s => s.Id == submissionId);
    }

    public async Task<RecordedAnswer> RecordAnswer(RecordedAnswer recordedAnswer)
    {
        try
        {
            context.Set<RecordedAnswer>().Add(recordedAnswer);
            await context.SaveChangesAsync();
            return recordedAnswer;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two Checks of one Question at once: the (Submission, Question) key keeps the first
            // and the second reads it back, so both requests answer with the same verdict.
            context.Entry(recordedAnswer).State = EntityState.Detached;
            return await context.Set<RecordedAnswer>().AsNoTracking().FirstAsync(r =>
                r.SubmissionId == recordedAnswer.SubmissionId && r.QuestionId == recordedAnswer.QuestionId);
        }
    }

    public async Task SaveAnswer(RecordedAnswer recordedAnswer)
    {
        var existing = await context.Set<RecordedAnswer>()
            .FirstOrDefaultAsync(r => r.SubmissionId == recordedAnswer.SubmissionId
                                      && r.QuestionId == recordedAnswer.QuestionId);

        if (existing == null)
        {
            context.Set<RecordedAnswer>().Add(recordedAnswer);
        }
        else
        {
            existing.SelectedAnswerIds = recordedAnswer.SelectedAnswerIds;
            // Re-stamped with the revision: the verdict tracks the answer that now stands (ADR 0007).
            existing.IsCorrect = recordedAnswer.IsCorrect;
            // Latest rating wins, including back to unrated: a changed answer re-rates (ADR 0006).
            existing.Confidence = recordedAnswer.Confidence;
        }

        await context.SaveChangesAsync();
    }

    public async Task<int> ClaimAnonymousSubmissions(int userId, IReadOnlyCollection<string> emails)
    {
        return await context.Submission
            .Where(s => s.UserId == null && s.Email != null && emails.Contains(s.Email))
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.UserId, userId));
    }

    public async Task<List<Submission>> GetByUserId(int userId)
    {
        return await context.Submission
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<Submission>> GetFinishedByUserAndQuiz(int userId, int quizId)
    {
        return await context.Submission
            .Include(s => s.RecordedAnswers)
            .Where(s => s.UserId == userId && s.QuizId == quizId && s.Finished)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync();
    }
}