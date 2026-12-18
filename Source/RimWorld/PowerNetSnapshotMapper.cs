using System;
using System.Collections.Generic;
using OptimalPower.Core;
using RimWorld;
using Verse;

namespace OptimalPower.RimWorldAdapter;

public static class PowerNetSnapshotMapper
{
    public static PowerNetSnapshot BuildSnapshot(Map map, PowerNet net, PowerControlConfig config,
        float? smoothedWindWatts, Func<int, bool> isAutoManageEnabled, Func<int, bool> isManualOverrideActive,
        Func<int, int> getLastToggleTick)
        => BuildSnapshot(map, net, config, smoothedWindWatts, isAutoManageEnabled, isManualOverrideActive,
            getLastToggleTick, null);

    internal static PowerNetSnapshot BuildSnapshot(Map map, PowerNet net, PowerControlConfig config,
        float? smoothedWindWatts, Func<int, bool> isAutoManageEnabled, Func<int, bool> isManualOverrideActive,
        Func<int, int> getLastToggleTick, Dictionary<int, CompFlickable>? flickables)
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
                demandWatts -= output;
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

                if (!GeneratorEligibility.IsOperationalForAutomation(comp.parent))
                {
                    continue;
                }

                bool autoEnabled = isAutoManageEnabled(thingId);
                bool manualOverride = isManualOverrideActive(thingId);
                (generators ??= []).Add(new ManagedGeneratorSnapshot
                {
                    ThingId = thingId,
                    RatedOutputWatts = ratedOutputWatts,
                    PriorityScore = priorityScore,
                    SwitchIsOn = flickable.SwitchIsOn,
                    WantSwitchOn = FlickController.GetWantSwitchOn(flickable),
                    AutoManageEnabled = autoEnabled,
                    ManualOverrideActive = manualOverride,
                    LastToggleTick = getLastToggleTick(thingId)
                });

                if (!autoEnabled || manualOverride)
                {
                    baseloadWatts += MathF.Max(0f, output);
                }
            }
            else
            {
                baseloadWatts += MathF.Max(0f, output);
            }
        }

        float batteryStored = 0f;
        float batteryCapacity = 0f;
        float weightedEfficiency = 0f;
        foreach (CompPowerBattery battery in net.batteryComps)
        {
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
            SolarForecast = BuildSolarForecast(map, solarMaxEffectiveWatts, eclipse, tickManager.TicksAbs),
            HasBatteries = net.batteryComps.Count > 0,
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
        GameCondition? eclipse, int now)
    {
        if (solarMaxEffectiveWatts <= 0f)
        {
            return Array.Empty<SolarForecastSample>();
        }

        float skyScale = 1f;
        if (map.gameConditionManager.IsAlwaysDarkOutside)
        {
            skyScale = 0f;
        }
        else if (eclipse is null)
        {
            float curSunGlow = GenCelestial.CurCelestialSunGlow(map);
            if (curSunGlow > 0.01f)
            {
                skyScale = Math.Clamp(map.skyManager.CurSkyGlow / curSunGlow, 0f, 1f);
            }
        }

        var forecast = new SolarForecastSample[(int)PowerGridEvaluator.HoursPerDay];
        for (int index = 0; index < forecast.Length; index++)
        {
            int offsetTicks = index * PowerGridEvaluator.TicksPerHour + PowerGridEvaluator.TicksPerHour / 2;
            bool eclipsed = eclipse is not null && (eclipse.Permanent || offsetTicks < eclipse.TicksLeft);
            float output = eclipsed || skyScale == 0f
                ? 0f
                : solarMaxEffectiveWatts * GenCelestial.CelestialSunGlow(map, now + offsetTicks) * skyScale;
            forecast[index] = new SolarForecastSample(index + 1, output);
        }

        return forecast;
    }
}
