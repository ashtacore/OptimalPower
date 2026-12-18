using System;
using OptimalPower.Core;
using UnityEngine;
using Verse;

namespace OptimalPower.RimWorldAdapter;

internal static class OptimalPowerSettingsWindow
{
    private const float MinimumBatteryGap = 0.05f;
    private static Vector2 scrollPosition;
    private static float lastViewHeight = 680f;

    public static void Draw(Rect inRect, OptimalPowerSettings settings)
    {
        GameFont previousFont = Text.Font;
        TextAnchor previousAnchor = Text.Anchor;
        Color previousColor = GUI.color;
        var viewRect = new Rect(0f, 0f, MathF.Max(0f, inRect.width - 20f),
            MathF.Max(inRect.height, lastViewHeight));

        try
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;

            Widgets.BeginScrollView(inRect, ref scrollPosition, viewRect);
            try
            {
                var listing = new Listing_Standard();
                listing.maxOneColumn = true;
                listing.Begin(viewRect);
                try
                {
                    DrawBatteryThresholds(listing, settings);
                    listing.GapLine();
                    DrawNightStrategy(listing, settings);
                    listing.GapLine();
                    DrawSwitchingSettings(listing, settings);
                    listing.GapLine();
                    DrawGeneratorSettings(listing, settings);

                    lastViewHeight = MathF.Max(inRect.height, listing.CurHeight + 24f);
                }
                finally
                {
                    listing.End();
                }
            }
            finally
            {
                Widgets.EndScrollView();
            }
        }
        finally
        {
            Text.Font = previousFont;
            Text.Anchor = previousAnchor;
            GUI.color = previousColor;
        }

        settings.ApplyNormalized(settings.ToConfig());
    }

    private static void DrawBatteryThresholds(Listing_Standard listing, OptimalPowerSettings settings)
    {
        listing.Label("Battery Thresholds");
        float turnOff = DrawSlider(listing, $"Turn-off threshold: {settings.BatteryTurnOffPct * 100f:0}%",
            settings.BatteryTurnOffPct, MinimumBatteryGap, 1f, 0.01f);
        if (turnOff != settings.BatteryTurnOffPct)
        {
            settings.BatteryTurnOffPct = turnOff;
            settings.BatteryTurnOnPct = MathF.Min(settings.BatteryTurnOnPct,
                MathF.Max(0f, turnOff - MinimumBatteryGap));
        }

        float turnOn = DrawSlider(listing, $"Turn-on threshold: {settings.BatteryTurnOnPct * 100f:0}%",
            settings.BatteryTurnOnPct, 0f, 1f - MinimumBatteryGap, 0.01f);
        if (turnOn != settings.BatteryTurnOnPct)
        {
            settings.BatteryTurnOnPct = turnOn;
            settings.BatteryTurnOffPct = MathF.Max(settings.BatteryTurnOffPct,
                MathF.Min(1f, turnOn + MinimumBatteryGap));
        }
    }

    private static void DrawNightStrategy(Listing_Standard listing, OptimalPowerSettings settings)
    {
        listing.Label("Night / Sunset Strategy");
        if (listing.RadioButton("Smart Forecast (Default)", settings.NightStrategy == NightStrategy.SmartForecast,
                tooltip: "Pre-start generators when batteries are forecast to reach the turn-on threshold overnight."))
            settings.NightStrategy = NightStrategy.SmartForecast;
        if (listing.RadioButton("Always On at Night", settings.NightStrategy == NightStrategy.AlwaysOnAtNight,
                tooltip: "Cover a nightfall power deficit regardless of battery charge."))
            settings.NightStrategy = NightStrategy.AlwaysOnAtNight;
        if (listing.RadioButton("Battery Threshold Only", settings.NightStrategy == NightStrategy.BatteryThresholdOnly,
                tooltip: "Disable sunset forecasting and respond to current grid conditions."))
            settings.NightStrategy = NightStrategy.BatteryThresholdOnly;

        settings.SunsetLeadHours = DrawSlider(listing, $"Sunset lead time: {settings.SunsetLeadHours:0.0#} h",
            settings.SunsetLeadHours, 0f, 8f, 0.25f);
    }

    private static void DrawSwitchingSettings(Listing_Standard listing, OptimalPowerSettings settings)
    {
        listing.Label("Switching Mode & Anti-Thrashing");
        if (listing.RadioButton("Colonist-flicked (Default)", settings.SwitchingMode == SwitchingMode.ColonistFlick,
                tooltip: "Create vanilla flick designations for colonists to carry out."))
            settings.SwitchingMode = SwitchingMode.ColonistFlick;
        if (listing.RadioButton("Instant auto-switch", settings.SwitchingMode == SwitchingMode.InstantAutoSwitch,
                tooltip: "Flip generator switches immediately without a colonist job."))
            settings.SwitchingMode = SwitchingMode.InstantAutoSwitch;

        settings.SurplusBufferWatts = DrawSlider(listing, $"Surplus safety buffer: {settings.SurplusBufferWatts:0} W",
            settings.SurplusBufferWatts, 0f, 5000f, 50f);
        settings.CooldownHours = DrawSlider(listing, $"Switching cooldown: {settings.CooldownHours:0.0#} h",
            settings.CooldownHours, 0f, 12f, 0.25f);
        settings.WindSmoothingAlpha = DrawSlider(listing,
            $"Wind smoothing responsiveness: {settings.WindSmoothingAlpha:0.00}",
            settings.WindSmoothingAlpha, 0.05f, 1f, 0.05f);
    }

    private static void DrawGeneratorSettings(Listing_Standard listing, OptimalPowerSettings settings)
    {
        listing.Label("Generators & Diagnostics");
        listing.CheckboxLabeled("Also manage Biotech Toxifier generators", ref settings.ManageToxifierGenerators,
            "Allow automation to switch eligible Biotech generators that produce pollution.");
        listing.CheckboxLabeled("Enable debug logging", ref settings.DebugLogging,
            "Log generator switching decisions to the RimWorld log.");
        listing.Gap();
        if (listing.ButtonText("Reset to Defaults"))
            settings.ResetToDefaults();
    }

    private static float DrawSlider(Listing_Standard listing, string label, float value,
        float minimum, float maximum, float step)
    {
        listing.Label(label);
        float selected = listing.Slider(value, minimum, maximum);
        return selected == value ? value : Math.Clamp(MathF.Round(selected / step) * step, minimum, maximum);
    }
}
