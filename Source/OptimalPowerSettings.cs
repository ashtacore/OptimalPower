using OptimalPower.Core;
using Verse;

namespace OptimalPower;

public sealed class OptimalPowerSettings : ModSettings
{
    private static readonly PowerControlConfig Defaults = new();

    public float BatteryTurnOffPct = Defaults.BatteryTurnOffPct;
    public float BatteryTurnOnPct = Defaults.BatteryTurnOnPct;
    public NightStrategy NightStrategy = Defaults.NightStrategy;
    public SwitchingMode SwitchingMode = Defaults.SwitchingMode;
    public float SunsetLeadHours = Defaults.SunsetLeadHours;
    public float SurplusBufferWatts = Defaults.SurplusBufferWatts;
    public float CooldownHours = Defaults.CooldownHours;
    public float WindSmoothingAlpha = Defaults.WindSmoothingAlpha;
    public bool ManageToxifierGenerators = Defaults.ManageToxifierGenerators;
    public bool DebugLogging;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref BatteryTurnOffPct, nameof(BatteryTurnOffPct), Defaults.BatteryTurnOffPct);
        Scribe_Values.Look(ref BatteryTurnOnPct, nameof(BatteryTurnOnPct), Defaults.BatteryTurnOnPct);
        Scribe_Values.Look(ref NightStrategy, nameof(NightStrategy), Defaults.NightStrategy);
        Scribe_Values.Look(ref SwitchingMode, nameof(SwitchingMode), Defaults.SwitchingMode);
        Scribe_Values.Look(ref SunsetLeadHours, nameof(SunsetLeadHours), Defaults.SunsetLeadHours);
        Scribe_Values.Look(ref SurplusBufferWatts, nameof(SurplusBufferWatts), Defaults.SurplusBufferWatts);
        Scribe_Values.Look(ref CooldownHours, nameof(CooldownHours), Defaults.CooldownHours);
        Scribe_Values.Look(ref WindSmoothingAlpha, nameof(WindSmoothingAlpha), Defaults.WindSmoothingAlpha);
        Scribe_Values.Look(ref ManageToxifierGenerators, nameof(ManageToxifierGenerators),
            Defaults.ManageToxifierGenerators);
        Scribe_Values.Look(ref DebugLogging, nameof(DebugLogging), false);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            ApplyNormalized(ToConfig());
    }

    public PowerControlConfig ToConfig() => new PowerControlConfig
    {
        BatteryTurnOffPct = BatteryTurnOffPct,
        BatteryTurnOnPct = BatteryTurnOnPct,
        NightStrategy = NightStrategy,
        SwitchingMode = SwitchingMode,
        SunsetLeadHours = SunsetLeadHours,
        SurplusBufferWatts = SurplusBufferWatts,
        CooldownHours = CooldownHours,
        WindSmoothingAlpha = WindSmoothingAlpha,
        ManageToxifierGenerators = ManageToxifierGenerators
    }.Normalized();

    public void ApplyNormalized(PowerControlConfig config)
    {
        BatteryTurnOffPct = config.BatteryTurnOffPct;
        BatteryTurnOnPct = config.BatteryTurnOnPct;
        NightStrategy = config.NightStrategy;
        SwitchingMode = config.SwitchingMode;
        SunsetLeadHours = config.SunsetLeadHours;
        SurplusBufferWatts = config.SurplusBufferWatts;
        CooldownHours = config.CooldownHours;
        WindSmoothingAlpha = config.WindSmoothingAlpha;
        ManageToxifierGenerators = config.ManageToxifierGenerators;
    }

    public void ResetToDefaults()
    {
        ApplyNormalized(Defaults);
        DebugLogging = false;
    }
}
