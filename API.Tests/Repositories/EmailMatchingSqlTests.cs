using System.Data;
using System.Data.Common;
using API.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace API.Tests.Repositories;

/// <summary>
/// Rows written before emails were lower-cased may still hold upper case, so the queries that
/// match on a stored email must fold it. Reads the generated SQL; no database is involved.
/// </summary>
public class EmailMatchingSqlTests
{
    private readonly SqlRecorder _sql = new();

    private ApplicationDbContext Context() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql("Host=unused").AddInterceptors(_sql).Options);

    [Fact]
    public async Task ClaimAnonymousSubmissions_FoldsTheStoredEmail()
    {
        await new SubmissionRepository(Context()).ClaimAnonymousSubmissions(7, ["ana@x.com"]);

        Assert.Matches("""lower\(\w+\."Email"\)""", _sql.LastCommand);
    }

    [Fact]
    public async Task GetByVerifiedProviderEmail_FoldsTheStoredEmail()
    {
        await new UserRepository(Context()).GetByVerifiedProviderEmail("ana@x.com");

        Assert.Matches("""\."EmailVerified" AND lower\(\w+\."Email"\) = """, _sql.LastCommand);
    }

    /// <summary>Keeps the last SQL command and answers it with no rows, never opening a connection.</summary>
    private sealed class SqlRecorder : DbCommandInterceptor, IDbConnectionInterceptor
    {
        public string LastCommand { get; private set; } = "";

        public ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            LastCommand = command.CommandText;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            LastCommand = command.CommandText;
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(new DataTable().CreateDataReader()));
        }
    }
}
