using System.Collections.Generic;
using RimErrorChecker.Core;
using Verse;

namespace RimErrorChecker;

public sealed class RimErrorCheckerSettings : ModSettings
{
    public bool ShowHudOnMainMenu = true;
    public bool ShowHudInGame = true;
    public bool ShowHudForWarnings = false;
    public bool AutoOpenOnStartupErrors = false;
    public float HudX = -1f;
    public float HudY = -1f;
    public List<string> MutedModIds = new();
    public List<string> MutedErrorKeys = new();

    public override void ExposeData()
    {
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            MutedModIds = MuteRegistry.ExportModIds();
            MutedErrorKeys = MuteRegistry.ExportErrorKeys();
        }

        Scribe_Values.Look(ref ShowHudOnMainMenu, "showHudOnMainMenu", true);
        Scribe_Values.Look(ref ShowHudInGame, "showHudInGame", true);
        Scribe_Values.Look(ref ShowHudForWarnings, "showHudForWarnings", false);
        Scribe_Values.Look(ref AutoOpenOnStartupErrors, "autoOpenOnStartupErrors", false);
        Scribe_Values.Look(ref HudX, "hudX", -1f);
        Scribe_Values.Look(ref HudY, "hudY", -1f);
        Scribe_Collections.Look(ref MutedModIds, "mutedModIds", LookMode.Value);
        Scribe_Collections.Look(ref MutedErrorKeys, "mutedErrorKeys", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            MutedModIds ??= new List<string>();
            MutedErrorKeys ??= new List<string>();
            MuteRegistry.LoadFrom(MutedModIds, MutedErrorKeys);
        }
    }

    public void ResetHudPosition()
    {
        HudX = -1f;
        HudY = -1f;
        Write();
    }
}
