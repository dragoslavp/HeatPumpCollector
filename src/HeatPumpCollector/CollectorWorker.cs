using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace HeatPumpCollector;

public sealed class CollectorWorker(
    ModbusReader reader,
    TelemetryRepository database,
    LocalSpool spool,
    IOptions<CollectorSettings> options,
    ILogger<CollectorWorker> logger) : BackgroundService
{
    private readonly CollectorSettings _settings = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_settings.IntervalSeconds < 5)
            throw new InvalidOperationException("Polling interval must be >= 5 seconds.");

        logger.LogInformation(
            "Starting read-only heat pump collector {Device}, {Host}:{Port}, every {Seconds}s",
            _settings.DeviceCode, _settings.Host, _settings.Port, _settings.IntervalSeconds);

        int? deviceId = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                if (deviceId is null)
                    deviceId = await database.GetDeviceIdAsync(_settings.DeviceCode, stoppingToken);

                var restored = await spool.DrainAsync(
                    (sample, ct) => database.SaveAsync(deviceId.Value, sample, ct),
                    stoppingToken);
                if (restored > 0)
                    logger.LogInformation("Replayed {Count} buffered samples", restored);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "PostgreSQL unavailable; local buffering remains active");
            }

            try
            {
                var sample = await reader.PollAsync(stoppingToken);
                if (sample.Error is not null)
                    logger.LogWarning("Modbus partial failure: {Error}", sample.Error);

                try
                {
                    if (deviceId is null)
                        deviceId = await database.GetDeviceIdAsync(_settings.DeviceCode, stoppingToken);

                    // A live write may succeed before previously buffered samples replay.
                    // All timestamps are generated at the source; database inserts are idempotent.
                    await database.SaveAsync(deviceId.Value, sample, stoppingToken);
                    logger.LogInformation(
                        "Saved {Count} register words at {At:O}",
                        sample.Registers.Count, sample.RecordedAt);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    await spool.EnqueueAsync(sample, CancellationToken.None);
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Database insert failed, buffering sample locally");
                    await spool.EnqueueAsync(sample, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Collector cycle failed");
            }

            var remaining = TimeSpan.FromSeconds(_settings.IntervalSeconds) - watch.Elapsed;
            if (remaining > TimeSpan.Zero)
            {
                try { await Task.Delay(remaining, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
            else
            {
                logger.LogWarning("Polling cycle exceeded the {Interval}s target",
                    _settings.IntervalSeconds);
                try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }
}
