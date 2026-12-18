using System;

namespace OptimalPower.Core;

public enum NightStrategy
{
    SmartForecast,
    AlwaysOnAtNight,
    BatteryThresholdOnly
}

public enum SwitchingMode
{
    ColonistFlick,
    InstantAutoSwitch
}

public sealed record PowerControlConfig
{
    private const float MinimumBatteryGap = 0.05f;
    private const float DefaultBatteryTurnOffPct = 0.45f;
    private const float DefaultBatteryTurnOnPct = 0.35f;
    private const float DefaultSunsetLeadHours = 2.0f;
    private const float DefaultSurplusBufferWatts = 200f;
    private const float DefaultCooldownHours = 1.5f;
    private const float DefaultWindSmoothingAlpha = 0.25f;

    public float BatteryTurnOffPct { get; init; } = DefaultBatteryTurnOffPct;
    public float BatteryTurnOnPct { get; init; } = DefaultBatteryTurnOnPct;
    public NightStrategy NightStrategy { get; init; } = NightStrategy.SmartForecast;
    public SwitchingMode SwitchingMode { get; init; } = SwitchingMode.ColonistFlick;
    public float SunsetLeadHours { get; init; } = DefaultSunsetLeadHours;
    public float SurplusBufferWatts { get; init; } = DefaultSurplusBufferWatts;
    public float CooldownHours { get; init; } = DefaultCooldownHours;
    public float WindSmoothingAlpha { get; init; } = DefaultWindSmoothingAlpha;
    public bool ManageToxifierGenerators { get; init; }

    public PowerControlConfig Normalized()
    {
        float turnOn = NormalizeFloat(BatteryTurnOnPct, DefaultBatteryTurnOnPct, 0f, 1f - MinimumBatteryGap);
        float turnOff = NormalizeFloat(BatteryTurnOffPct, DefaultBatteryTurnOffPct, MinimumBatteryGap, 1f);

        return this with
        {
            BatteryTurnOnPct = turnOn,
            BatteryTurnOffPct = Math.Max(turnOff, turnOn + MinimumBatteryGap),
            NightStrategy = Enum.IsDefined(NightStrategy) ? NightStrategy : NightStrategy.SmartForecast,
            SwitchingMode = Enum.IsDefined(SwitchingMode) ? SwitchingMode : SwitchingMode.ColonistFlick,
            SunsetLeadHours = NormalizeFloat(SunsetLeadHours, DefaultSunsetLeadHours, 0f, 8f),
            SurplusBufferWatts = NormalizeFloat(SurplusBufferWatts, DefaultSurplusBufferWatts, 0f, 5000f),
            CooldownHours = NormalizeFloat(CooldownHours, DefaultCooldownHours, 0f, 12f),
            WindSmoothingAlpha = NormalizeFloat(WindSmoothingAlpha, DefaultWindSmoothingAlpha, 0.05f, 1f)
        };
    }

    private static float NormalizeFloat(float value, float defaultValue, float min, float max)
        => float.IsFinite(value) ? Math.Clamp(value, min, max) : defaultValue;
}
