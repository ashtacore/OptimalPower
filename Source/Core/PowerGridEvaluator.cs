using System;
using System.Collections.Generic;
using System.Linq;

namespace OptimalPower.Core;

public static class PowerGridEvaluator
{
    public const int TicksPerHour = 2500;
    public const float HoursPerDay = 24f;
    private const int ExactSelectionLimit = 16;

    public static PowerGridDecision Evaluate(PowerNetSnapshot snapshot, PowerControlConfig rawConfig)
    {
        PowerControlConfig config = rawConfig.Normalized();
        float rawWind = NonNegative(snapshot.CurrentWindWatts);
        float alpha = config.WindSmoothingAlpha;
        float smoothedWind = snapshot.SmoothedWindWatts is float previousWind && float.IsFinite(previousWind)
            ? (float)Math.Max(0d, (double)alpha * rawWind + (1d - alpha) * previousWind)
            : rawWind;
        float demand = NonNegative(snapshot.DemandWatts);
        float solar = NonNegative(snapshot.CurrentSolarWatts);
        double baseload = NonNegative(snapshot.BaseloadWatts);
        double steadySupply = baseload + smoothedWind;
        double actualNonManagedWatts = baseload + solar + rawWind;
        double smoothedNonManagedWatts = steadySupply + solar;
        double bufferedDemand = (double)demand + config.SurplusBufferWatts;
        int cooldownTicks = (int)MathF.Round(config.CooldownHours * TicksPerHour);

        const string flareStatus = "Solar flare — paused";
        var generators = snapshot.Generators.OrderBy(generator => generator.ThingId).ToArray();
        var decisions = new GeneratorDecision[generators.Length];
        int managedCount = 0;
        double activeWantedWatts = 0d;
        double pendingRefuelWatts = 0d;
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
                    activeWantedWatts += NonNegative(generator.AvailableOutputWatts);
                    if (generator.NeedsSwitchOnToRefuel)
                    {
                        pendingRefuelWatts += NonNegative(generator.RatedOutputWatts);
                    }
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

        double currentNetDeficit = demand - actualNonManagedWatts - activeWantedWatts;
        float capacity = NonNegative(snapshot.BatteryCapacityWattDays);
        bool hasBatteries = snapshot.HasBatteries && capacity > 0f;
        float chargePct = float.IsFinite(snapshot.BatteryStoredWattDays) ? snapshot.BatteryChargePct : 0f;
        bool lowBattery = hasBatteries && chargePct <= config.BatteryTurnOnPct;
        bool eclipseDeficit = hasBatteries && snapshot.IsEclipseActive && actualNonManagedWatts < demand;
        bool allowShutdown = !hasBatteries || chargePct >= config.BatteryTurnOffPct;
        double shutdownRequiredWatts = bufferedDemand - Math.Min(actualNonManagedWatts, smoothedNonManagedWatts);

        GridDecisionReason? startReason = null;
        string startStatus = "";
        double forecastRequiredWatts = 0d;
        if (config.NightStrategy != NightStrategy.BatteryThresholdOnly)
        {
            float? minimumLeadSolar = MinimumLeadSolar(snapshot.SolarForecast, config.SunsetLeadHours);
            float leadSolar = minimumLeadSolar ?? solar;
            double leadSupply = steadySupply + leadSolar;
            if (!hasBatteries)
            {
                if (minimumLeadSolar.HasValue && leadSupply < bufferedDemand)
                {
                    forecastRequiredWatts = bufferedDemand - leadSupply;
                    startReason = GridDecisionReason.NoBatteryDeficit;
                    startStatus = "Power deficit predicted on a grid without batteries";
                }
            }
            else if (config.NightStrategy == NightStrategy.SmartForecast &&
                minimumLeadSolar.HasValue && leadSupply < demand &&
                ForecastReachesReserve(snapshot, config.BatteryTurnOnPct, capacity, steadySupply - demand))
            {
                forecastRequiredWatts = demand - leadSupply;
                startReason = GridDecisionReason.SunsetForecastDeficit;
                startStatus = "Night deficit predicted";
            }
            else if (config.NightStrategy == NightStrategy.AlwaysOnAtNight && leadSupply < demand &&
                (leadSolar < solar || leadSolar <= 1f || solar <= 1f))
            {
                forecastRequiredWatts = demand - leadSupply;
                startReason = GridDecisionReason.AlwaysOnAtNightDeficit;
                startStatus = "Nightfall power deficit";
            }
        }

        bool immediateBrownout = !hasBatteries && currentNetDeficit > 0d;
        if (immediateBrownout)
        {
            startReason = GridDecisionReason.NoBatteryDeficit;
            startStatus = "Power deficit on a grid without batteries";
        }
        else if (lowBattery)
        {
            startReason = chargePct <= 0.15f
                ? GridDecisionReason.EmergencyLowBattery
                : GridDecisionReason.BatteryBelowTurnOn;
            startStatus = $"Batteries {chargePct:0%} <= {config.BatteryTurnOnPct:0%}";
        }
        else if (eclipseDeficit)
        {
            startReason = GridDecisionReason.EclipseDeficit;
            startStatus = "Eclipse deficit";
        }

        double currentRequiredWatts = allowShutdown && !immediateBrownout && !eclipseDeficit
            ? shutdownRequiredWatts
            : (immediateBrownout || lowBattery || eclipseDeficit ? bufferedDemand : demand) - actualNonManagedWatts;
        double requiredWatts = Math.Max(currentRequiredWatts, forecastRequiredWatts);
        if (activeWantedWatts < requiredWatts && startReason is GridDecisionReason startupReason)
        {
            Start(requiredWatts - activeWantedWatts);
            return Finish(startupReason, startStatus);
        }

        double shutdownTargetWatts = Math.Max(requiredWatts, shutdownRequiredWatts);
        if (allowShutdown && activeWantedWatts >= shutdownTargetWatts)
        {
            string shutdownStatus = hasBatteries
                ? $"Surplus + batteries {chargePct:0%} >= {config.BatteryTurnOffPct:0%}"
                : "Surplus power";
            if (ShutDown(shutdownTargetWatts, shutdownStatus))
            {
                return Finish(GridDecisionReason.SurplusShuttingDown, shutdownStatus);
            }
        }

        if (startReason is GridDecisionReason holdReason)
        {
            return Finish(holdReason, startStatus);
        }

        if (allowShutdown)
        {
            return Finish(GridDecisionReason.SurplusMet, "No excess generators to shut down");
        }

        string hysteresisStatus =
            $"Batteries {chargePct:0%} between {config.BatteryTurnOnPct:0%} and {config.BatteryTurnOffPct:0%}";
        for (int index = 0; index < decisions.Length; index++)
        {
            if (decisions[index].ShouldManage)
            {
                decisions[index] = decisions[index] with { Reason = hysteresisStatus };
            }
        }

        return Finish(GridDecisionReason.BatteryHysteresisHold, hysteresisStatus);

        PowerGridDecision Finish(GridDecisionReason reason, string status)
            => new(smoothedWind, reason, status, decisions);

        void Start(double shortfall)
        {
            var candidates = new List<GeneratorCandidate>();
            List<int>? cooling = null;
            double reserveHeadroom = Math.Min(NonNegative(snapshot.BatteryStoredWattDays), capacity)
                - (double)capacity * config.BatteryTurnOnPct;
            for (int index = 0; index < generators.Length; index++)
            {
                ManagedGeneratorSnapshot generator = generators[index];
                float output = NonNegative(generator.AvailableOutputWatts);
                if (!decisions[index].ShouldManage || generator.WantSwitchOn || output == 0f)
                {
                    continue;
                }

                if (StartupCooldownApplies(generator))
                {
                    (cooling ??= []).Add(index);
                    continue;
                }

                candidates.Add(new(index, candidates.Count, output, Priority(generator)));
            }

            int count = SelectGenerators(candidates, shortfall);
            for (int index = 0; index < count; index++)
            {
                RequestChange(candidates[index].Index, true, startStatus);
                shortfall -= candidates[index].Watts;
            }

            // A cooling generator is only needed if the eligible starts leave a shortfall.
            if (shortfall > 0d && cooling is not null)
            {
                foreach (int index in cooling)
                {
                    HoldByCooldown(index);
                    shortfall -= NonNegative(generators[index].AvailableOutputWatts);
                }
            }

            // Pending empty generators only count toward the refueling plan.
            double remainingShortfall = shortfall - pendingRefuelWatts;
            if (remainingShortfall <= 0d)
            {
                return;
            }

            candidates.Clear();
            for (int index = 0; index < generators.Length; index++)
            {
                ManagedGeneratorSnapshot generator = generators[index];
                float output = NonNegative(generator.RatedOutputWatts);
                if (!decisions[index].ShouldManage || generator.WantSwitchOn || !generator.NeedsSwitchOnToRefuel ||
                    output == 0f)
                {
                    continue;
                }

                if (StartupCooldownApplies(generator))
                {
                    HoldByCooldown(index);
                }
                else
                {
                    candidates.Add(new(index, candidates.Count, output, Priority(generator)));
                }
            }

            count = SelectGenerators(candidates, remainingShortfall);
            for (int index = 0; index < count; index++)
            {
                RequestChange(candidates[index].Index, true, "Switch on for refueling");
            }

            bool StartupCooldownApplies(ManagedGeneratorSnapshot generator)
            {
                int remainingTicks = RemainingCooldownTicks(generator, snapshot.CurrentTick, cooldownTicks);
                if (remainingTicks == 0)
                {
                    return false;
                }

                // Stored energy is measured in watt-days.
                double cooldownDrain = currentNetDeficit * remainingTicks / (TicksPerHour * (double)HoursPerDay);
                return hasBatteries
                    ? !lowBattery && !snapshot.IsEclipseActive &&
                        (currentNetDeficit <= 0d || cooldownDrain < reserveHeadroom)
                    : !immediateBrownout;
            }
        }

        bool ShutDown(double targetWatts, string status)
        {
            var candidates = new List<GeneratorCandidate>();
            double fixedWatts = 0d;
            for (int index = 0; index < generators.Length; index++)
            {
                ManagedGeneratorSnapshot generator = generators[index];
                if (!decisions[index].ShouldManage || !generator.WantSwitchOn || generator.NeedsSwitchOnToRefuel)
                {
                    continue;
                }

                float output = NonNegative(generator.AvailableOutputWatts);
                if (RemainingCooldownTicks(generator, snapshot.CurrentTick, cooldownTicks) > 0)
                {
                    fixedWatts += output;
                    if (activeWantedWatts - output >= targetWatts)
                    {
                        HoldByCooldown(index);
                    }

                    continue;
                }

                candidates.Add(new(index, candidates.Count, output, Priority(generator)));
            }

            int keepCount = SelectGenerators(candidates, targetWatts - fixedWatts);
            for (int index = keepCount; index < candidates.Count; index++)
            {
                RequestChange(candidates[index].Index, false, status);
            }

            return keepCount < candidates.Count;
        }

        void HoldByCooldown(int index)
        {
            decisions[index] = decisions[index] with { HeldByCooldown = true, Reason = "Cooldown active" };
        }

        void RequestChange(int index, bool desiredOn, string reason)
        {
            decisions[index] = decisions[index] with
            {
                DesiredSwitchOn = desiredOn,
                ShouldChange = true,
                Reason = reason
            };
        }
    }

    private readonly record struct GeneratorCandidate(int Index, int IdOrder, float Watts, float Priority);

    private static float Priority(ManagedGeneratorSnapshot generator)
        => float.IsFinite(generator.PriorityScore) ? generator.PriorityScore : 0f;

    // Moves the selected generators to the front and returns their count.
    private static int SelectGenerators(List<GeneratorCandidate> candidates, double requiredWatts)
    {
        if (requiredWatts <= 0d || candidates.Count == 0)
        {
            return 0;
        }

        candidates.Sort(static (left, right) =>
        {
            int wattsOrder = right.Watts.CompareTo(left.Watts);
            if (wattsOrder != 0)
            {
                return wattsOrder;
            }

            int priorityOrder = left.Priority.CompareTo(right.Priority);
            return priorityOrder != 0 ? priorityOrder : left.IdOrder.CompareTo(right.IdOrder);
        });

        // The largest outputs establish the minimum feasible count.
        int count = 0;
        double watts = 0d;
        while (count < candidates.Count && watts < requiredWatts)
        {
            watts += candidates[count++].Watts;
        }

        if (count == candidates.Count || candidates[0].Watts == candidates[^1].Watts)
        {
            return count;
        }

        if (candidates.Count > ExactSelectionLimit)
        {
            SelectByFeasiblePriority(candidates, count, requiredWatts);
            return count;
        }

        double bestPriority = 0d;
        uint bestMask = 0;
        for (int index = 0; index < count; index++)
        {
            bestPriority += candidates[index].Priority;
            bestMask |= IdBit(candidates[index]);
        }
        Search(0, count, 0d, 0d, 0);

        int selected = 0;
        for (int index = 0; index < candidates.Count; index++)
        {
            if ((bestMask & IdBit(candidates[index])) != 0)
            {
                (candidates[selected], candidates[index]) = (candidates[index], candidates[selected]);
                selected++;
            }
        }

        return selected;

        // Higher bits represent lower ThingIds, so the larger mask wins a priority tie.
        static uint IdBit(GeneratorCandidate candidate) => 1u << (ExactSelectionLimit - 1 - candidate.IdOrder);

        void Search(int index, int remaining, double selectedWatts, double priority, uint mask)
        {
            if (remaining == 0)
            {
                if (selectedWatts >= requiredWatts &&
                    (priority < bestPriority || (priority == bestPriority && mask > bestMask)))
                {
                    bestPriority = priority;
                    bestMask = mask;
                }

                return;
            }

            if (index + remaining > candidates.Count ||
                selectedWatts + (double)candidates[index].Watts * remaining < requiredWatts)
            {
                return;
            }

            GeneratorCandidate candidate = candidates[index];
            Search(index + 1, remaining - 1, selectedWatts + candidate.Watts,
                priority + candidate.Priority, mask | IdBit(candidate));
            Search(index + 1, remaining, selectedWatts, priority, mask);
        }
    }

    private static void SelectByFeasiblePriority(List<GeneratorCandidate> candidates, int count, double requiredWatts)
    {
        var preferenceOrder = Enumerable.Range(0, candidates.Count)
            .OrderBy(index => candidates[index].Priority)
            .ThenBy(index => candidates[index].IdOrder)
            .ToArray();
        var selected = new bool[candidates.Count];
        double selectedWatts = 0d;
        for (int slot = 0; slot < count; slot++)
        {
            int slotsAfter = count - slot - 1;
            double topOtherWatts = 0d;
            int lastTopIndex = 0;
            while (true)
            {
                if (!selected[lastTopIndex])
                {
                    if (slotsAfter == 0)
                    {
                        break;
                    }

                    topOtherWatts += candidates[lastTopIndex].Watts;
                    slotsAfter--;
                }

                lastTopIndex++;
            }

            // The candidates are ordered by output. Picking any of the strongest remaining units
            // can complete that strongest set. Any other pick must replace its weakest unit.
            foreach (int index in preferenceOrder)
            {
                if (selected[index] ||
                    (index > lastTopIndex && selectedWatts + topOtherWatts + candidates[index].Watts < requiredWatts))
                {
                    continue;
                }

                selected[index] = true;
                selectedWatts += candidates[index].Watts;
                break;
            }
        }

        int next = 0;
        for (int index = 0; index < candidates.Count; index++)
        {
            if (selected[index])
            {
                (candidates[next], candidates[index]) = (candidates[index], candidates[next]);
                next++;
            }
        }
    }

    private static int RemainingCooldownTicks(ManagedGeneratorSnapshot generator, int currentTick, int cooldownTicks)
    {
        if (generator.LastToggleTick == int.MinValue || currentTick < generator.LastToggleTick)
        {
            return 0;
        }

        return (int)Math.Max(0L, cooldownTicks - ((long)currentTick - generator.LastToggleTick));
    }


    private static float? MinimumLeadSolar(IReadOnlyList<SolarForecastSample> forecast, float leadHours)
    {
        float minimum = float.PositiveInfinity;
        foreach (SolarForecastSample sample in forecast)
        {
            if (sample.HoursAhead > 0f && sample.HoursAhead <= leadHours)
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
