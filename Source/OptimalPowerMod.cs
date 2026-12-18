using OptimalPower.Core;
using OptimalPower.RimWorldAdapter;
using UnityEngine;
using Verse;

namespace OptimalPower;

public sealed class OptimalPowerMod : Mod
{
    public static OptimalPowerSettings? Settings { get; private set; }
    public static PowerControlConfig CurrentConfig => Settings?.ToConfig() ?? new PowerControlConfig();
    public static bool DebugLogging => Settings?.DebugLogging == true;

    public OptimalPowerMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<OptimalPowerSettings>();
    }

    public override string SettingsCategory() => "OptimalPower";

    public override void DoSettingsWindowContents(Rect inRect)
        => OptimalPowerSettingsWindow.Draw(inRect, Settings ?? GetSettings<OptimalPowerSettings>());

    public override void WriteSettings()
    {
        if (Settings is { } settings)
            settings.ApplyNormalized(settings.ToConfig());

        base.WriteSettings();
    }
}
