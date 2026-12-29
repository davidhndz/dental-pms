namespace DentalPMS.Api.Features.Agents;

/// <summary>Wakes the agents as soon as a print fails or a patient texts, instead of waiting for the next check.</summary>
internal sealed class AgentSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        if (_signal.CurrentCount == 0)
        {
            try
            {
                _signal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signalled.
            }
        }
    }

    public async Task WaitAsync(TimeSpan timeout, CancellationToken token) => await _signal.WaitAsync(timeout, token);
}

/// <summary>Runs both agents in the background: on a signal, and every 20 seconds in case one was missed.</summary>
internal sealed class AgentWorker(IServiceScopeFactory scopes, AgentSignal signal, ILogger<AgentWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                    await scope.ServiceProvider.GetRequiredService<DisruptionAgent>().RunAsync(stoppingToken);
                await using (var scope = scopes.CreateAsyncScope())
                    await scope.ServiceProvider.GetRequiredService<MessageAgent>().RunAsync(stoppingToken);
            }
            // A timeout is not a shutdown: only the app stopping may end this loop.
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(error, "An agent run failed");
            }

            try
            {
                await signal.WaitAsync(TimeSpan.FromSeconds(20), stoppingToken);
                // Let the request that raised the signal finish saving.
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
