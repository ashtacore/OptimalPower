using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using OptimalPower.Core;
using RimWorld;
using Verse;

namespace OptimalPower.RimWorldAdapter;

public sealed class OptimalPowerMapComponent : MapComponent
{
    private const int EvalIntervalTicks = 180;

    private readonly Dictionary<PowerNet, float> smoothedWindByNet = new();
    private readonly Dictionary<int, int> lastToggleTickByThingId = new();
    private readonly Dictionary<int, GeneratorDecision> latestDecisionByThingId = new();
    private readonly Dictionary<int, string> latestGridSummaryByThingId = new();
    private readonly Dictionary<int, CompFlickable> flickablesByThingId = new();
    private readonly List<GameCondition> activeConditions = new();
    private readonly HashSet<PowerNet> liveNets = new();
    private readonly Func<int, bool> isAutoManageEnabled;
    private readonly Func<int, bool> isManualOverrideActive;
    private readonly Func<int, int> getLastToggleTick;

    private HashSet<int> disabledAutoManageIds = new();
    private HashSet<int> manualOverrideIds = new();

    public OptimalPowerMapComponent(Map map) : base(map)
    {
        isAutoManageEnabled = IsAutoManageEnabled;
        isManualOverrideActive = IsManualOverrideActive;
        getLastToggleTick = GetLastToggleTick;
    }

    public bool IsAutoManageEnabled(int thingId) => !disabledAutoManageIds.Contains(thingId);

    public void SetAutoManageEnabled(int thingId, bool enabled)
    {
        if (enabled)
        {
            disabledAutoManageIds.Remove(thingId);
        }
        else
        {
            disabledAutoManageIds.Add(thingId);
        }

        latestDecisionByThingId.Remove(thingId);
    }

    public bool IsManualOverrideActive(int thingId) => manualOverrideIds.Contains(thingId);

    public void SetManualOverride(int thingId, bool active)
    {
        if (active)
        {
            manualOverrideIds.Add(thingId);
        }
        else
        {
            manualOverrideIds.Remove(thingId);
        }

        latestDecisionByThingId.Remove(thingId);
    }

    public void ClearCooldown(int thingId) => lastToggleTickByThingId.Remove(thingId);

    public bool TryGetLatestDecision(int thingId, [NotNullWhen(true)] out GeneratorDecision? decision)
        => latestDecisionByThingId.TryGetValue(thingId, out decision);

    public bool TryGetLatestGridSummary(int thingId, [NotNullWhen(true)] out string? summary)
        => latestGridSummaryByThingId.TryGetValue(thingId, out summary);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Collections.Look(ref disabledAutoManageIds, "disabledAutoManageIds", LookMode.Value);
        Scribe_Collections.Look(ref manualOverrideIds, "manualOverrideIds", LookMode.Value);
        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            disabledAutoManageIds ??= new HashSet<int>();
            manualOverrideIds ??= new HashSet<int>();
            smoothedWindByNet.Clear();
            lastToggleTickByThingId.Clear();
            latestDecisionByThingId.Clear();
            latestGridSummaryByThingId.Clear();
            liveNets.Clear();
            flickablesByThingId.Clear();
        }
    }

    public override void MapComponentTick()
    {
        int currentTick = Find.TickManager.TicksGame;
        if ((currentTick + map.uniqueID) % EvalIntervalTicks != 0)
        {
            return;
        }

        PowerControlConfig config = OptimalPowerMod.CurrentConfig.Normalized();
        latestDecisionByThingId.Clear();
        latestGridSummaryByThingId.Clear();

        foreach (PowerNet net in map.powerNetManager.AllNetsListForReading)
        {
            liveNets.Add(net);
            float? smoothedWind = smoothedWindByNet.TryGetValue(net, out float previousWind) ? previousWind : null;
            var snapshot = PowerNetSnapshotMapper.BuildSnapshot(map, net, config, smoothedWind, isAutoManageEnabled,
                isManualOverrideActive, getLastToggleTick, activeConditions, flickablesByThingId);
            var decision = PowerGridEvaluator.Evaluate(snapshot, config);
            smoothedWindByNet[net] = decision.NewSmoothedWindWatts;

            foreach (var generatorDecision in decision.GeneratorDecisions)
            {
                int thingId = generatorDecision.ThingId;
                latestDecisionByThingId[thingId] = generatorDecision;
                latestGridSummaryByThingId[thingId] = decision.StatusSummary;
                if (!generatorDecision.ShouldChange || !flickablesByThingId.TryGetValue(thingId, out var flickable) ||
                    !FlickController.ApplyDesiredState(flickable, generatorDecision.DesiredSwitchOn, config.SwitchingMode))
                {
                    continue;
                }

                lastToggleTickByThingId[thingId] = currentTick;
                if (OptimalPowerMod.DebugLogging)
                {
                    string state = generatorDecision.DesiredSwitchOn ? "on" : "off";
                    Log.Message($"[OptimalPower] Requested {flickable.parent.LabelShort} #{thingId} {state} ({generatorDecision.Reason}).");
                }
            }
        }

        // Dictionary.Remove permits removing the current entry during enumeration on .NET 10.
        foreach (PowerNet net in smoothedWindByNet.Keys)
        {
            if (!liveNets.Contains(net))
            {
                smoothedWindByNet.Remove(net);
            }
        }

        foreach (int thingId in lastToggleTickByThingId.Keys)
        {
            if (!flickablesByThingId.ContainsKey(thingId))
            {
                lastToggleTickByThingId.Remove(thingId);
            }
        }

        liveNets.Clear();
        flickablesByThingId.Clear();
    }

    private int GetLastToggleTick(int thingId)
        => lastToggleTickByThingId.TryGetValue(thingId, out int tick) ? tick : int.MinValue;
}
