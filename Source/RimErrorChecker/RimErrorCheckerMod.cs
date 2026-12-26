using HarmonyLib;
using RimErrorChecker.Core;
using RimErrorChecker.UI;
using UnityEngine;
using Verse;

namespace RimErrorChecker;

public sealed class RimErrorCheckerMod : Mod
{
    public const string HarmonyId = "jgraham.rimerrorchecker";

    public static RimErrorCheckerSettings Settings { get; private set; } = new();

    public RimErrorCheckerMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<RimErrorCheckerSettings>();

        var harmony = new Harmony(HarmonyId);
        harmony.PatchAll(typeof(RimErrorCheckerMod).Assembly);

        ErrorStore.BackfillExistingMessages();
        Log.Message("[RimErrorChecker] Initialized (RimWorld 1.6 / 1.7).");
    }

    public override string SettingsCategory() => "RimErrorChecker";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var listing = new Listing_Standard();
        listing.Begin(inRect);

        listing.Label($"Captured Errors: {ErrorStore.ErrorCount}");
        listing.Label($"Captured Warnings: {ErrorStore.WarningCount}");
        listing.Label($"Muted: {MuteRegistry.MutedModCount} mods, {MuteRegistry.MutedErrorCount} errors");
        listing.Gap(10f);

        listing.CheckboxLabeled("Show mini-HUD on Main Menu", ref Settings.ShowHudOnMainMenu, "Appears only when unmuted errors exist (or warnings if enabled below). Works with Dev Mode OFF.");
        listing.CheckboxLabeled("Show mini-HUD in-game", ref Settings.ShowHudInGame, "Draggable compact badge during gameplay. Left-click to open, right-click or × to dismiss.");
        listing.CheckboxLabeled("Show mini-HUD for yellow warnings too", ref Settings.ShowHudForWarnings, "Off by default (red errors only).");
        listing.CheckboxLabeled("Auto-open Error Checker on startup errors", ref Settings.AutoOpenOnStartupErrors, "Off by default to stay non-intrusive.");

        listing.Gap(12f);

        if (listing.ButtonText("Reset HUD Position"))
        {
            Settings.ResetHudPosition();
            ErrorHudOverlay.ResetDismiss();
        }

        if (listing.ButtonText("Clear All Muted"))
        {
            MuteRegistry.ClearAll();
            Settings.Write();
            ErrorHudOverlay.ResetDismiss();
        }

        if (listing.ButtonText("Open Error Checker Window"))
        {
            Find.WindowStack.Add(new Dialog_ErrorChecker());
        }

        if (listing.ButtonText("Re-analyze Startup Errors"))
        {
            ErrorStore.BackfillExistingMessages();
            ErrorStore.ReanalyzeAll();
        }

        listing.Gap(8f);
        listing.Label("Tip: Set an optional toggle hotkey in Options → Keyboard Configuration → RimErrorChecker.");

        listing.End();
    }
}

[StaticConstructorOnStartup]
internal static class RimErrorCheckerStartup
{
    static RimErrorCheckerStartup()
    {
        ErrorStore.BackfillExistingMessages();
        ErrorStore.ReanalyzeAll();

        ErrorStore.GetLiveSummary(out var unmutedErrors, out _, out _);
        if (RimErrorCheckerMod.Settings.AutoOpenOnStartupErrors && unmutedErrors > 0)
        {
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Find.WindowStack != null && !Find.WindowStack.IsOpen<Dialog_ErrorChecker>())
                {
                    Find.WindowStack.Add(new Dialog_ErrorChecker());
                }
            });
        }
    }
}
