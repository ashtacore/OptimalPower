using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OptimalPower.Core;
using RimWorld;
using Verse;

namespace OptimalPower.RimWorldAdapter;

public static class FlickController
{
    private delegate ref bool WantSwitchOnAccessor(CompFlickable flickable);

    private static readonly WantSwitchOnAccessor? wantSwitchOn = ResolveAccessor();

    public static bool GetWantSwitchOn(CompFlickable flickable)
        => wantSwitchOn is { } accessor ? accessor(flickable) : flickable.SwitchIsOn != flickable.WantsFlick();

    public static bool ApplyDesiredState(CompFlickable flickable, bool desiredOn, SwitchingMode mode)
    {
        if (wantSwitchOn is not { } accessor || flickable.parent.Map is not { } map)
        {
            return false;
        }

        ref bool requestedOn = ref accessor(flickable);
        bool instant = mode == SwitchingMode.InstantAutoSwitch;
        bool requestChanged = requestedOn != desiredOn;
        bool switchChanged = instant && flickable.SwitchIsOn != desiredOn;
        var designations = map.designationManager;
        bool wasDesignated = designations.DesignationOn(flickable.parent, DesignationDefOf.Flick) is not null;
        bool needsFlick = !instant && flickable.SwitchIsOn != desiredOn;
        if (!requestChanged && !switchChanged && wasDesignated == needsFlick)
        {
            return false;
        }

        requestedOn = desiredOn;
        if (instant)
        {
            flickable.SwitchIsOn = desiredOn;
        }

        FlickUtility.UpdateFlickDesignation(flickable.parent);
        return requestChanged || switchChanged ||
            wasDesignated != (designations.DesignationOn(flickable.parent, DesignationDefOf.Flick) is not null);
    }

    private static WantSwitchOnAccessor? ResolveAccessor()
    {
        try
        {
            var accessor = ResolveHarmonyAccessor();
            if (accessor is not null)
            {
                return accessor;
            }

            Log.Error("[OptimalPower] Could not resolve CompFlickable.wantSwitchOn. Automatic flicking is disabled.");
        }
        catch (Exception exception)
        {
            Log.Error($"[OptimalPower] Could not resolve CompFlickable.wantSwitchOn. Automatic flicking is disabled. {exception}");
        }

        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WantSwitchOnAccessor? ResolveHarmonyAccessor()
    {
        var accessor = AccessTools.FieldRefAccess<CompFlickable, bool>("wantSwitchOn");
        return accessor is null ? null : accessor.Invoke;
    }
}
