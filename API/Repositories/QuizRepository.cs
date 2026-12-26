using API.Entities;
using Microsoft.EntityFrameworkCore;

namespace API.Repositories;

public class QuizRepository(ApplicationDbContext context) : IQuizRepository
{
    public async Task Create(Quiz quiz)
    {
        await context.Quiz.AddAsync(quiz);
        await context.SaveChangesAsync();
    }
    
    public async Task CreateMany(List<Quiz> quizzes)
    {
        await context.Quiz.AddRangeAsync(quizzes);
        await context.SaveChangesAsync();
    }

    public async Task<Quiz?> GetQuizById(int quizId)
    {
        return await context.Quiz
            .Include(q => q.Drills)
            .FirstOrDefaultAsync(q => q.Id == quizId);
    }
    
    public async Task<Quiz?> GetQuizBySlug(string slug)
    {
        return await context.Quiz
            .Include(q => q.Drills)
            .FirstOrDefaultAsync(q => q.Slug == slug);
    }

    /// <summary>
    /// Deletes every existing question of the quiz (answers cascade) and inserts the
    /// given set, stamping the new questions-file hash. Used by seeding when the
    /// questions file changed on disk.
    /// </summary>
    public async Task ReplaceQuestions(int quizId, List<Question> questions, string questionsHash)
    {
        var quiz = await context.Quiz.FirstAsync(q => q.Id == quizId);
        var oldQuestions = context.Question.Where(q => q.QuizId == quizId);
        context.Question.RemoveRange(oldQuestions);

        foreach (var question in questions)
        {
            question.QuizId = quizId;
        }

        await context.Question.AddRangeAsync(questions);
        quiz.QuestionsHash = questionsHash;
        await context.SaveChangesAsync();
    }

    public async Task Update(Quiz quiz)
    {
        context.Quiz.Update(quiz);
        await context.SaveChangesAsync();
    }

    public async Task<List<CountedQuiz>> GetQuizzes()
    {
        return await Counted(context.Quiz).ToListAsync();
    }

    /// <summary>One Quiz as <see cref="GetQuizzes"/> lists it, or null when it is missing.</summary>
    /// <example>var counted = await quizRepository.GetCountedQuiz(quizId);</example>
    public async Task<CountedQuiz?> GetCountedQuiz(int quizId)
    {
        return await Counted(context.Quiz.Where(q => q.Id == quizId)).FirstOrDefaultAsync();
    }

    // A bank holds hundreds of Questions in two languages, so it is counted, never loaded.
    private static IQueryable<CountedQuiz> Counted(IQueryable<Quiz> quizzes) =>
        quizzes
            .Include(q => q.Drills)
            .OrderBy(q => q.Id)
            // In one joined query the count would run again for every Drill row.
            .AsSplitQuery()
            .Select(q => new CountedQuiz(q, q.Questions.Count));
}