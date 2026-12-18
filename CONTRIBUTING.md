# Contributing to OptimalPower

Thank you for your interest in contributing to **OptimalPower**! All roadmap planning and task tracking live in [GitHub Issues](https://github.com/ashtacore/OptimalPower/issues) and the [OptimalPower Project Board](https://github.com/users/ashtacore/projects/8).

## Reporting a Bug

Search existing issues before opening a new one. When filing a bug report, please include:

- **RimWorld version and build** (e.g., `1.7.xxxx`) and active DLCs (Royalty, Ideology, Biotech, Anomaly, Odyssey, etc.).
- **Mod version or commit hash** and your **mod load order** (especially Harmony and any power, generator, battery, or switch mods).
- **Colony context**: relevant power grid setup (solar, wind, geothermal/watermill, fueled/toxifier generators, batteries, power switches), active weather/game conditions (Eclipse, Solar Flare, Volcanic Winter, etc.), and your OptimalPower settings.
- **Steps to reproduce** on a test colony, what happened, and what you expected to happen.
- **Sanitized logs/screenshots**: remove personal file paths, account names, and private details before uploading.

## Proposing Features or Balance Changes

Open a GitHub issue before starting work on a major feature or control-rule change. Describe:

1. The colony power-management situation or problem you are trying to solve.
2. How vanilla RimWorld and current OptimalPower rules behave.
3. The proposed behavior, any configuration options needed, and how a player will verify the improvement.

Check current RimWorld 1.7 game definitions and `Assembly-CSharp.dll` mechanics when making claims about vanilla power plants, batteries, sky glow, or flicking behavior.

## Developing Locally

1. Check the [Project Board](https://github.com/users/ashtacore/projects/8) and pick or open an issue before making substantial changes.
2. Fork the repository, clone your fork, and create a focused branch from `main` linked to the issue.
3. Follow the [Build and Test](README.md#build-and-test) instructions using your own local installation of RimWorld 1.7 and Harmony 3.
4. Keep changes focused and add contract-level regression tests in `Tests/` for any power-net evaluation, sunset forecasting, staged generator selection, or hysteresis/cooldown behavior you change.
5. Preserve player intent (manual flick overrides and per-generator auto-manage toggles), per-`PowerNet` isolation, and save compatibility.
6. Run the Release build and console test suite. For game-facing changes, verify behavior in an isolated test colony with Harmony. Report any combinations you could not test.
7. Open a pull request that references the linked issue, summarizes the change, lists test results, and calls out any known limitations. Include screenshots for UI/gizmo changes.

## Repository Hygiene & Licensing

- Keep game files, third-party mod files, compiled assemblies (`OptimalPower/Assemblies/`), saves, and logs out of commits.
- Contributions are licensed under the [MIT License](LICENSE). Only submit work you have permission to share.
