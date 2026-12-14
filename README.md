# IPMI Fan Control

Local Windows dashboard for **Dell PowerEdge** fleets: see which server is spinning up, why, and which **documented iDRAC thermal profiles** you can safely apply.

> **Not a claim of real-hardware verification.** The MVP ships with a simulator covering normal load, rising temperatures, stale data, disconnected BMC, and failed writes. Real Dell hosts start **read-only** until the exact model and iDRAC firmware are allow-listed and validated against Dell documentation / the live BMC UI.

## Features

- **Fleet view** — one row per server: name, model, connection state, cooling profile, hottest sensor, inlet °C, highest **fan speed (RPM)**, and warnings (faults, stale data, near limits).
- **Server view** — temperature and fan speed on one timeline (separate axes), profile-change markers, audit trail (requested → verified → rollback).
- **Discovery** — vendor/model, BMC type, firmware, sensors, fan RPM, active profile when readable, and capability provenance.
- **Verified profile switch** — Dell Redfish `ThermalSettings.1.ThermalProfile` only after exact model + firmware match. Per-server lock, health/limit checks, readback, verification window, OEM restore, startup reconciliation.
- **Local-only** — binds `127.0.0.1` by default, SQLite on disk, BMC passwords via **Windows DPAPI** (current user). Secrets never appear in command args intentionally logged, or API responses.

## Stack

| Layer | Tech |
|-------|------|
| Backend | ASP.NET Core (`net10.0`) |
| UI | React + Vite (served from ASP.NET `wwwroot`) |
| Data | SQLite |
| Read path | Configurable `ipmitool.exe` (LAN+) |
| Write path | Dell iDRAC Redfish OEM attributes (exact match only) |
| Dev/test | Built-in simulator transport |

## Quick start (Windows)

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Node.js 20+ (for UI build)
- Optional: Windows build of `ipmitool.exe` for real BMC reads
- Optional: network access to Dell iDRAC for Redfish profile changes

### Run (simulator)

```powershell
cd client
npm install
npm run build
cd ..
dotnet run --project src/IpmiFanControl.Api
```

Open **http://127.0.0.1:5177**

Simulator seed servers appear automatically (`sim-r750-verified`, rising/stale/disconnected/failwrite/unknown-readonly).

### Dev UI with API proxy

```powershell
# terminal 1
dotnet run --project src/IpmiFanControl.Api

# terminal 2
cd client
npm run dev
```

Vite proxies `/api` to `http://127.0.0.1:5177`.

### Tests

```powershell
dotnet test
```

Covers sensor parsing, stale-data handling, profile readback, failed write, Dell exact-match gating, and rollback refusal conditions.

## Real Dell servers (read-only first)

1. Open **Setup** and verify `ipmitool.exe` (or leave blank and rely on Redfish identity later).
2. **Add server** with BMC hostname/IP and credentials. Choose transport **ipmitool + Dell Redfish profiles**.
3. Compare discovered sensor names/values with the iDRAC UI. Capture idle and load baselines.
4. Mark **limits** and **sensor mappings** verified on the server page only after you have checked them.
5. Write support unlocks only when:
   - Vendor is Dell **and**
   - Model is in `IpmiFanControl:Dell:AllowedModels` **and**
   - Firmware ≥ `IpmiFanControl:Dell:MinimumFirmware` (default `3.30.30.30`)
6. Never infer write support from the vendor string alone.

### Documented Dell profiles (iDRAC9)

Mapped 1:1 to Dell attribute values (not marketing nicknames):

| UI label | Dell `ThermalSettings.1.ThermalProfile` |
|----------|-----------------------------------------|
| Default Thermal Profile Settings | `Default Thermal Profile Settings` (OEM automatic / restore) |
| Minimum Power | `Minimum Power` |
| Maximum Performance | `Maximum Performance` |
| Sound Cap | `Sound Cap` (not on all models) |

Redfish (documented):

```http
PATCH /redfish/v1/Managers/iDRAC.Embedded.1/Oem/Dell/DellAttributes/System.Embedded.1
{"Attributes":{"ThermalSettings.1.ThermalProfile":"Minimum Power"}}
```

See [docs/DELL.md](docs/DELL.md) for allow-list workflow, safety rules, and verification checklist.

## Configuration

`src/IpmiFanControl.Api/appsettings.json`:

```json
"IpmiFanControl": {
  "BindAddress": "127.0.0.1",
  "Port": 5177,
  "DatabasePath": "Data/ipmi-fan-control.db",
  "IpmitoolPath": "",
  "DefaultTransport": "Simulator",
  "Dell": {
    "AllowedModels": ["PowerEdge R740", "PowerEdge R750", "PowerEdge R650", "PowerEdge R640"],
    "MinimumFirmware": "3.30.30.30"
  }
}
```

## MSI installer

```powershell
.\scripts\build-msi.ps1
```

Produces `artifacts/IpmiFanControl-<version>.msi` (WiX). Requires .NET SDK + Node + [WiX CLI](https://wixtoolset.org/) (`dotnet tool install -g wix`).

## Safety model

1. Acquire per-server lock (poll vs profile change).
2. Refuse if limits/mappings unverified, sensors unhealthy/stale, or temps at/above critical.
3. Save current profile → apply → read back.
4. Watch temps/RPM for `VerificationWindowSeconds`.
5. On breach or sensor loss → restore **Default Thermal Profile Settings**. If BMC unreachable → `RollbackUnconfirmed`, visible alert, retry when connectivity returns.
6. Mark success only after readback + verification.
7. Interrupted changes are reconciled on startup.

Fixed fan percentages and custom curves are **out of MVP** until a controller-side failsafe is verified for the exact platform.

## Repository topics

Suggested GitHub topics: `ipmi`, `idrac`, `dell`, `poweredge`, `redfish`, `fan-control`, `thermal`, `aspnetcore`, `react`, `sqlite`, `windows`

## License

MIT — see [LICENSE](LICENSE).
