using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EmCoreInventory.Api.Data;

internal enum PostgresRowLock { Share, Update, UpdateSkipLocked }

internal static class PostgresRowLocks
{
    private const string TagPrefix = "EmCoreInventory.RowLock.";
    internal static readonly IInterceptor Interceptor = new RowLockInterceptor();

    // Use on a SELECT that is materialized directly within a transaction.
    internal static IQueryable<T> WithRowLock<T>(this IQueryable<T> query, PostgresRowLock mode) =>
        query.TagWith(TagPrefix + mode);

    private sealed class RowLockInterceptor : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            ApplyLock(command, eventData);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            ApplyLock(command, eventData);
            return ValueTask.FromResult(result);
        }

        private static void ApplyLock(DbCommand command, CommandEventData eventData)
        {
            if (eventData.CommandSource != CommandSource.LinqQuery)
                return;

            var sql = command.CommandText.AsSpan();
            var tagHeader = "-- " + TagPrefix;
            if (!sql.StartsWith(tagHeader, StringComparison.Ordinal))
                return;

            var firstLineEnd = sql.IndexOf('\n');
            if (firstLineEnd < 0 || !sql[(firstLineEnd + 1)..].TrimStart().StartsWith("SELECT ", StringComparison.Ordinal))
                throw new InvalidOperationException("A row lock requires a directly executed PostgreSQL SELECT.");
            if (command.Transaction is null)
                throw new InvalidOperationException("A row lock requires an active PostgreSQL transaction.");

            var clause = sql[tagHeader.Length..firstLineEnd].TrimEnd() switch
            {
                nameof(PostgresRowLock.Share) => "FOR SHARE",
                nameof(PostgresRowLock.Update) => "FOR UPDATE",
                nameof(PostgresRowLock.UpdateSkipLocked) => "FOR UPDATE SKIP LOCKED",
                _ => throw new InvalidOperationException("Unknown PostgreSQL row lock mode.")
            };
            command.CommandText = command.CommandText.TrimEnd() + "\n" + clause;
        }
    }
}
