using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace API.Tests;

/// <summary>
/// Records the SQL a repository sends and answers every query with no rows, so a test can check
/// what is read without a database.
/// </summary>
/// <example><c>await new QuizRepository(sql.Context()).GetQuizById(1); // sql.Commands</c></example>
internal class SqlCapture : DbCommandInterceptor, IDbConnectionInterceptor
{
    public List<string> Commands { get; } = [];

    public ApplicationDbContext Context() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=unused").AddInterceptors(this).Options);

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
        ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(InterceptionResult.Suppress());

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        // A split query is buffered, and EF then insists on at least as many columns as it selected.
        var noRows = new DataTable();
        for (var i = 0; i < 64; i++) noRows.Columns.Add();
        return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(noRows.CreateDataReader()));
    }
}
