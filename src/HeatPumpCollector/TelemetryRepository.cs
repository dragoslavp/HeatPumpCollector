using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace HeatPumpCollector;

public sealed class TelemetryRepository(string connectionString)
{
    private readonly NpgsqlDataSource _source =
        NpgsqlDataSource.Create(connectionString);

    public async Task<int> GetDeviceIdAsync(string deviceCode, CancellationToken token)
    {
        await using var command = _source.CreateCommand(
            "SELECT device_id FROM hp.devices WHERE device_code = @code");
        command.Parameters.AddWithValue("code", deviceCode);
        var result = await command.ExecuteScalarAsync(token);
        return result is int id
            ? id
            : throw new InvalidOperationException($"Unknown hp.devices.device_code: {deviceCode}");
    }

    public async Task SaveAsync(int deviceId, PollingSample sample, CancellationToken token)
    {
        await using var connection = await _source.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);

        const string sql = """
            INSERT INTO hp.telemetry (
              recorded_at, device_id, return_temp_c, supply_temp_c, outdoor_temp_c,
              discharge_temp_c, suction_temp_c, coil_temp_c, tank_temp_c,
              high_pressure_bar, low_pressure_bar, heating_setpoint_c, target_temp_c,
              compressor_request_pct, compressor_speed_request_candidate,
              compressor_speed_rps_candidate, fan_command_candidate,
              fan_speed_rpm_candidate, pump_command_pct,
              compressor_running, pump_running, fan_running, defrost_candidate,
              raw_333, raw_334, raw_335, motor_voltage_v_candidate,
              motor_current_a_candidate, raw_registers, communication_error
            ) VALUES (
              @at, @device, @ret, @sup, @outdoor, @discharge, @suction, @coil, @tank,
              @high, @low, @setpoint, @target, @request, @speedrequest, @rps,
              @fancommand, @fanrpm, @pumpcommand,
              @compressor, @pump, @fan, @defrost,
              @r333, @r334, @r335, @voltage, @current, @raw, @error
            ) ON CONFLICT (device_id, recorded_at) DO NOTHING
            """;

        await using (var cmd = new NpgsqlCommand(sql, connection, transaction))
        {
            void Param(string name, NpgsqlDbType type, object? value) =>
                cmd.Parameters.Add(new NpgsqlParameter(name, type) { Value = value ?? DBNull.Value });

            Param("at", NpgsqlDbType.TimestampTz, sample.RecordedAt);
            Param("device", NpgsqlDbType.Integer, deviceId);
            Param("ret", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 188, .1f));
            Param("sup", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 189, .1f));
            Param("outdoor", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 190, .1f));
            Param("discharge", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 191, .1f));
            Param("suction", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 192, .1f));
            Param("high", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 193, .1f));
            Param("low", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 194, .1f));
            Param("tank", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 195, .1f));
            Param("coil", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 196, .1f));
            Param("fancommand", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 197, .1f));
            Param("pumpcommand", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 198, .1f));
            Param("fanrpm", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 199));
            Param("request", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 203, .1f));
            Param("speedrequest", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 204, .1f));
            Param("rps", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 205, .1f));
            Param("target", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 216, .1f));
            Param("setpoint", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 1, .1f));
            Param("compressor", NpgsqlDbType.Boolean, RegisterInterpretation.CompressorRunning(sample));
            Param("pump", NpgsqlDbType.Boolean, RegisterInterpretation.PumpRunning(sample));
            Param("fan", NpgsqlDbType.Boolean, RegisterInterpretation.FanRunning(sample));
            Param("defrost", NpgsqlDbType.Boolean, RegisterInterpretation.DefrostCandidate(sample));
            Param("r333", NpgsqlDbType.Integer, RegisterInterpretation.Raw(sample, 333));
            Param("r334", NpgsqlDbType.Integer, RegisterInterpretation.Raw(sample, 334));
            Param("r335", NpgsqlDbType.Integer, RegisterInterpretation.Raw(sample, 335));
            Param("voltage", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 334));
            Param("current", NpgsqlDbType.Real, RegisterInterpretation.Scaled(sample, 335, .1f));
            Param("raw", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(sample.Registers));
            Param("error", NpgsqlDbType.Text, sample.Error);
            await cmd.ExecuteNonQueryAsync(token);
        }

        const string registerSql = """
            INSERT INTO hp.raw_registers
              (recorded_at, device_id, function_code, register_address, raw_value)
            VALUES (@at, @device, 3, @address, @value)
            ON CONFLICT (device_id, recorded_at, function_code, register_address)
            DO NOTHING
            """;
        await using (var cmd = new NpgsqlCommand(registerSql, connection, transaction))
        {
            cmd.Parameters.Add("at", NpgsqlDbType.TimestampTz).Value = sample.RecordedAt;
            cmd.Parameters.Add("device", NpgsqlDbType.Integer).Value = deviceId;
            var addressParam = cmd.Parameters.Add("address", NpgsqlDbType.Integer);
            var valueParam = cmd.Parameters.Add("value", NpgsqlDbType.Integer);
            foreach (var (address, value) in sample.Registers)
            {
                addressParam.Value = address;
                valueParam.Value = (int)value;
                await cmd.ExecuteNonQueryAsync(token);
            }
        }

        await transaction.CommitAsync(token);
    }
}
