namespace Starter;

// For read-only checks only. A slow OS call can outlive its deadline. Keep its
// slot until it actually returns, and never launch a client from that worker.
sealed class PathProbe(int limit)
{
    readonly SemaphoreSlim slots=new(limit);
    internal static readonly PathProbe Files=new(5);
    internal async Task<T> Read<T>(Func<T> read,int milliseconds=8000)
    {
        using var deadline=new CancellationTokenSource(milliseconds);
        try
        {
            await slots.WaitAsync(deadline.Token).ConfigureAwait(false);
            var task=Task.Run(()=>{
                try {return read();}
                finally {slots.Release();}
            });
            _=task.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            return await task.WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch(OperationCanceledException) when(deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Путь не ответил вовремя. Проверьте подключение к сети и повторите попытку.");
        }
    }
}
