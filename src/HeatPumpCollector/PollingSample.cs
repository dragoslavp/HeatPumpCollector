namespace HeatPumpCollector;

// Capture the raw unsigned register words, without overwriting historical data
// with a later interpretation of the register map.
public sealed record PollingSample(
    DateTimeOffset RecordedAt,
    Dictionary<int, ushort> Registers,
    string? Error);

public static class RegisterInterpretation
{
    public static int? Raw(PollingSample s, int address) =>
        s.Registers.TryGetValue(address, out var value) ? (int)value : null;

    public static float? Scaled(PollingSample s, int address, float factor = 1f)
    {
        if (!s.Registers.TryGetValue(address, out var word)) return null;
        short signed = unchecked((short)word);
        return signed * factor;
    }

    public static bool? CompressorRunning(PollingSample s) =>
        Scaled(s, 205, 0.1f) is float rps ? rps > 0 : null;

    public static bool? PumpRunning(PollingSample s) =>
        Scaled(s, 198, 0.1f) is float value ? value > 0 : null;

    public static bool? FanRunning(PollingSample s) =>
        Scaled(s, 199) is float rpm ? rpm > 0 : null;

    public static bool? DefrostCandidate(PollingSample s)
    {
        var compressor = CompressorRunning(s);
        var fan = FanRunning(s);
        var supply = Scaled(s, 189, 0.1f);
        var ret = Scaled(s, 188, 0.1f);
        if (compressor is null || fan is null || supply is null || ret is null)
            return null;
        return compressor.Value && !fan.Value && supply < ret;
    }
}
