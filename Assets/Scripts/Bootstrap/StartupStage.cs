using System;
using System.Diagnostics;
using System.Threading;
using Cysharp.Threading.Tasks;

/// <summary>每次尝试独立计时。取消传给实际操作，等本次清理完成后才允许重试。</summary>
public static class StartupStage
{
    public const int TimeoutMilliseconds = 60000;

    public static async UniTask RunAsync(string stage, Func<CancellationToken, UniTask> run,
        CancellationToken lifetime, int timeoutMilliseconds = TimeoutMilliseconds)
    {
        lifetime.ThrowIfCancellationRequested();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        using var timer = timeoutMilliseconds == Timeout.Infinite
            ? null : attempt.CancelAfterSlim(timeoutMilliseconds, DelayType.Realtime);
        var elapsed = Stopwatch.StartNew();
        try
        {
            await run(attempt.Token);
            attempt.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (attempt.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            throw new TimeoutException($"{stage}等待超时", error);
        }
        finally
        {
            ALog.Log($"启动阶段 {stage} 耗时 {elapsed.ElapsedMilliseconds} ms", ALogCategories.UI);
        }
    }

    public static async UniTask<bool> RunWithRetryAsync(string stage, Func<CancellationToken, UniTask> run,
        Func<Exception, CancellationToken, UniTask<bool>> retry, CancellationToken lifetime,
        int timeoutMilliseconds = TimeoutMilliseconds)
    {
        while (true)
        {
            try
            {
                await RunAsync(stage, run, lifetime, timeoutMilliseconds);
                return true;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                lifetime.ThrowIfCancellationRequested();
                if (!await retry(error, lifetime)) return false;
            }
        }
    }
}
