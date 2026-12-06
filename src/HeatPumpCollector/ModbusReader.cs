using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace HeatPumpCollector;

// Read-only Modbus TCP, compatible with the tested Elfin EW11A protocol.
// Uses function code 03 only. No register writes are implemented.
public sealed class ModbusReader(IOptions<CollectorSettings> options)
{
    private readonly CollectorSettings _settings = options.Value;
    private int _transactionId;

    private static readonly (int Start, int Count)[] Blocks =
    [
        (188, 3), (191, 3), (194, 3), (197, 3),
        (203, 3), (216, 1), (1, 1), (333, 3)
    ];

    public async Task<PollingSample> PollAsync(CancellationToken token)
    {
        var values = new Dictionary<int, ushort>();
        var errors = new List<string>();

        TcpClient? client = null;
        async Task<Dictionary<int, ushort>> ReadWithRetry(int address, int count)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    client ??= new TcpClient { NoDelay = true };
                    return await ReadAsync(client, address, count, token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    client?.Dispose();
                    client = null;
                    if (attempt >= 1)
                    {
                        if (ex is OperationCanceledException)
                            throw new TimeoutException($"Modbus timeout at {address} (count {count}).", ex);
                        throw;
                    }
                }
                finally
                {
                    await Task.Delay(Math.Max(100, _settings.InterRequestDelayMilliseconds), token);
                }
            }
        }

        try
        {
            foreach (var (start, count) in Blocks)
            {
                try
                {
                    var read = await ReadWithRetry(start, count);
                    foreach (var pair in read) values[pair.Key] = pair.Value;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception groupError)
                {
                    if (count == 1)
                    {
                        errors.Add($"{start}: {groupError.Message}");
                    }
                    else
                    {
                        // A controller may reject a group but accept individual words.
                        for (var i = 0; i < count; i++)
                        {
                            var address = start + i;
                            try
                            {
                                var read = await ReadWithRetry(address, 1);
                                values[address] = read[address];
                            }
                            catch (OperationCanceledException) when (token.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception ex)
                            {
                                errors.Add($"{address}: {ex.Message}");
                            }
                        }
                    }
                }
            }
        }
        finally { client?.Dispose(); }

        return new PollingSample(
            DateTimeOffset.UtcNow,
            values,
            errors.Count == 0 ? null : string.Join(" | ", errors));
    }

    private async Task<Dictionary<int, ushort>> ReadAsync(
        TcpClient client, int address, int count, CancellationToken token)
    {
        if (address is < 0 or > 65535 || count is < 1 or > 125)
            throw new ArgumentOutOfRangeException(nameof(address));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(
            Math.Clamp(_settings.ModbusTimeoutSeconds, 1, 30)));

        if (!client.Connected)
            await client.ConnectAsync(_settings.Host, _settings.Port, timeout.Token);
        var stream = client.GetStream();

        ushort transaction = unchecked((ushort)Interlocked.Increment(ref _transactionId));
        byte[] request =
        [
            (byte)(transaction >> 8), (byte)transaction,
            0, 0, 0, 6,
            _settings.UnitId, 3,
            (byte)(address >> 8), (byte)address,
            (byte)(count >> 8), (byte)count
        ];

        await stream.WriteAsync(request, timeout.Token);

        var header = new byte[6];
        await stream.ReadExactlyAsync(header, timeout.Token);
        var responseTransaction = (header[0] << 8) | header[1];
        var length = (header[4] << 8) | header[5];
        if (responseTransaction != transaction || header[2] != 0 || header[3] != 0
            || length is < 3 or > 254)
            throw new IOException("Invalid Modbus TCP MBAP response.");

        var pdu = new byte[length];
        await stream.ReadExactlyAsync(pdu, timeout.Token);
        if (pdu[0] != _settings.UnitId)
            throw new IOException("Wrong Modbus unit ID.");
        if (pdu[1] == 0x83)
            throw new IOException($"Modbus exception code {pdu[2]}.");
        if (pdu[1] != 3 || pdu[2] != count * 2 || length != count * 2 + 3)
            throw new IOException("Invalid Modbus function code or byte count.");

        var result = new Dictionary<int, ushort>(count);
        for (var i = 0; i < count; i++)
            result.Add(address + i, (ushort)((pdu[3 + 2 * i] << 8) | pdu[4 + 2 * i]));
        return result;
    }
}
