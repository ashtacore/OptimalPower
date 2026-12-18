using System;
using System.Collections.Generic;
using OptimalPower.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace OptimalPower.RimWorldAdapter;

public static class PowerNetSnapshotMapper
{
    public static PowerNetSnapshot BuildSnapshot(Map map, PowerNet net, PowerControlConfig config,
        float? smoothedWindWatts, Func<int, bool> isAutoManageEnabled, Func<int, bool> isManualOverrideActive,
        Func<int, int> getLastToggleTick)
        => BuildSnapshot(map, net, config, smoothedWindWatts, isAutoManageEnabled, isManualOverrideActive,
            getLastToggleTick, [], null);

    internal static PowerNetSnapshot BuildSnapshot(Map map, PowerNet net, PowerControlConfig config,
        float? smoothedWindWatts, Func<int, bool> isAutoManageEnabled, Func<int, bool> isManualOverrideActive,
        Func<int, int> getLastToggleTick, List<GameCondition> activeConditions,
        Dictionary<int, CompFlickable>? flickables)
    {
        float demandWatts = 0f;
        float baseloadWatts = 0f;
        float currentSolarWatts = 0f;
        float currentWindWatts = 0f;
        float solarMaxEffectiveWatts = 0f;
        List<ManagedGeneratorSnapshot>? generators = null;

        foreach (CompPowerTrader comp in net.powerComps)
        {
            float output = comp.PowerOutput;
            if (output < 0f)
            {
                // Vanilla's power-on intent includes flick switches, schedules and automatic controls.
                if (comp.PowerOn || (FlickUtility.WantsToBeOn(comp.parent) &&
                    GeneratorEligibility.IsOperationalForAutomation(comp.parent)))
                {
                    demandWatts -= output;
                }
            }
            else if (comp is CompPowerPlantSolar solar)
            {
                currentSolarWatts += MathF.Max(0f, output);
                if (GeneratorEligibility.IsOperationalForAutomation(solar.parent))
                {
                    solarMaxEffectiveWatts += -solar.Props.PowerConsumption * ComputeUnroofedFactor(map, solar.parent);
                }
            }
            else if (comp is CompPowerPlantWind)
            {
                currentWindWatts += MathF.Max(0f, output);
            }
            else if (GeneratorEligibility.IsManagedGenerator(comp.parent, config.ManageToxifierGenerators,
                out var powerPlant, out var flickable, out float ratedOutputWatts, out float priorityScore) &&
                ReferenceEquals(comp, powerPlant))
            {
                int thingId = comp.parent.thingIDNumber;
                if (flickables is not null)
                {
                    flickables[thingId] = flickable;
                }

                bool canProducePower = GeneratorEligibility.CanProducePower(comp.parent, out bool needsSwitchOnToRefuel);
                if (!canProducePower && !needsSwitchOnToRefuel)
                {
                    continue;
                }

                bool autoEnabled = isAutoManageEnabled(thingId);
                bool manualOverride = isManualOverrideActive(thingId);
                (generators ??= []).Add(new ManagedGeneratorSnapshot
                {
                    ThingId = thingId,
                    RatedOutputWatts = ratedOutputWatts,
                    NeedsSwitchOnToRefuel = needsSwitchOnToRefuel,
                    PriorityScore = priorityScore,
                    SwitchIsOn = flickable.SwitchIsOn,
                    WantSwitchOn = FlickController.GetWantSwitchOn(flickable),
                    AutoManageEnabled = autoEnabled,
                    ManualOverrideActive = manualOverride,
                    LastToggleTick = getLastToggleTick(thingId)
                });

                if (canProducePower && comp.PowerOn && (!autoEnabled || manualOverride))
                {
                    baseloadWatts += MathF.Max(0f, output);
                }
            }
            else if (comp.PowerOn)
            {
                baseloadWatts += MathF.Max(0f, output);
            }
        }

        float batteryStored = 0f;
        float batteryCapacity = 0f;
        float weightedEfficiency = 0f;
        foreach (CompPowerBattery battery in net.batteryComps)
        {
            if (battery.StunnedByEMP || !GeneratorEligibility.IsOperationalForAutomation(battery.parent))
            {
                continue;
            }

            float capacity = battery.Props.storedEnergyMax;
            batteryStored += battery.StoredEnergy;
            batteryCapacity += capacity;
            weightedEfficiency += capacity * battery.Props.efficiency;
        }

        var conditions = map.gameConditionManager;
        var eclipse = conditions.GetActiveCondition(GameConditionDefOf.Eclipse);
        var tickManager = Find.TickManager;
        return new PowerNetSnapshot
        {
            CurrentTick = tickManager.TicksGame,
            DemandWatts = demandWatts,
            BaseloadWatts = baseloadWatts,
            CurrentSolarWatts = currentSolarWatts,
            CurrentWindWatts = currentWindWatts,
            SmoothedWindWatts = smoothedWindWatts,
            SolarForecast = BuildSolarForecast(map, solarMaxEffectiveWatts, tickManager.TicksAbs, activeConditions),
            HasBatteries = batteryCapacity > 0f,
            BatteryStoredWattDays = batteryStored,
            BatteryCapacityWattDays = batteryCapacity,
            BatteryChargeEfficiency = batteryCapacity > 0f ? weightedEfficiency / batteryCapacity : 0.5f,
            IsEclipseActive = eclipse is not null,
            IsSolarFlareActive = conditions.ElectricityDisabled(map),
            Generators = generators is null ? Array.Empty<ManagedGeneratorSnapshot>() : generators
        };
    }

    private static float ComputeUnroofedFactor(Map map, Thing thing)
    {
        var footprint = thing.OccupiedRect();
        int unroofed = 0;
        foreach (IntVec3 cell in footprint)
        {
            if (!map.roofGrid.Roofed(cell))
            {
                unroofed++;
            }
        }

        return (float)unroofed / footprint.Area;
    }

    private static SolarForecastSample[] BuildSolarForecast(Map map, float solarMaxEffectiveWatts,
        int now, List<GameCondition> activeConditions)
    {
        if (solarMaxEffectiveWatts <= 0f)
        {
            return Array.Empty<SolarForecastSample>();
        }

        Span<float> glow = stackalloc float[(int)PowerGridEvaluator.HoursPerDay];
        const int sampleInterval = PowerGridEvaluator.TicksPerHour;
        const int firstSampleOffset = sampleInterval / 2;
        for (int index = 0; index < glow.Length; index++)
        {
            glow[index] = GenCelestial.CelestialSunGlow(map, now + firstSampleOffset + index * sampleInterval);
        }

        activeConditions.Clear();
        map.gameConditionManager.GetAllGameConditionsAffectingMap(map, activeConditions);
        foreach (GameCondition condition in activeConditions)
        {
            // Live causers such as sun blockers refresh their finite conditions.
            int ticksLeft = condition.Permanent || condition.conditionCauser is { Destroyed: false }
                ? int.MaxValue
                : condition.TicksLeft;
            if (ticksLeft <= firstSampleOffset || condition.SkyTarget(map) is not { } target)
            {
                continue;
            }

            // These conditions use a fixed peak intensity with vanilla's linear transition.
            float? peakLerpFactor = condition switch
            {
                GameCondition_VolcanicWinter => 0.3f,
                GameCondition_NoSunlight => 1f,
                _ => null
            };
            float currentLerpFactor = peakLerpFactor ?? condition.SkyTargetLerpFactor(map);
            float ticksPassed = condition.TicksPassed;
            int transitionTicks = condition.TransitionTicks;
            for (int index = 0, offsetTicks = firstSampleOffset;
                index < glow.Length && offsetTicks < ticksLeft;
                index++, offsetTicks += sampleInterval)
            {
                float lerpFactor = peakLerpFactor is float peak
                    ? GameConditionUtility.LerpInOutValue(ticksPassed + offsetTicks, ticksLeft - offsetTicks,
                        transitionTicks, peak)
                    : currentLerpFactor;
                glow[index] = Mathf.Lerp(glow[index], Mathf.Min(glow[index], target.glow), lerpFactor);
            }
        }
        activeConditions.Clear();

        var forecast = new SolarForecastSample[glow.Length];
        for (int index = 0; index < forecast.Length; index++)
        {
            forecast[index] = new SolarForecastSample(index + 1, solarMaxEffectiveWatts * glow[index]);
        }

        return forecast;
    }
}
