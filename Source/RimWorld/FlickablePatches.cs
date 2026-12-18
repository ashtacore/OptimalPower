using System;
using System.Collections.Generic;
using HarmonyLib;
using OptimalPower.Core;
using RimWorld;
using Verse;

namespace OptimalPower.RimWorldAdapter;

[HarmonyPatch]
internal static class FlickablePatches
{
    [HarmonyPostfix]
    [HarmonyPatch(typeof(CompFlickable), nameof(CompFlickable.CompGetGizmosExtra))]
    private static void AddGeneratorGizmos(CompFlickable __instance, ref IEnumerable<Gizmo> __result)
    {
        // Keep the original enumerable for everything outside the selected, eligible path.
        if (__result is not null && GetSelectedGeneratorMapComponent(__instance) is { } mapComponent)
        {
            __result = WithGeneratorGizmos(__result, __instance, mapComponent);
        }
    }

    // RimWorld 1.7 inherits this virtual method from ThingComp without an override on CompFlickable.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(ThingComp), nameof(CompFlickable.CompInspectStringExtra))]
    private static void AddGeneratorStatus(ThingComp __instance, ref string? __result)
    {
        if (__instance is not CompFlickable flickable ||
            GetSelectedGeneratorMapComponent(flickable) is not { } mapComponent)
        {
            return;
        }

        string status = GetGeneratorStatus(flickable.parent, mapComponent);
        __result = string.IsNullOrEmpty(__result) ? status : __result + "\n" + status;
    }

    private static OptimalPowerMapComponent? GetSelectedGeneratorMapComponent(CompFlickable? flickable)
    {
        // The live toxifier flag needs no normalization or per-call configuration snapshot.
        if (flickable?.parent is not { Spawned: true, Map: { } map } parent ||
            Find.Selector?.IsSelected(parent) != true ||
            !GeneratorEligibility.IsManagedGenerator(parent, OptimalPowerMod.Settings?.ManageToxifierGenerators == true,
                out _, out var managedFlickable, out _, out _) ||
            !ReferenceEquals(managedFlickable, flickable))
        {
            return null;
        }

        return map.GetComponent<OptimalPowerMapComponent>();
    }

    private static IEnumerable<Gizmo> WithGeneratorGizmos(IEnumerable<Gizmo> originalGizmos,
        CompFlickable flickable, OptimalPowerMapComponent mapComponent)
    {
        int thingId = flickable.parent.thingIDNumber;
        foreach (Gizmo gizmo in originalGizmos)
        {
            // Vanilla binds both delegates to this component and assigns the power toggle hotkey.
            if (gizmo is Command_Toggle toggle && toggle.hotKey == KeyBindingDefOf.Command_TogglePower &&
                toggle.toggleAction is Action originalAction && ReferenceEquals(originalAction.Target, flickable) &&
                ReferenceEquals(toggle.isActive?.Target, flickable))
            {
                toggle.toggleAction = () =>
                {
                    originalAction();
                    mapComponent.SetManualOverride(thingId, true);
                };
            }

            yield return gizmo;
        }

        bool IsActive() => mapComponent.IsAutoManageEnabled(thingId) && !mapComponent.IsManualOverrideActive(thingId);

        yield return new Command_Toggle
        {
            defaultLabel = "Auto-manage power",
            defaultDesc = !mapComponent.IsAutoManageEnabled(thingId)
                ? "Auto-management is disabled for this generator. Click to enable."
                : mapComponent.IsManualOverrideActive(thingId)
                    ? "Auto-management is paused because this generator was manually flicked. Click to resume automatic management."
                    : "OptimalPower automatically toggles this generator based on renewable power, battery reserves, and sunset forecasts. Click to disable.",
            icon = TexCommand.DesirePower,
            isActive = IsActive,
            toggleAction = () =>
            {
                bool enable = !IsActive();
                mapComponent.SetAutoManageEnabled(thingId, enable);
                mapComponent.SetManualOverride(thingId, false);
                if (enable)
                {
                    mapComponent.ClearCooldown(thingId);
                }
            }
        };
    }

    private static string GetGeneratorStatus(ThingWithComps parent, OptimalPowerMapComponent mapComponent)
    {
        int thingId = parent.thingIDNumber;
        if (!mapComponent.IsAutoManageEnabled(thingId))
        {
            return "OptimalPower: Auto-manage off";
        }

        if (mapComponent.IsManualOverrideActive(thingId))
        {
            return "OptimalPower: Manual override (re-enable Auto-manage to resume)";
        }

        if (!GeneratorEligibility.IsOperationalForAutomation(parent))
        {
            return "OptimalPower: Auto (unavailable — broken down)";
        }

        if (!GeneratorEligibility.CanProducePower(parent, out bool needsSwitchOnToRefuel) && !needsSwitchOnToRefuel)
        {
            return "OptimalPower: Auto (unavailable — cannot produce power)";
        }

        if (mapComponent.TryGetLatestDecision(thingId, out var decision))
        {
            string reason = decision.Reason;
            if (reason == PowerGridEvaluator.HoldingCurrentRequest &&
                mapComponent.TryGetLatestGridSummary(thingId, out string? summary))
            {
                reason = summary;
            }

            return $"OptimalPower: Auto — {(decision.DesiredSwitchOn ? "On" : "Off")} ({reason})";
        }

        return "OptimalPower: Auto (pending evaluation)";
    }
}
