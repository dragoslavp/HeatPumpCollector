using System.Text.Json;
using Microsoft.Extensions.Options;

namespace HeatPumpCollector;

// File-backed at-least-once delivery; INSERT ON CONFLICT makes replay idempotent.
// Files are never removed until PostgreSQL commits the entire sample.
public sealed class LocalSpool
{
    private readonly string _directory;

    public LocalSpool(IOptions<CollectorSettings> options)
    {
        _directory = Path.GetFullPath(
            Environment.ExpandEnvironmentVariables(options.Value.SpoolDirectory));
        Directory.CreateDirectory(_directory);
    }

    public async Task EnqueueAsync(PollingSample sample, CancellationToken token)
    {
        var name = $"{sample.RecordedAt.UtcTicks:D19}-{Guid.NewGuid():N}.json";
        var finalPath = Path.Combine(_directory, name);
        var tempPath = finalPath + ".tmp";
        await File.WriteAllTextAsync(tempPath, JsonSerializer.Serialize(sample), token);
        File.Move(tempPath, finalPath);
    }

    public async Task<int> DrainAsync(
        Func<PollingSample, CancellationToken, Task> save,
        CancellationToken token,
        int maxFiles = 100)
    {
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json")
                     .OrderBy(static x => x).Take(maxFiles))
        {
            token.ThrowIfCancellationRequested();
            var sample = JsonSerializer.Deserialize<PollingSample>(
                await File.ReadAllTextAsync(file, token))
                ?? throw new InvalidDataException($"Invalid spool file: {file}");
            await save(sample, token);
            File.Delete(file);
            count++;
        }
        return count;
    }
}
