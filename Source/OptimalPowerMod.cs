using OptimalPower.Core;
using Verse;

namespace OptimalPower;

public sealed class OptimalPowerMod : Mod
{
    public static PowerControlConfig CurrentConfig { get; internal set; } = new PowerControlConfig();
    public static bool DebugLogging { get; internal set; }

    public OptimalPowerMod(ModContentPack content) : base(content)
    {
    }

    public override string SettingsCategory() => "OptimalPower";
}
