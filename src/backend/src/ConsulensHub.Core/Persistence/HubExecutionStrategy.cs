using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ConsulensHub.Core.Persistence;

/// <summary>
/// Retries transient SQL Server failures, except inside a transaction the code opened itself: there EF's retrying strategy refuses to run
/// at all ("does not support user-initiated transactions"). Inside such a transaction a failure is not retried: the transaction is
/// rolled back as a whole and the error reaches the caller, which is what the save of a change together with its event needs (B.17).
/// </summary>
public sealed class HubExecutionStrategy(ExecutionStrategyDependencies dependencies)
    : SqlServerRetryingExecutionStrategy(dependencies, DefaultMaxRetryCount, DefaultMaxDelay, errorNumbersToAdd: null)
{
    private bool InUserTransaction => Dependencies.CurrentContext.Context.Database.CurrentTransaction is not null;

    protected override void OnFirstExecution()
    {
        if (InUserTransaction) ExceptionsEncountered.Clear();
        else base.OnFirstExecution();
    }

    protected override bool ShouldRetryOn(Exception exception) => !InUserTransaction && base.ShouldRetryOn(exception);
}
