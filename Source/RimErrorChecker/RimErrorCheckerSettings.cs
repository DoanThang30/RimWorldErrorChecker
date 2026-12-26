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

    public override void ExposeData()
    {
        Scribe_Values.Look(ref ShowHudOnMainMenu, "showHudOnMainMenu", true);
        Scribe_Values.Look(ref ShowHudInGame, "showHudInGame", true);
        Scribe_Values.Look(ref ShowHudForWarnings, "showHudForWarnings", false);
        Scribe_Values.Look(ref AutoOpenOnStartupErrors, "autoOpenOnStartupErrors", false);
        Scribe_Values.Look(ref HudX, "hudX", -1f);
        Scribe_Values.Look(ref HudY, "hudY", -1f);
    }

    public void ResetHudPosition()
    {
        HudX = -1f;
        HudY = -1f;
        Write();
    }
}
