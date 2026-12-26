using RimWorld;
using Verse;

namespace RimErrorChecker.UI;

[DefOf]
public static class RimErrorCheckerKeyBindings
{
    public static KeyBindingDef? RimErrorChecker_ToggleWindow;

    static RimErrorCheckerKeyBindings()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(RimErrorCheckerKeyBindings));
    }
}
