# Dell PowerEdge / iDRAC adapter notes

This project targets **Dell servers only** for cooling-profile writes. Reads can use `ipmitool` against any IPMI BMC; profile changes use **iDRAC Redfish OEM attributes** after an exact model + firmware allow-list match.

## Why exact match?

Dell thermal behavior varies by generation, chassis, installed options, and iDRAC license. Inferring write support from “Vendor = Dell” is unsafe. The adapter stays **read-only** until:

1. Discovery returns a concrete **model** string (for example `PowerEdge R750`).
2. Discovery returns an **iDRAC firmware** version.
3. Both appear in configuration (`AllowedModels`, `MinimumFirmware`).
4. An operator confirms sensor mappings and temperature limits against the live iDRAC UI.

## Documented thermal profiles

From Dell cooling / iDRAC documentation (iDRAC 3.30.30.30+ recommended):

| Profile | Intent |
|---------|--------|
| Default Thermal Profile Settings | OEM automatic baseline (follows BIOS system profile thermal settings). Used as **Restore OEM automatic control**. |
| Minimum Power | Lower fan power / quieter tendency under Dell’s algorithm. |
| Maximum Performance | Extra cooling headroom; higher fan speeds. |
| Sound Cap | Acoustic-sensitive temporary deployment; may reduce performance; not on all models. |

Fan speed **offset** (`ThermalSettings.1.FanSpeedOffset`) is intentionally not exposed in the MVP (offsets only raise fans; custom curves / fixed PWM are deferred).

## Redfish endpoints used

- Identity: `GET /redfish/v1/Systems/System.Embedded.1`, `GET /redfish/v1/Managers/iDRAC.Embedded.1`
- Read profile: `GET .../Oem/Dell/DellAttributes/System.Embedded.1?$select=Attributes/ThermalSettings.1.ThermalProfile`
- Write profile: `PATCH .../Oem/Dell/DellAttributes/System.Embedded.1` with `ThermalSettings.1.ThermalProfile`

## Adding a newly verified host

1. Run the host **read-only** in the fleet dashboard.
2. Diff sensor names/units with iDRAC → Cooling / system inventory.
3. Record idle + representative load baselines.
4. Confirm firmware ≥ configured minimum and Enterprise/Datacenter features if required by your iDRAC license for thermal settings.
5. Add the **exact** model string to `IpmiFanControl:Dell:AllowedModels`.
6. Demonstrate profile change → readback → verification → OEM rollback on a maintenance window.
7. Only then enable day-to-day profile switches.

## Simulator disclaimer

Simulator success does **not** mean a given PowerEdge / firmware combination is verified in production. Treat simulator results as UI and control-flow tests only.
