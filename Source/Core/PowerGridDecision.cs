using System.Collections.Generic;

namespace OptimalPower.Core;

public enum GridDecisionReason
{
    SolarFlarePaused,
    NoManagedGenerators,
    EmergencyLowBattery,
    BatteryBelowTurnOn,
    EclipseDeficit,
    SunsetForecastDeficit,
    AlwaysOnAtNightDeficit,
    NoBatteryDeficit,
    BatteryHysteresisHold,
    SurplusShuttingDown,
    SurplusMet
}

public sealed record GeneratorDecision(
    int ThingId,
    bool ShouldManage,
    bool DesiredSwitchOn,
    bool ShouldChange,
    bool HeldByCooldown,
    string Reason);

public sealed record PowerGridDecision(
    float NewSmoothedWindWatts,
    GridDecisionReason GridReason,
    string StatusSummary,
    IReadOnlyList<GeneratorDecision> GeneratorDecisions);
