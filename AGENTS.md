# Development guidance

Scope: read-only monitoring for ThermoFLUX TF13DC R410A via Elfin EW11A (Modbus TCP 192.168.100.94:8899, unit 1). No Modbus write function codes and no heat-pump control.

Authoritative database: existing PostgreSQL database `heatpump`, schema `hp`. Never drop/recreate schema or rewrite historical telemetry. Use `ON CONFLICT DO NOTHING` for duplicate samples. Keep raw register words and UTC-aware timestamps. Reuse the existing database view `hp.telemetry_estimated` for calibrated estimates.

Verified from the legacy PowerShell collector: holding registers 188-199, 203-205, 216, 1, and 333-335 can be read in short blocks. Known values are mostly signed 16-bit /10. Register 333 power meaning, motor electrical quantities and fan parameters remain *candidates*. Pump is a three-speed Wilo in the buffer room; 'pump command percent' likely acts as on/off, not proportional flow.

Existing calibration is preliminary: factor 1.105, standby 46.2 W, extra circulation pump 79.8 W, estimated water flow 2400 L/h. Temperature delta sensor offset is set to zero. Never present an estimated COP as a confirmed measurement.

Do not check secrets or raw user telemetry into this public GitHub repository. Test against an isolated test database where practical. Prefer .NET 10, nullable reference types, clear logs, no unbounded concurrent polling, and idempotent database writes.

Commit changes on a feature branch and use a PR for review before deploying to the Windows server.
