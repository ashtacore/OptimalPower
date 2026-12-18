using System.Linq;
using OptimalPower.Core;
using static OptimalPower.Tests.Program;

namespace OptimalPower.Tests;

internal static class PowerGridEvaluatorTests
{
    internal static void BatteryHysteresisUsesInclusiveThresholds()
    {
        var generator = Generator(1, true);
        var snapshot = BatteryGrid(44f) with { BaseloadWatts = 1200f, Generators = [generator] };
        AssertRequest(Evaluate(snapshot), true, false, GridDecisionReason.BatteryHysteresisHold);
        AssertRequest(Evaluate(snapshot with { BatteryStoredWattDays = 450f }),
            false, true, GridDecisionReason.SurplusShuttingDown);

        snapshot = snapshot with
        {
            BaseloadWatts = 0f,
            BatteryStoredWattDays = 360f,
            Generators = [generator with { WantSwitchOn = false }]
        };
        AssertRequest(Evaluate(snapshot), false, false, GridDecisionReason.BatteryHysteresisHold);
        AssertRequest(Evaluate(snapshot with { BatteryStoredWattDays = 350f }),
            true, true, GridDecisionReason.BatteryBelowTurnOn);
    }

    internal static void ShutdownKeepsEnoughCapacityInPriorityOrder()
    {
        var snapshot = BatteryGrid(80f) with
        {
            DemandWatts = 1200f,
            Generators = [Generator(50, true, 2f), Generator(10, true, 1f),
                Generator(40, true, 3f), Generator(20, true, 2f)]
        };
        var result = Evaluate(snapshot);
        Equal(GridDecisionReason.SurplusShuttingDown, result.GridReason, "Shutdown reason");
        Equal("10,20,40,50", string.Join(",", result.GeneratorDecisions.Select(decision => decision.ThingId)),
            "Decisions are returned in ID order");
        Equal("40,50", ChangedIds(result), "Highest priority shuts down first, with descending ID on a tie");
        Equal("10,20", string.Join(",", result.GeneratorDecisions.Where(decision => decision.DesiredSwitchOn)
            .Select(decision => decision.ThingId)), "Two generators stay online to cover the buffered deficit");
    }

    internal static void StartupPrefersCheaperGenerators()
    {
        var snapshot = BatteryGrid(30f) with
        {
            DemandWatts = 1700f,
            Generators = [Generator(2, false, 1f), Generator(1, false, 2f),
                Generator(8, false, 0f), Generator(7, false, 1f)]
        };
        Equal("2,8", ChangedIds(Evaluate(snapshot)), "Cheapest two requests satisfy demand, with ascending ID on a tie");
    }

    internal static void EmptyGeneratorDoesNotDisplaceFueledBackup()
    {
        var empty = Generator(1, true) with { NeedsSwitchOnToRefuel = true };
        var snapshot = BatteryGrid(30f) with { DemandWatts = 750f, Generators = [empty, Generator(2, false)] };
        Equal("2", ChangedIds(Evaluate(snapshot)), "An empty generator requested on cannot cover the load");

        snapshot = snapshot with
        {
            Generators = [empty with { SwitchIsOn = false, WantSwitchOn = false }, Generator(2, false)]
        };
        Equal("2", ChangedIds(Evaluate(snapshot)), "The fueled backup meets the target without a refuel request");
        Equal("1,2", ChangedIds(Evaluate(snapshot with { DemandWatts = 1500f })),
            "Request refueling when the fueled backup leaves an unmet deficit");
    }

    internal static void StartupStagesEmptyGeneratorsForRefueling()
    {
        var preferred = Generator(3, false, 1f) with { NeedsSwitchOnToRefuel = true };
        var other = Generator(2, false, 2f) with { NeedsSwitchOnToRefuel = true };
        var fueled = Generator(1, true);
        var snapshot = BatteryGrid(30f) with
        {
            DemandWatts = 1400f,
            Generators = [other, preferred, fueled]
        };

        var request = Evaluate(snapshot).GeneratorDecisions.Single(decision => decision.ShouldChange);
        Equal(preferred.ThingId, request.ThingId, "Only the preferred empty generator is needed for the 600 W shortfall");
        Equal(true, request.DesiredSwitchOn, "The preferred generator is switched on for refueling");
        Equal("", ChangedIds(Evaluate(snapshot with
        {
            Generators = [other, preferred with { WantSwitchOn = true }, fueled]
        })), "The pending refuel request covers the recovery plan on the next evaluation");
    }

    internal static void EmptyGeneratorCanFinishRefuelingWhenSurplusReturns()
    {
        var generator = Generator(1, true) with { NeedsSwitchOnToRefuel = true };
        var snapshot = BatteryGrid(80f) with { BaseloadWatts = 1500f, Generators = [generator] };
        AssertRequest(Evaluate(snapshot), true, false, GridDecisionReason.SurplusMet);

        snapshot = snapshot with
        {
            Generators = [generator with { NeedsSwitchOnToRefuel = false }]
        };
        AssertRequest(Evaluate(snapshot), false, true, GridDecisionReason.SurplusShuttingDown);
    }

    internal static void StartupMinimizesGeneratorCountWithMixedRatings()
    {
        var snapshot = BatteryGrid(30f) with
        {
            DemandWatts = 800f,
            Generators = [Generator(1, false) with { RatedOutputWatts = 500f },
                Generator(2, false) with { RatedOutputWatts = 500f }, Generator(3, false)]
        };
        Equal("3", ChangedIds(Evaluate(snapshot)), "One 1,000 W generator covers the buffered deficit");

        snapshot = snapshot with
        {
            DemandWatts = 1300f,
            Generators = [Generator(1, false, 5f) with { RatedOutputWatts = 1200f },
                Generator(2, false, 1f) with { RatedOutputWatts = 900f },
                Generator(3, false, 2f) with { RatedOutputWatts = 600f }]
        };
        Equal("2,3", ChangedIds(Evaluate(snapshot)), "Among feasible pairs, the lowest total priority score wins");
    }

    internal static void ShutdownMinimizesGeneratorCountWithMixedRatings()
    {
        var snapshot = BatteryGrid(80f) with
        {
            DemandWatts = 800f,
            Generators = [Generator(1, true) with { RatedOutputWatts = 500f },
                Generator(2, true) with { RatedOutputWatts = 500f }, Generator(3, true)]
        };
        Equal("1,2", ChangedIds(Evaluate(snapshot)), "The single 1,000 W generator stays requested on");
    }

    internal static void StartupPrefersViablePriorityAcrossSelectionLimit()
    {
        foreach (int count in new[] { 16, 17 })
        {
            var snapshot = BatteryGrid(30f) with
            {
                DemandWatts = 800f,
                Generators = MixedRatingsAtSelectionLimit(count, false)
            };
            Equal("2", ChangedIds(Evaluate(snapshot)), $"With {count} candidates, start the preferred 1,000 W unit");
            Equal("1,2", ChangedIds(Evaluate(snapshot with { DemandWatts = 1900f })),
                $"With {count} candidates, add the 1,200 W unit when two 1,000 W units cannot cover the target");
        }
    }

    internal static void ShutdownPrefersViablePriorityAcrossSelectionLimit()
    {
        foreach (int count in new[] { 16, 17 })
        {
            var snapshot = BatteryGrid(80f) with
            {
                DemandWatts = 800f,
                Generators = MixedRatingsAtSelectionLimit(count, true)
            };
            var result = Evaluate(snapshot);
            Equal(2, result.GeneratorDecisions.Single(decision => decision.DesiredSwitchOn).ThingId,
                $"With {count} candidates, keep only the preferred 1,000 W unit");
            Equal(true, result.GeneratorDecisions.Single(decision => decision.ThingId == 1).ShouldChange,
                $"With {count} candidates, request shutdown of the 1,200 W unit");
        }
    }

    private static ManagedGeneratorSnapshot[] MixedRatingsAtSelectionLimit(int count, bool on)
        => Enumerable.Range(2, count - 1)
            .Select(id => Generator(id, on, 1f))
            .Prepend(Generator(1, on, 5f) with { RatedOutputWatts = 1200f })
            .ToArray();

    internal static void SmartForecastStartsOnlyWhenReserveIsThreatened()
    {
        var snapshot = SunsetGrid(90f);
        AssertRequest(Evaluate(snapshot), false, false, GridDecisionReason.SurplusMet);
        AssertRequest(Evaluate(snapshot with { BatteryStoredWattDays = 550f }),
            true, true, GridDecisionReason.SunsetForecastDeficit);

        var outsideLead = SunsetGrid(55f) with
        {
            CurrentSolarWatts = 999f,
            SolarForecast = Enumerable.Range(1, 16)
                .Select(hour => new SolarForecastSample(hour, hour <= 5 ? 1200f : 0f))
                .ToArray()
        };
        AssertRequest(Evaluate(outsideLead), false, false, GridDecisionReason.SurplusMet);

        var withinLead = outsideLead with
        {
            SolarForecast = outsideLead.SolarForecast
                .Where(sample => sample.HoursAhead > 4f)
                .Select(sample => sample with { HoursAhead = sample.HoursAhead - 4f })
                .ToArray()
        };
        AssertRequest(Evaluate(withinLead), true, true, GridDecisionReason.SunsetForecastDeficit);
    }

    internal static void AlwaysOnAtNightStartsEvenWithFullNightReserve()
        => AssertRequest(Evaluate(SunsetGrid(90f), NightStrategy.AlwaysOnAtNight),
            true, true, GridDecisionReason.AlwaysOnAtNightDeficit);

    internal static void NightForecastShedsExcessCapacityWhenCharged()
    {
        var snapshot = BatteryGrid(90f) with
        {
            DemandWatts = 1200f,
            SolarForecast = [new(2f, 0f)],
            Generators = [Generator(50, true, 2f), Generator(10, true, 1f),
                Generator(40, true, 3f), Generator(20, true, 2f)]
        };
        var result = Evaluate(snapshot, NightStrategy.AlwaysOnAtNight);
        Equal(GridDecisionReason.SurplusShuttingDown, result.GridReason, "Excess capacity can be shed at night");
        Equal("40,50", ChangedIds(result), "The two preferred generators cover the night deficit");

        result = Evaluate(snapshot with
        {
            CurrentTick = 1100,
            Generators = [Generator(50, true, 2f), Generator(10, true, 1f),
                Generator(40, true, 3f) with { LastToggleTick = 1000 }, Generator(20, true, 2f)]
        }, NightStrategy.AlwaysOnAtNight);
        Equal("20,50", ChangedIds(result), "Only one additional generator is needed while generator 40 cools down");
        Equal(true, result.GeneratorDecisions.Single(decision => decision.ThingId == 40).HeldByCooldown,
            "The cooldown holds generator 40 on");
    }

    internal static void SmartForecastAccountsForBatteryChargeEfficiency()
    {
        var snapshot = SunsetGrid(50f) with
        {
            SolarForecast = [new(1f, 3400f), new(2f, 0f), new(6.5f, 0f)]
        };
        AssertRequest(Evaluate(snapshot), true, true, GridDecisionReason.SunsetForecastDeficit);
        AssertRequest(Evaluate(snapshot with { BatteryChargeEfficiency = 1f }),
            false, false, GridDecisionReason.SurplusMet);
    }

    internal static void BatteryThresholdOnlySkipsSunsetStartup()
        => AssertRequest(Evaluate(SunsetGrid(55f), NightStrategy.BatteryThresholdOnly),
            false, false, GridDecisionReason.SurplusMet);

    internal static void WindSmoothingPreventsShutdownOnBriefSpike()
    {
        var snapshot = BatteryGrid(80f) with
        {
            CurrentWindWatts = 2400f,
            SmoothedWindWatts = 0f,
            Generators = [Generator(1, true)]
        };
        var result = Evaluate(snapshot);
        Equal(600f, result.NewSmoothedWindWatts, "Brief spike is smoothed");
        AssertRequest(result, true, false, GridDecisionReason.SurplusMet);
        AssertRequest(Evaluate(snapshot with { SmoothedWindWatts = 2400f }),
            false, true, GridDecisionReason.SurplusShuttingDown);
    }

    internal static void CooldownHoldsSurplusShutdownUntilExpiry()
    {
        var snapshot = BatteryGrid(80f) with
        {
            BaseloadWatts = 1200f,
            CurrentTick = 4749,
            Generators = [Generator(1, true) with { LastToggleTick = 1000 }]
        };
        var result = Evaluate(snapshot);
        AssertRequest(result, true, false, GridDecisionReason.SurplusMet);
        Equal(true, result.GeneratorDecisions.Single().HeldByCooldown, "Shutdown is held one tick before expiry");
        AssertRequest(Evaluate(snapshot with { CurrentTick = 4750 }),
            false, true, GridDecisionReason.SurplusShuttingDown);
    }

    internal static void SmartForecastRespectsCooldownUntilCurrentDeficit()
    {
        var snapshot = SunsetGrid(55f) with
        {
            CurrentTick = 1100,
            Generators = [Generator(1, false) with { LastToggleTick = 1000 }]
        };
        var result = Evaluate(snapshot);
        AssertRequest(result, false, false, GridDecisionReason.SunsetForecastDeficit);
        Equal(true, result.GeneratorDecisions.Single().HeldByCooldown, "Forecast alone respects cooldown");

        foreach (var (strategy, reason) in new[]
        {
            (NightStrategy.SmartForecast, GridDecisionReason.SunsetForecastDeficit),
            (NightStrategy.AlwaysOnAtNight, GridDecisionReason.AlwaysOnAtNightDeficit)
        })
        {
            result = Evaluate(snapshot with { CurrentSolarWatts = 999f }, strategy);
            AssertRequest(result, false, false, reason);
            Equal(true, result.GeneratorDecisions.Single().HeldByCooldown,
                "A 1 W deficit cannot drain the available reserve headroom during cooldown");

            var reserveAtRisk = snapshot with { CurrentSolarWatts = 0f, BatteryStoredWattDays = 360f };
            AssertRequest(Evaluate(reserveAtRisk, strategy), true, true, reason);
            AssertRequest(Evaluate(reserveAtRisk with { CurrentTick = 4749 }, strategy), false, false, reason);
            AssertRequest(Evaluate(snapshot with { CurrentSolarWatts = 999f, BatteryStoredWattDays = 350f }, strategy),
                true, true, GridDecisionReason.BatteryBelowTurnOn);
        }
    }

    internal static void LowBatteryStillPreStartsForSunset()
    {
        var snapshot = BatteryGrid(35f) with
        {
            CurrentSolarWatts = 1400f,
            SolarForecast = [new(2f, 0f)]
        };
        AssertRequest(Evaluate(snapshot, NightStrategy.SmartForecast),
            true, true, GridDecisionReason.BatteryBelowTurnOn);
        AssertRequest(Evaluate(snapshot, NightStrategy.AlwaysOnAtNight),
            true, true, GridDecisionReason.BatteryBelowTurnOn);
        AssertRequest(Evaluate(snapshot, NightStrategy.BatteryThresholdOnly),
            false, false, GridDecisionReason.BatteryBelowTurnOn);
    }

    internal static void LowBatteryBypassesStartupCooldown()
    {
        var snapshot = BatteryGrid(35f) with
        {
            CurrentTick = 1100,
            Generators = [Generator(1, false) with { LastToggleTick = 1000 }]
        };
        AssertRequest(Evaluate(snapshot), true, true, GridDecisionReason.BatteryBelowTurnOn);
        AssertRequest(Evaluate(snapshot with { BatteryStoredWattDays = 150f }),
            true, true, GridDecisionReason.EmergencyLowBattery);
    }

    internal static void NoBatteryGridMaintainsSurplusBuffer()
    {
        var snapshot = new PowerNetSnapshot
        {
            DemandWatts = 800f,
            BaseloadWatts = 999f,
            Generators = [Generator(1, true)]
        };
        AssertRequest(Evaluate(snapshot), true, false, GridDecisionReason.SurplusMet);
        AssertRequest(Evaluate(snapshot with { BaseloadWatts = 1000f }),
            false, true, GridDecisionReason.SurplusShuttingDown);
        AssertRequest(Evaluate(snapshot with
        {
            BaseloadWatts = 799f,
            CurrentTick = 1100,
            Generators = [Generator(1, false) with { LastToggleTick = 1000 }]
        }), true, true, GridDecisionReason.NoBatteryDeficit);
    }

    internal static void NoBatteryGridCanPreStartWithinLeadWindow()
    {
        var snapshot = new PowerNetSnapshot
        {
            DemandWatts = 1000f,
            CurrentSolarWatts = 1400f,
            SolarForecast = [new(2f, 1100f), new(4f, 0f)],
            Generators = [Generator(1, false)]
        };
        AssertRequest(Evaluate(snapshot), true, true, GridDecisionReason.NoBatteryDeficit);
        AssertRequest(Evaluate(snapshot with { SolarForecast = [new(2.01f, 0f)] }),
            false, false, GridDecisionReason.SurplusMet);
        AssertRequest(Evaluate(snapshot, NightStrategy.BatteryThresholdOnly),
            false, false, GridDecisionReason.SurplusMet);
    }

    internal static void FallingWindOnBatterylessGridKeepsRunningGenerator()
    {
        var snapshot = new PowerNetSnapshot
        {
            DemandWatts = 1000f,
            CurrentWindWatts = 0f,
            SmoothedWindWatts = 1600f,
            Generators = [Generator(1, true)]
        };
        AssertRequest(Evaluate(snapshot), true, false, GridDecisionReason.SurplusMet);
    }

    internal static void FallingWindOnBatterylessGridStartsIdleGeneratorImmediately()
    {
        var snapshot = new PowerNetSnapshot
        {
            DemandWatts = 1000f,
            CurrentWindWatts = 0f,
            SmoothedWindWatts = 1600f,
            CurrentTick = 1100,
            Generators = [Generator(1, false) with { LastToggleTick = 1000 }]
        };
        AssertRequest(Evaluate(snapshot), true, true, GridDecisionReason.NoBatteryDeficit);
    }

    internal static void EclipseStartsGeneratorsImmediately()
    {
        var snapshot = BatteryGrid(90f) with
        {
            IsEclipseActive = true,
            CurrentTick = 1100,
            Generators = [Generator(1, false) with { LastToggleTick = 1000 }]
        };
        AssertRequest(Evaluate(snapshot, NightStrategy.BatteryThresholdOnly),
            true, true, GridDecisionReason.EclipseDeficit);
    }

    internal static void SolarFlarePreservesPendingFlickRequests()
    {
        var snapshot = BatteryGrid(10f) with
        {
            IsSolarFlareActive = true,
            IsEclipseActive = true,
            Generators = [Generator(2, false) with { SwitchIsOn = true },
                Generator(1, true) with { SwitchIsOn = false }]
        };
        var result = Evaluate(snapshot);
        Equal(GridDecisionReason.SolarFlarePaused, result.GridReason, "Flare takes priority");
        Equal("", ChangedIds(result), "Flare suppresses all change requests");
        Equal(true, result.GeneratorDecisions[0].DesiredSwitchOn, "Pending startup stays requested");
        Equal(false, result.GeneratorDecisions[1].DesiredSwitchOn, "Pending shutdown stays requested");
    }

    internal static void ExcludedGeneratorsRetainPlayerIntent()
    {
        var manual = Generator(1, true) with { ManualOverrideActive = true };
        var optedOut = Generator(2, false) with { AutoManageEnabled = false };
        var snapshot = BatteryGrid(10f) with
        {
            BaseloadWatts = 300f,
            Generators = [manual, optedOut, Generator(3, false)]
        };
        var result = Evaluate(snapshot);
        Equal("3", ChangedIds(result), "Only the eligible generator can cover the remaining deficit");
        Equal(new GeneratorDecision(1, false, true, false, false, "Manual override"),
            result.GeneratorDecisions[0], "Preserve manual request");
        Equal(new GeneratorDecision(2, false, false, false, false, "Auto-manage off"),
            result.GeneratorDecisions[1], "Preserve opt-out request");
        Equal(GridDecisionReason.NoManagedGenerators,
            Evaluate(snapshot with { Generators = [manual, optedOut] }).GridReason, "All generators are excluded");
    }

    internal static void InvalidPowerInputsDoNotHideAnUnbufferedDeficit()
    {
        var snapshot = BatteryGrid(80f) with
        {
            BatteryCapacityWattDays = float.PositiveInfinity,
            BaseloadWatts = float.NaN,
            CurrentSolarWatts = -100f,
            CurrentWindWatts = 200f,
            SmoothedWindWatts = float.NaN,
            Generators = [Generator(2, false), Generator(1, true) with { RatedOutputWatts = float.PositiveInfinity }]
        };
        var result = Evaluate(snapshot);
        Equal(GridDecisionReason.NoBatteryDeficit, result.GridReason, "Invalid capacity cannot cover a deficit");
        Equal("2", ChangedIds(result), "Invalid generation cannot cover demand");
        Equal(200f, result.NewSmoothedWindWatts, "Invalid wind history falls back to current wind");
    }

    private static PowerNetSnapshot BatteryGrid(float percent) => new()
    {
        HasBatteries = true,
        BatteryCapacityWattDays = 1000f,
        BatteryStoredWattDays = percent * 10f,
        DemandWatts = 1000f,
        Generators = [Generator(1, false)]
    };

    private static PowerNetSnapshot SunsetGrid(float percent) => BatteryGrid(percent) with
    {
        CurrentSolarWatts = 1200f,
        SolarForecast = [new(1f, 1200f), new(2f, 0f), new(12f, 0f)]
    };

    private static ManagedGeneratorSnapshot Generator(int id, bool on, float priority = 0f) => new()
    {
        ThingId = id,
        RatedOutputWatts = 1000f,
        PriorityScore = priority,
        SwitchIsOn = on,
        WantSwitchOn = on,
        AutoManageEnabled = true
    };

    private static PowerGridDecision Evaluate(PowerNetSnapshot snapshot, NightStrategy strategy = NightStrategy.SmartForecast)
        => PowerGridEvaluator.Evaluate(snapshot, new PowerControlConfig { NightStrategy = strategy });

    private static string ChangedIds(PowerGridDecision result)
        => string.Join(",", result.GeneratorDecisions.Where(decision => decision.ShouldChange)
            .Select(decision => decision.ThingId));

    private static void AssertRequest(PowerGridDecision result, bool desiredOn, bool shouldChange, GridDecisionReason reason)
    {
        Equal(reason, result.GridReason, "Grid decision");
        var generator = result.GeneratorDecisions.Single();
        Equal(desiredOn, generator.DesiredSwitchOn, "Desired switch state");
        Equal(shouldChange, generator.ShouldChange, "Switch request change");
    }
}
