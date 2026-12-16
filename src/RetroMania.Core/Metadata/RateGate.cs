namespace RetroMania.Core.Metadata;

/// <summary>Limits how often and how many requests go to one web source at a time.</summary>
public sealed class RateGate(int maxConcurrent, TimeSpan minInterval)
{
    private readonly SemaphoreSlim _slots = new(maxConcurrent, maxConcurrent);
    private readonly SemaphoreSlim _clock = new(1, 1);
    private DateTime _next = DateTime.MinValue;

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _clock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var wait = _next - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                _next = DateTime.UtcNow + minInterval;
            }
            finally
            {
                _clock.Release();
            }
            return await work(ct).ConfigureAwait(false);
        }
        finally
        {
            _slots.Release();
        }
    }
}
