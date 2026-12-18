using System;
using System.Diagnostics.CodeAnalysis;
using RimWorld;
using Verse;

namespace OptimalPower.RimWorldAdapter;

public static class GeneratorEligibility
{
    public static bool IsManagedGenerator(ThingWithComps thing, bool manageToxifier,
        [NotNullWhen(true)] out CompPowerPlant? powerPlant, [NotNullWhen(true)] out CompFlickable? flickable,
        out float ratedOutputWatts, out float priorityScore)
    {
        powerPlant = thing.TryGetComp<CompPowerPlant>();
        flickable = thing.TryGetComp<CompFlickable>();
        ratedOutputWatts = powerPlant is null ? 0f : -powerPlant.Props.PowerConsumption;
        priorityScore = 0f;
        if (powerPlant is null || flickable is null || !(ratedOutputWatts > 0f) ||
            thing.Faction is not { } faction || faction != Faction.OfPlayer)
        {
            return false;
        }

        if (thing.TryGetComp<CompRefuelable>() is { } refuelable)
        {
            priorityScore = MathF.Max(0f, refuelable.Props.fuelConsumptionRate / (ratedOutputWatts / 1000f));
            return true;
        }

        if (manageToxifier && thing.TryGetComp<CompToxifier>() is not null)
        {
            priorityScore = 1000f;
            return true;
        }

        return false;
    }

    public static bool IsOperationalForAutomation(ThingWithComps thing)
        => thing.TryGetComp<CompBreakdownable>()?.BrokenDown != true;

    internal static bool CanProducePower(ThingWithComps thing, out bool needsSwitchOnToRefuel)
    {
        needsSwitchOnToRefuel = false;
        if (!IsOperationalForAutomation(thing) ||
            thing.TryGetComp<CompToxifier>() is { CanPolluteNow: false })
        {
            return false;
        }

        if (thing.TryGetComp<CompRefuelable>() is { HasFuel: false } refuelable)
        {
            needsSwitchOnToRefuel = refuelable.allowAutoRefuel;
            return false;
        }

        return true;
    }
}
