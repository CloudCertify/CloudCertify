namespace API.Services;

/// <summary>
/// An attempt request the API understood and refuses: a missing, finished or wrongly addressed
/// Submission, or one that belongs to another User. Ordinary outcomes, not faults, so each carries the
/// status it is answered with and <see cref="API.Controllers.AttemptRefusedHandler"/> writes it.
/// The message reaches the client: never put another attempt's data in it. A real fault stays an
/// <see cref="InvalidOperationException"/> and a 500.
/// </summary>
/// <example><c>throw new AttemptRefusedException(StatusCodes.Status404NotFound, "Submission 5 not found");</c></example>
public class AttemptRefusedException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
