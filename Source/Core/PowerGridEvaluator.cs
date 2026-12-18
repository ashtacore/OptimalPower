using System;
using System.Collections.Generic;
using System.Linq;

namespace OptimalPower.Core;

public static class PowerGridEvaluator
{
    public const int TicksPerHour = 2500;
    public const float HoursPerDay = 24f;

    public static PowerGridDecision Evaluate(PowerNetSnapshot snapshot, PowerControlConfig rawConfig)
    {
        PowerControlConfig config = rawConfig.Normalized();
        float rawWind = NonNegative(snapshot.CurrentWindWatts);
        float alpha = config.WindSmoothingAlpha;
        float wind = snapshot.SmoothedWindWatts is float previousWind && float.IsFinite(previousWind)
            ? (float)Math.Max(0d, (double)alpha * rawWind + (1d - alpha) * previousWind)
            : rawWind;
        float demand = NonNegative(snapshot.DemandWatts);
        float solar = NonNegative(snapshot.CurrentSolarWatts);
        double steadySupply = (double)NonNegative(snapshot.BaseloadWatts) + wind;
        double currentSupply = steadySupply + solar;
        double bufferedDemand = (double)demand + config.SurplusBufferWatts;
        int cooldownTicks = (int)MathF.Round(config.CooldownHours * TicksPerHour);

        const string flareStatus = "Solar flare — paused";
        var generators = snapshot.Generators.OrderBy(generator => generator.ThingId).ToArray();
        var decisions = new GeneratorDecision[generators.Length];
        int managedCount = 0;
        double activeWantedWatts = 0d;
        for (int index = 0; index < generators.Length; index++)
        {
            ManagedGeneratorSnapshot generator = generators[index];
            bool shouldManage = generator.AutoManageEnabled && !generator.ManualOverrideActive;
            string reason = (snapshot.IsSolarFlareActive, generator.ManualOverrideActive, shouldManage) switch
            {
                (true, _, _) => flareStatus,
                (_, true, _) => "Manual override",
                (_, _, false) => "Auto-manage off",
                _ => "Holding current request"
            };
            decisions[index] = new GeneratorDecision(generator.ThingId, shouldManage, generator.WantSwitchOn,
                ShouldChange: false, HeldByCooldown: false, Reason: reason);

            // Pending flick requests contribute to the plan. Excluded generators are already in baseload.
            if (shouldManage)
            {
                managedCount++;
                if (generator.WantSwitchOn)
                {
                    activeWantedWatts += NonNegative(generator.RatedOutputWatts);
                }
            }
        }

        if (snapshot.IsSolarFlareActive)
        {
            return Finish(GridDecisionReason.SolarFlarePaused, flareStatus);
        }

        if (managedCount == 0)
        {
            return Finish(GridDecisionReason.NoManagedGenerators, "No managed generators");
        }

        bool currentDeficit = currentSupply + activeWantedWatts < demand;
        float capacity = NonNegative(snapshot.BatteryCapacityWattDays);
        if (!snapshot.HasBatteries || capacity == 0f)
        {
            if (currentDeficit)
            {
                return Start(GridDecisionReason.NoBatteryDeficit, "Power deficit on a grid without batteries",
                    bufferedDemand - currentSupply, bypassCooldown: true);
            }

            if (config.NightStrategy != NightStrategy.BatteryThresholdOnly &&
                MinimumLeadSolar(snapshot.SolarForecast, config.SunsetLeadHours) is float leadSolar &&
                steadySupply + leadSolar < bufferedDemand)
            {
                return Start(GridDecisionReason.NoBatteryDeficit, "Power deficit predicted on a grid without batteries",
                    bufferedDemand - (steadySupply + leadSolar));
            }

            return ShutDown("Surplus power", currentSupply + activeWantedWatts > bufferedDemand);
        }

        float chargePct = float.IsFinite(snapshot.BatteryStoredWattDays) ? snapshot.BatteryChargePct : 0f;
        if (chargePct <= config.BatteryTurnOnPct)
        {
            GridDecisionReason reason = chargePct <= 0.15f
                ? GridDecisionReason.EmergencyLowBattery
                : GridDecisionReason.BatteryBelowTurnOn;
            return Start(reason, $"Batteries {chargePct:0%} <= {config.BatteryTurnOnPct:0%}",
                bufferedDemand - currentSupply, bypassCooldown: true);
        }

        if (snapshot.IsEclipseActive && currentSupply < demand)
        {
            return Start(GridDecisionReason.EclipseDeficit, "Eclipse deficit",
                bufferedDemand - currentSupply, bypassCooldown: true);
        }

        if (config.NightStrategy != NightStrategy.BatteryThresholdOnly)
        {
            float leadSolar = MinimumLeadSolar(snapshot.SolarForecast, config.SunsetLeadHours) ?? solar;
            double leadSupply = steadySupply + leadSolar;
            if (config.NightStrategy == NightStrategy.SmartForecast &&
                (leadSupply < demand || currentSupply < demand) &&
                ForecastReachesReserve(snapshot, config.BatteryTurnOnPct, capacity, steadySupply - demand))
            {
                return Start(GridDecisionReason.SunsetForecastDeficit, "Night deficit predicted",
                    demand - leadSupply, bypassCooldown: currentDeficit);
            }

            if (config.NightStrategy == NightStrategy.AlwaysOnAtNight && leadSupply < demand &&
                (leadSolar < solar || leadSolar <= 1f || solar <= 1f))
            {
                return Start(GridDecisionReason.AlwaysOnAtNightDeficit, "Nightfall power deficit",
                    demand - leadSupply);
            }
        }

        if (chargePct >= config.BatteryTurnOffPct)
        {
            return ShutDown($"Surplus + batteries {chargePct:0%} >= {config.BatteryTurnOffPct:0%}", allowShutdown: true);
        }

        return Finish(GridDecisionReason.BatteryHysteresisHold, "Battery charge between thresholds");

        PowerGridDecision Finish(GridDecisionReason reason, string status) => new(wind, reason, status, decisions);

        PowerGridDecision Start(GridDecisionReason reason, string status, double requiredWatts,
            bool bypassCooldown = false)
        {
            if (activeWantedWatts < requiredWatts)
            {
                var candidates = Enumerable.Range(0, generators.Length)
                    .Where(index => decisions[index].ShouldManage && !generators[index].WantSwitchOn)
                    .OrderBy(index => generators[index].PriorityScore);
                foreach (int index in candidates)
                {
                    ManagedGeneratorSnapshot generator = generators[index];
                    float output = NonNegative(generator.RatedOutputWatts);
                    if (output == 0f || !RequestChange(index, true, status, bypassCooldown))
                    {
                        continue;
                    }

                    activeWantedWatts += output;
                    if (activeWantedWatts >= requiredWatts)
                    {
                        break;
                    }
                }
            }

            return Finish(reason, status);
        }

        PowerGridDecision ShutDown(string status, bool allowShutdown)
        {
            bool changed = false;
            if (allowShutdown && currentSupply + activeWantedWatts >= bufferedDemand)
            {
                var candidates = Enumerable.Range(0, generators.Length)
                    .Where(index => decisions[index].ShouldManage && generators[index].WantSwitchOn)
                    .OrderByDescending(index => generators[index].PriorityScore)
                    .ThenByDescending(index => generators[index].ThingId);
                foreach (int index in candidates)
                {
                    float output = NonNegative(generators[index].RatedOutputWatts);
                    if (currentSupply + (activeWantedWatts - output) >= bufferedDemand &&
                        RequestChange(index, false, status, bypassCooldown: false))
                    {
                        activeWantedWatts -= output;
                        changed = true;
                    }
                }
            }

            return changed
                ? Finish(GridDecisionReason.SurplusShuttingDown, status)
                : Finish(GridDecisionReason.SurplusMet, "No excess generators to shut down");
        }

        bool RequestChange(int index, bool desiredOn, string reason, bool bypassCooldown)
        {
            if (!bypassCooldown && IsOnCooldown(generators[index], snapshot.CurrentTick, cooldownTicks))
            {
                decisions[index] = decisions[index] with { HeldByCooldown = true, Reason = "Cooldown active" };
                return false;
            }

            decisions[index] = decisions[index] with
            {
                DesiredSwitchOn = desiredOn,
                ShouldChange = true,
                Reason = reason
            };
            return true;
        }
    }

    private static bool IsOnCooldown(ManagedGeneratorSnapshot generator, int currentTick, int cooldownTicks)
        => generator.LastToggleTick != int.MinValue && currentTick >= generator.LastToggleTick &&
            (long)currentTick - generator.LastToggleTick < cooldownTicks;

    private static float? MinimumLeadSolar(IReadOnlyList<SolarForecastSample> forecast, float leadHours)
    {
        float minimum = float.PositiveInfinity;
        foreach (SolarForecastSample sample in forecast)
        {
            if (sample.HoursAhead >= 0f && sample.HoursAhead <= leadHours)
            {
                minimum = MathF.Min(minimum, NonNegative(sample.ProjectedSolarWatts));
            }
        }

        return float.IsPositiveInfinity(minimum) ? null : minimum;
    }

    private static bool ForecastReachesReserve(PowerNetSnapshot snapshot, float reservePct,
        float capacity, double netWattsWithoutSolar)
    {
        double stored = Math.Min(NonNegative(snapshot.BatteryStoredWattDays), capacity);
        float efficiency = float.IsFinite(snapshot.BatteryChargeEfficiency)
            ? Math.Clamp(snapshot.BatteryChargeEfficiency, 0f, 1f)
            : 0.5f;
        float previousHour = 0f;
        var samples = snapshot.SolarForecast
            .Where(sample => float.IsFinite(sample.HoursAhead) && sample.HoursAhead > 0f)
            .OrderBy(sample => sample.HoursAhead);
        foreach (SolarForecastSample sample in samples)
        {
            double netWatts = netWattsWithoutSolar + NonNegative(sample.ProjectedSolarWatts);
            double delta = netWatts / HoursPerDay * (sample.HoursAhead - previousHour);
            stored = delta > 0d ? Math.Min(capacity, stored + delta * efficiency) : Math.Max(0d, stored + delta);
            if ((float)(stored / capacity) <= reservePct)
            {
                return true;
            }

            previousHour = sample.HoursAhead;
        }

        return false;
    }

    private static float NonNegative(float value) => float.IsFinite(value) ? MathF.Max(0f, value) : 0f;
}
