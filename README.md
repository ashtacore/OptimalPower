# OptimalPower

**OptimalPower** is a RimWorld 1.7 mod that automatically manages fueled generators on each electrical grid (`PowerNet`), marking them to turn off when renewable and baseload power meet colony demand and turning them back on before batteries run low or sunset causes a deficit.

## Planned Features

- **Per-grid (`PowerNet`) management:** Evaluates each connected electrical grid independently, including grids separated by `PowerSwitch`es.
- **Data-driven generator detection:** Automatically detects fueled generators via RimWorld components (`CompPowerPlant` + `CompRefuelable` + `CompFlickable`)—covering Wood-Fired, Chemfuel, Anomaly Bioferrite, and modded fueled generators without hardcoded `defName` tables. Optional support for Biotech's `ToxifierGenerator` (`CompToxifier`).
- **Colonist-flicked by default (optional instant auto-switch):** Uses vanilla `CompFlickable` designations so colonists walk over and flip generators naturally, with a Mod Settings option to switch instantly if preferred.
- **Configurable battery thresholds:** Defaults to **45%** upper threshold (turn off once renewable/baseload power covers demand and batteries reach 45%) and **35%** lower threshold (turn back on if batteries drop to 35%) to leave room for colonist response time and prevent thrashing.
- **Configurable night/sunset strategies:**
  - **Smart Forecast (default):** Projects solar drop using RimWorld's `GenCelestial.CelestialSunGlow` and estimates whether stored battery energy plus projected non-fueled power will carry the grid through the night—only pre-starting generators if a deficit is predicted.
  - **Always On at Night:** Pre-starts fueled generators as sunset approaches whenever non-fueled output won't cover demand.
  - **Battery Threshold Only (Min/Max):** Relies strictly on the configured upper and lower battery percentages.
- **Staged shutdown/startup & anti-thrashing:** Turns off or starts only as many generators as needed, smooths wind fluctuations, and applies cooldowns + surplus buffers so colonists aren't sent ping-ponging back and forth.
- **Player control & game-condition awareness:** Per-generator "Auto-manage" toggle gizmo, automatic respect for manual player flicks, inspect-pane status reason, early reaction to Eclipses, and pausing flick orders during Solar Flares.

## Roadmap & Task Tracking

All roadmap planning and task tracking live in [GitHub Issues](https://github.com/ashtacore/OptimalPower/issues) and the [OptimalPower Project Board](https://github.com/users/ashtacore/projects/8).

## Build and Test

> Requires the .NET 10 SDK (`net10.0`) and a local installation of RimWorld 1.7 with Harmony 3.

```powershell
# Build the mod (Release)
dotnet build Source/OptimalPower.csproj -c Release

# Run the pure-logic unit tests (Release)
dotnet run --project Tests/OptimalPower.Tests.csproj -c Release
```

Override local RimWorld or Harmony paths when needed:

```powershell
dotnet build Source/OptimalPower.csproj -c Release -p:RimWorldDir="C:/Path/To/RimWorld" -p:HarmonyDir="C:/Path/To/Harmony/1.7/Assemblies"
```

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for bug reports, feature proposals, and local development guidelines.

## License

Licensed under the [MIT License](LICENSE).
