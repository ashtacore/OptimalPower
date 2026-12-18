using System;
using System.Collections.Generic;

namespace OptimalPower.Core;

/// <summary>Represents projected solar output over the interval (previous HoursAhead, HoursAhead].</summary>
/// <param name="HoursAhead">The positive interval end, measured in hours from the snapshot.</param>
/// <param name="ProjectedSolarWatts">
/// The average output in watts over the interval, or a representative estimate such as the midpoint or endpoint output.
/// </param>
public readonly record struct SolarForecastSample(float HoursAhead, float ProjectedSolarWatts);

public sealed record ManagedGeneratorSnapshot
{
    public int ThingId { get; init; }
    public float RatedOutputWatts { get; init; }
    // An empty generator awaiting auto-refueling contributes zero available watts.
    public bool NeedsSwitchOnToRefuel { get; init; }
    public float AvailableOutputWatts => NeedsSwitchOnToRefuel ? 0f : RatedOutputWatts;
    // Higher scores shut down first and start last.
    public float PriorityScore { get; init; }
    public bool SwitchIsOn { get; init; }
    public bool WantSwitchOn { get; init; }
    public bool AutoManageEnabled { get; init; }
    public bool ManualOverrideActive { get; init; }
    public int LastToggleTick { get; init; } = int.MinValue;
}

public sealed record PowerNetSnapshot
{
    public int CurrentTick { get; init; }
    public float DemandWatts { get; init; }
    // Include the current output of generators excluded from automation in baseload.
    public float BaseloadWatts { get; init; }
    public float CurrentSolarWatts { get; init; }
    public float CurrentWindWatts { get; init; }
    public float? SmoothedWindWatts { get; init; }
    /// <summary>
    /// Samples in ascending order of positive <see cref="SolarForecastSample.HoursAhead"/>.
    /// The first interval starts at hour zero. For example, use hourly intervals through the next sunrise or 24 hours.
    /// The evaluator's MinimumLeadSolar calculation takes the minimum projected output among intervals ending at
    /// or before <see cref="PowerControlConfig.SunsetLeadHours"/>.
    /// </summary>
    public IReadOnlyList<SolarForecastSample> SolarForecast { get; init; } = [];
    public bool HasBatteries { get; init; }
    public float BatteryStoredWattDays { get; init; }
    public float BatteryCapacityWattDays { get; init; }
    public float BatteryChargeEfficiency { get; init; } = 0.5f;
    public bool IsEclipseActive { get; init; }
    public bool IsSolarFlareActive { get; init; }
    public IReadOnlyList<ManagedGeneratorSnapshot> Generators { get; init; } = [];

    public float BatteryChargePct => HasBatteries && BatteryCapacityWattDays > 0f
        ? Math.Clamp(BatteryStoredWattDays / BatteryCapacityWattDays, 0f, 1f)
        : 0f;
}
