# Windows 11 deployment (test before installing service)

## Requirements

- .NET 10 SDK (Windows server currently has 10.0.200)
- PostgreSQL 17.9 / TimescaleDB 2.26.3 database `heatpump`
- Existing tables `hp.devices`, `hp.telemetry`, `hp.raw_registers`
- Database login `heatpump_writer` with INSERT and SELECT permissions
- Network access to `192.168.100.94:8899`

## First run from PowerShell

Clone this repository. From its root:

```powershell
dotnet restore .\src\HeatPumpCollector\HeatPumpCollector.csproj
dotnet build .\src\HeatPumpCollector\HeatPumpCollector.csproj -c Release
$env:ConnectionStrings__HeatPump = 'Host=127.0.0.1;Port=5432;Database=heatpump;Username=heatpump_writer;Password=REPLACE_WITH_REAL_PASSWORD'
dotnet run --project .\src\HeatPumpCollector\HeatPumpCollector.csproj --no-launch-profile
```

Never commit a connection string containing the real password. The `ConnectionStrings__HeatPump` environment variable is read by default .NET configuration. For an installed Windows service, use a machine-local protected configuration or secret mechanism; user-scoped PowerShell environment variables from an interactive session do not automatically propagate to services.

Stop the console process with Ctrl+C. Avoid running the old PowerShell polling script simultaneously; the EW11A UART may not safely multiplex concurrent requests.

## Check that data arrived

```sql
SELECT recorded_at, device_id, supply_temp_c, return_temp_c,
       raw_333, communication_error
FROM hp.telemetry ORDER BY recorded_at DESC LIMIT 10;

SELECT COUNT(*) FROM hp.raw_registers;
```

The software intentionally reads Modbus holding registers only (FC03). It does not change heat pump settings. The database view `hp.telemetry_estimated` calculates calibrated estimates; no calculated COP is stored as an authoritative measurement.

## Before installing as a Windows Service

1. Confirm the GitHub Actions build succeeds.
2. Confirm live readings match the old PowerShell V4 at a similar time.
3. Confirm PostgreSQL inserts and replay from `C:\ProgramData\HeatPumpCollector\spool` after a simulated database outage.
4. Decide and document how the service account will securely receive DB credentials and write to the spool directory.
5. Publish a Windows executable and configure service recovery/startup.

The repository is PUBLIC: do not commit credentials, database dumps, CSV readings, Tailscale auth keys or personal configuration.

## Known limitations of this first implementation

- Register identities are based on experimental mappings, not a verified OEM map.
- Current polling interval defaults to 15 seconds; change after validating gateway stability.
- Local retry queue is JSON-file backed. It is not SQLite yet.
- `operating_cycles` and aggregate reporting remain future work.
- COP depends on an **assumed**, not measured, water flow.
- No hardware or local PostgreSQL connectivity test was possible from the GitHub-only development environment.
