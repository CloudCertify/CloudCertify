using API.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace API.Controllers;

/// <summary>
/// Answers every <see cref="AttemptRefusedException"/> with its own status and a ProblemDetails
/// body, so no action needs a try/catch. Anything else is left to the default handling: logged, 500.
/// </summary>
public class AttemptRefusedHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not AttemptRefusedException refused)
        {
            return false;
        }

        httpContext.Response.StatusCode = refused.StatusCode;
        // A caller that does not accept JSON gets no body, but still the right status.
        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Detail = refused.Message },
        });
        return true;
    }
}
