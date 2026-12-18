using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace OptimalPower;

[StaticConstructorOnStartup]
internal static class OptimalPowerBootstrap
{
    static OptimalPowerBootstrap()
    {
        try
        {
            ApplyHarmonyPatches();
        }
        catch (Exception exception)
        {
            Log.Error($"[OptimalPower] Failed to apply Harmony patches. {exception}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ApplyHarmonyPatches()
    {
        Version? version = typeof(Harmony).Assembly.GetName().Version;
        if (version?.Major != 3)
        {
            Log.Error($"[OptimalPower] Harmony 3 is required for patching. Detected version {version?.ToString() ?? "unknown"}.");
            return;
        }

        var harmony = new Harmony("ashtacore.optimalpower");
        harmony.PatchAll(Assembly.GetExecutingAssembly());
    }
}
