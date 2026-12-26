using API.Entities;

namespace API.Repositories;

/// <summary>A Quiz with its Drills and the size of its bank, counted in SQL: Questions is not loaded.</summary>
public record CountedQuiz(Quiz Quiz, int QuestionCount);

/// <summary>Persistence for <see cref="Quiz"/> aggregates. Lets services be unit-tested against a mock.</summary>
public interface IQuizRepository
{
    Task Create(Quiz quiz);
    Task CreateMany(List<Quiz> quizzes);
    Task<Quiz?> GetQuizById(int quizId);
    Task<Quiz?> GetQuizBySlug(string slug);
    Task<List<CountedQuiz>> GetQuizzes();
    Task<CountedQuiz?> GetCountedQuiz(int quizId);
    Task ReplaceQuestions(int quizId, List<Question> questions, string questionsHash);
    Task Update(Quiz quiz);
}
