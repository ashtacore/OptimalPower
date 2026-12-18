using System;
using System.Collections.Generic;
using OptimalPower.Core;

namespace OptimalPower.Tests;

internal static class Program
{
    private static int Main()
    {
        Action[] tests =
        [
            ClampsNumericSettings,
            ReplacesNonFiniteValues,
            EnforcesBatteryHysteresis,
            ReplacesUndefinedEnums,
            PreservesValidCustomSettings,
            PowerGridEvaluatorTests.BatteryHysteresisUsesInclusiveThresholds,
            PowerGridEvaluatorTests.ShutdownKeepsEnoughCapacityInPriorityOrder,
            PowerGridEvaluatorTests.StartupPrefersCheaperGenerators,
            PowerGridEvaluatorTests.EmptyGeneratorDoesNotDisplaceFueledBackup,
            PowerGridEvaluatorTests.StartupStagesEmptyGeneratorsForRefueling,
            PowerGridEvaluatorTests.EmptyGeneratorCanFinishRefuelingWhenSurplusReturns,
            PowerGridEvaluatorTests.StartupMinimizesGeneratorCountWithMixedRatings,
            PowerGridEvaluatorTests.ShutdownMinimizesGeneratorCountWithMixedRatings,
            PowerGridEvaluatorTests.StartupPrefersViablePriorityAcrossSelectionLimit,
            PowerGridEvaluatorTests.ShutdownPrefersViablePriorityAcrossSelectionLimit,
            PowerGridEvaluatorTests.SmartForecastStartsOnlyWhenReserveIsThreatened,
            PowerGridEvaluatorTests.SmartForecastAccountsForBatteryChargeEfficiency,
            PowerGridEvaluatorTests.AlwaysOnAtNightStartsEvenWithFullNightReserve,
            PowerGridEvaluatorTests.NightForecastShedsExcessCapacityWhenCharged,
            PowerGridEvaluatorTests.BatteryThresholdOnlySkipsSunsetStartup,
            PowerGridEvaluatorTests.WindSmoothingPreventsShutdownOnBriefSpike,
            PowerGridEvaluatorTests.CooldownHoldsSurplusShutdownUntilExpiry,
            PowerGridEvaluatorTests.SmartForecastRespectsCooldownUntilCurrentDeficit,
            PowerGridEvaluatorTests.LowBatteryStillPreStartsForSunset,
            PowerGridEvaluatorTests.LowBatteryBypassesStartupCooldown,
            PowerGridEvaluatorTests.NoBatteryGridMaintainsSurplusBuffer,
            PowerGridEvaluatorTests.NoBatteryGridCanPreStartWithinLeadWindow,
            PowerGridEvaluatorTests.FallingWindOnBatterylessGridKeepsRunningGenerator,
            PowerGridEvaluatorTests.FallingWindOnBatterylessGridStartsIdleGeneratorImmediately,
            PowerGridEvaluatorTests.EclipseStartsGeneratorsImmediately,
            PowerGridEvaluatorTests.SolarFlarePreservesPendingFlickRequests,
            PowerGridEvaluatorTests.ExcludedGeneratorsRetainPlayerIntent,
            PowerGridEvaluatorTests.InvalidPowerInputsDoNotHideAnUnbufferedDeficit
        ];

        int failures = 0;
        foreach (Action test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {exception}");
            }
        }

        Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
        return failures == 0 ? 0 : 1;
    }

    private static void ClampsNumericSettings()
    {
        var belowMinimum = new PowerControlConfig
        {
            BatteryTurnOffPct = -1f,
            BatteryTurnOnPct = -1f,
            SunsetLeadHours = -1f,
            SurplusBufferWatts = -1f,
            CooldownHours = -1f,
            WindSmoothingAlpha = -1f
        };
        var aboveMaximum = new PowerControlConfig
        {
            BatteryTurnOffPct = 2f,
            BatteryTurnOnPct = 2f,
            SunsetLeadHours = 9f,
            SurplusBufferWatts = 6000f,
            CooldownHours = 13f,
            WindSmoothingAlpha = 2f
        };

        Equal(new PowerControlConfig
        {
            BatteryTurnOffPct = 0.05f,
            BatteryTurnOnPct = 0f,
            SunsetLeadHours = 0f,
            SurplusBufferWatts = 0f,
            CooldownHours = 0f,
            WindSmoothingAlpha = 0.05f
        }, belowMinimum.Normalized(), "Lower numeric bounds");
        Equal(new PowerControlConfig
        {
            BatteryTurnOffPct = 1f,
            BatteryTurnOnPct = 0.95f,
            SunsetLeadHours = 8f,
            SurplusBufferWatts = 5000f,
            CooldownHours = 12f,
            WindSmoothingAlpha = 1f
        }, aboveMaximum.Normalized(), "Upper numeric bounds");
    }

    private static void ReplacesNonFiniteValues()
    {
        float[] nonFiniteValues = [float.NaN, float.PositiveInfinity, float.NegativeInfinity];
        var expected = new PowerControlConfig
        {
            BatteryTurnOffPct = 0.45f,
            BatteryTurnOnPct = 0.35f,
            SunsetLeadHours = 2f,
            SurplusBufferWatts = 200f,
            CooldownHours = 1.5f,
            WindSmoothingAlpha = 0.25f
        };

        foreach (float value in nonFiniteValues)
        {
            var config = new PowerControlConfig
            {
                BatteryTurnOffPct = value,
                BatteryTurnOnPct = value,
                SunsetLeadHours = value,
                SurplusBufferWatts = value,
                CooldownHours = value,
                WindSmoothingAlpha = value
            };

            Equal(expected, config.Normalized(), $"Defaults for {value}");
        }
    }

    private static void EnforcesBatteryHysteresis()
    {
        (float TurnOn, float TurnOff)[] thresholds =
        [
            (0.60f, 0.30f),
            (0.05f, 0.05f),
            (0.99f, 0.98f),
            (0.50f, 0.52f)
        ];

        foreach (var (turnOn, turnOff) in thresholds)
        {
            var normalized = new PowerControlConfig
            {
                BatteryTurnOnPct = turnOn,
                BatteryTurnOffPct = turnOff
            }.Normalized();

            True(
                normalized.BatteryTurnOffPct >= normalized.BatteryTurnOnPct + 0.05f,
                $"Minimum hysteresis gap for turn-on {turnOn} and turn-off {turnOff}");
            True(normalized.BatteryTurnOnPct is >= 0f and <= 0.95f, "Turn-on remains in range");
            True(normalized.BatteryTurnOffPct is >= 0.05f and <= 1f, "Turn-off remains in range");
        }
    }

    private static void ReplacesUndefinedEnums()
    {
        var normalized = new PowerControlConfig
        {
            NightStrategy = (NightStrategy)99,
            SwitchingMode = (SwitchingMode)(-1)
        }.Normalized();

        Equal(NightStrategy.SmartForecast, normalized.NightStrategy, "Night strategy fallback");
        Equal(SwitchingMode.ColonistFlick, normalized.SwitchingMode, "Switching mode fallback");
    }

    private static void PreservesValidCustomSettings()
    {
        var config = new PowerControlConfig
        {
            BatteryTurnOffPct = 0.80f,
            BatteryTurnOnPct = 0.65f,
            NightStrategy = NightStrategy.AlwaysOnAtNight,
            SwitchingMode = SwitchingMode.InstantAutoSwitch,
            SunsetLeadHours = 3f,
            SurplusBufferWatts = 750f,
            CooldownHours = 4f,
            WindSmoothingAlpha = 0.60f,
            ManageToxifierGenerators = true
        };

        Equal(config, config.Normalized(), "Valid custom settings");
    }

    internal static void Equal<T>(T expected, T actual, string context)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{context}. Expected {expected}, got {actual}.");
        }
    }

    private static void True(bool condition, string context)
    {
        if (!condition)
        {
            throw new InvalidOperationException(context);
        }
    }
}
