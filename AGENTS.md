# Development Rules

## Default Context

This repository contains **OptimalPower**, a RimWorld 1.7 mod (`net10.0`, Harmony 3) that automatically manages fueled generators (and optionally Biotech toxifier generators) on each electrical grid (`PowerNet`) based on renewable/baseload power, battery reserves, and sunset forecasting.

### Repository Structure

| Path | Description |
| --- | --- |
| `OptimalPower/` | RimWorld 1.7 mod output (`About/About.xml`, `Defs/`, build output in `Assemblies/` — gitignored) |
| `Source/` | C# mod project (`OptimalPower.csproj`), split into pure domain logic and thin RimWorld/Harmony integration |
| `Tests/` | Standalone `net10.0` console test runner (`OptimalPower.Tests.csproj`) that links pure logic files from `Source/` |
| `README.md` | User-facing overview, rules summary, and build/test instructions |
| `CONTRIBUTING.md` | Contribution, issue, and PR guidelines |

**No `MOD-PLAN.md` in repo:** Roadmap planning, milestone breakdowns, and task tracking live exclusively in GitHub Issues and the [OptimalPower GitHub Project](https://github.com/users/ashtacore/projects/8), with high-level user-facing documentation in `README.md`.

## GitHub & Project Workflow

All non-trivial work is driven by GitHub Issues tracked on the **OptimalPower** GitHub Project (`https://github.com/users/ashtacore/projects/8`):

- **Plan in Issues, not repo plan files:** Divide work into focused GitHub Issues linked to the OptimalPower Project board before implementing features.
- **Branch & PR discipline:** Create focused branches from `main` linked to the target issue (`gh issue develop <issue> --name <branch>`). Keep each PR scoped to its issue.
- **Project status:** Move issues across the project board (`Todo` → `In Progress` → `Done`) as work progresses and merges.
- **External actions & confirmations:**
  - Before posting a public comment or opening an issue on a third-party/upstream repo, confirm target and text first.
  - On this repository (`ashtacore/OptimalPower`), follow `CONTRIBUTING.md`: every PR must reference its linked issue, summarize the change, report build/test verification, and note any untested RimWorld/mod combinations.
  - Never merge PRs to `main`, delete remote branches, or force-push shared history without explicit maintainer approval.

## Architecture & RimWorld Mod Rules

### Keep Domain Logic Pure and Testable

- **Strict separation of concerns:** `PowerNet` snapshot evaluation, battery threshold checks, night/sunset forecasting (`Smart Forecast`, `Always On at Night`, `Battery Threshold Only`), wind smoothing, staged generator selection, and hysteresis/cooldown logic MUST live in pure C# classes with **zero dependency on `Verse`, `RimWorld`, or `UnityEngine`**.
- **Thin RimWorld adapter layer:** `MapComponent` throttled polling, `PowerNet` / `GenCelestial` snapshot mapping, `CompFlickable` toggling (`wantSwitchOn` + `FlickUtility.UpdateFlickDesignation` or instant `SwitchIsOn`), per-generator gizmos, inspect-pane status, Harmony 3 patches, `ModSettings` UI, and save-state (`Scribe_*`) map RimWorld game objects into pure domain snapshots and apply planned actions back to the game.
- **Data-driven generator classification:** Identify managed fueled generators via RimWorld components (`CompPowerPlant` + `CompRefuelable` + `CompFlickable`) and optional pollution generators via `CompPowerPlant` + `CompToxifier` + `CompFlickable`. **NEVER hardcode vanilla or modded generator `defName` tables** for core eligibility.

### Non-Disruption & Compatibility Invariants

- **Never override player intent:**
  - Respect each generator's per-building **Auto-manage** toggle.
  - When a player manually clicks the vanilla Flick button on a managed generator, honor that override (pause or disable auto-management on that generator rather than fighting the player's command).
- **Per-`PowerNet` isolation:** Evaluate grids independently per `PowerNet`. Never mix battery levels, demand, or solar forecasts across disconnected networks or open `PowerSwitch`es.
- **Vanilla-faithful switching by default:**
  - Default mode issues vanilla Flick designations (`CompFlickable.wantSwitchOn` + `FlickUtility.UpdateFlickDesignation(parent)`) so colonists physically flick generators.
  - Instant auto-switching (`CompFlickable.SwitchIsOn`) is strictly opt-in via Mod Settings.
- **Anti-thrashing & game-condition safety:**
  - Enforce configurable upper/lower battery hysteresis (defaults: `45%` off / `35%` on), surplus safety buffers, wind smoothing, and per-generator cooldowns so wind gusts never cause colonist ping-ponging.
  - React promptly to Eclipses (when solar output drops to zero) and suppress flick orders during Solar Flares.
- **Clean Harmony 3 integration:**
  - Use fail-safe `[MethodImpl(MethodImplOptions.NoInlining)]` Harmony 3 initialization and keep `MapComponent` / UI independent so a patch failure degrades gracefully rather than breaking the whole mod.

## Code Quality & Central Utilities

- Target **`net10.0`** with `<Nullable>enable</Nullable>` and clean compiler warnings.
- **Search before writing helpers:** Reuse existing domain calculators, snapshot mappers, and generator eligibility utilities rather than duplicating eligibility, power-budget, or threshold checks across `MapComponent`, gizmo, and inspect-pane code. Two definitions of "is this generator managed?" is a bug.
- **TPS & allocation hygiene:** RimWorld runs on a single main thread at 60+ TPS. Avoid per-tick LINQ allocations or full-map scans on every tick. Evaluate `PowerNet`s on throttled intervals (e.g., every 120–250 ticks), reuse cached `AccessTools.FieldRefAccess` delegates for `CompFlickable.wantSwitchOn`, and clear transient caches cleanly on save/load.
- **Logging:** Do not spam `Log.Message` on normal ticks. Gate diagnostic output behind a debug-logging mod setting; reserve `Log.Warning` / `Log.Error` for real failures or invalid state.
- **No swallowed failures:** Do not add empty `catch` blocks that hide Harmony patch errors, null `PowerNet` / `Comp` mismatches, or save/load (`ExposeData`) bugs.

## Commands

- **Build mod (Release):**
  ```powershell
  dotnet build Source/OptimalPower.csproj -c Release
  ```
- **Run unit tests (Release):**
  ```powershell
  dotnet run --project Tests/OptimalPower.Tests.csproj -c Release
  ```
- Override local game/Harmony locations when needed:
  ```powershell
  dotnet build Source/OptimalPower.csproj -c Release -p:RimWorldDir="C:/Path/To/RimWorld" -p:HarmonyDir="C:/Path/To/Harmony/1.7/Assemblies"
  ```
- **Never commit** `OptimalPower/Assemblies/`, `bin/`, `obj/`, RimWorld DLLs, saves (`*.rws`), or logs (`*.log`).
- Never commit unless explicitly asked or working within an authorized implementation batch.

## Testing Guidance

Test the contract the system exposes — not internal wiring.

- Every test in `Tests/` must defend one **concrete, externally observable contract**: battery threshold hysteresis, staged generator shutdown/startup ordering, night/sunset strategy behavior (`Smart Forecast`, `Always On at Night`, `Battery Threshold Only`), wind smoothing/cooldown anti-thrashing, no-battery grid behavior, manual-override respect, or Eclipse/Solar Flare handling. If you cannot name the failure mode a test catches, do not add it.

### Good vs. Bad Test Filter

- **Good — battery hysteresis & thresholds:** Grid with batteries at 44% stays on; at 45%+ with renewable surplus marks excess generators off; stays off down to 36%; marks generators back on at 35% or below.
- **Good — staged generator selection:** Grid with 4 fueled generators (1,000 W each) and a 1,200 W non-fueled deficit keeps only 2 generators on (turning off the other 2 in priority order) instead of toggling all 4 at once.
- **Good — sunset strategy contracts:** Under `Smart Forecast`, high batteries (e.g., 90%) that can cover overnight demand keep generators off at sunset, while low/mid batteries that will hit the 35% reserve before sunrise pre-start generators by the configured lead time; under `Always On at Night`, generators pre-start at sunset regardless of high battery charge; under `Battery Threshold Only`, sunset does not trigger pre-start.
- **Good — wind smoothing & cooldowns:** Brief wind spikes do not trigger immediate shutdowns, and a generator toggled within its cooldown window is not immediately flipped back unless an emergency/low-battery floor is breached.
- **Good — game conditions & overrides:** Solar Flare suppresses flick requests; Eclipse triggers immediate deficit evaluation; manually overridden or opt-out generators are excluded from automation decisions.
- **Bad — static echo / tautology:** Never assert that a constructor copied a property, that a list is merely non-empty, or that a default literal equals itself without testing downstream decision behavior.
- **Bad — source-grepping:** Never write tests that read `.cs` files as text and assert on code strings or comments. Test runtime behavior and observable outputs instead.
- **Isolation:** Tests must be deterministic and order-independent with no shared mutable static state leaking between test cases.

## Changelog & Releases

Once releases begin, maintain `CHANGELOG.md` under `## [Unreleased]` with brief, one-line, user-facing entries grouped under `### Added`, `### Changed`, `### Fixed`, and `### Removed`:

- Link internal issue fixes: `Fixed staged generator shutdown skipping batteries on switched sub-grids ([#12](https://github.com/ashtacore/OptimalPower/issues/12))`.
- Link external PRs with contributor credit: `Added custom generator priority rules ([#34](https://github.com/ashtacore/OptimalPower/pull/34) by [@username](https://github.com/username))`.
- Never rewrite already-released sections.
