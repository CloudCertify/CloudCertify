using API.Repositories;

namespace API.Tests.Repositories;

public class QuizRepositoryTests
{
    private readonly SqlCapture _sql = new();

    [Fact]
    public async Task GetQuizById_LoadsNoQuestions()
    {
        // Submit, finish and Progress need only the Quiz, not a bank of hundreds of Questions.
        await new QuizRepository(_sql.Context()).GetQuizById(1);

        Assert.DoesNotContain("\"Question\"", Assert.Single(_sql.Commands));
    }

    [Fact]
    public async Task CountedReads_CountTheBankOnce_AndNeverLoadIt()
    {
        await new QuizRepository(_sql.Context()).GetQuizzes();
        await new QuizRepository(_sql.Context()).GetCountedQuiz(1);

        // The Drills come from a second query, so the count is not repeated per Drill row.
        var counts = _sql.Commands.Where(sql => sql.Contains("\"Question\"")).ToList();
        Assert.Equal(2, counts.Count);
        Assert.All(counts, sql =>
        {
            Assert.Contains("count(*)", sql);
            Assert.DoesNotContain("\"Drill\"", sql);
        });
        Assert.All(_sql.Commands, sql => Assert.DoesNotContain("\"Explanation\"", sql));
    }

    [Fact]
    public async Task GetQuestionsByIds_OrdersAnswers()
    {
        // The result page shows Answers as they arrive, and unordered SQL can shuffle them.
        await new QuestionRepository(_sql.Context()).GetQuestionsByIds([1]);

        Assert.Matches("ORDER BY q\\.\"Id\", \\w+\\.\"Id\"$", Assert.Single(_sql.Commands));
    }
}
