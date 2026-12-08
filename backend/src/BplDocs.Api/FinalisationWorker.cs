using BplDocs.Infrastructure.Signing;

namespace BplDocs.Api;

/// Background loop that completes signed routes (Stage 3 task 10). One job at a time; a failed job is retried later with
/// a growing delay and is shown to administrators. Disabled with Finalisation:WorkerEnabled=false (tests drive the
/// service directly).
public sealed class FinalisationWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<FinalisationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Finalisation:PollSeconds", 5), 1, 300));
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<FinalisationService>();
                foreach (var jobId in await service.DueAsync(20, stop))
                {
                    var result = await service.ProcessAsync(jobId, stop);
                    if (result.Outcome == FinalisationOutcome.Failed) log.LogWarning("Finalisation job {JobId} failed: {Error}", jobId, result.Error);
                    else log.LogInformation("Finalisation job {JobId}: {Outcome}", jobId, result.Outcome);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception e) { log.LogError(e, "Finalisation loop error"); }   // e.g. database briefly unavailable: try again next round
            try { await Task.Delay(interval, stop); } catch (OperationCanceledException) { break; }
        }
    }
}
