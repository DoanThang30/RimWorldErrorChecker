using HarmonyLib;
using LudeonTK;
using RimErrorChecker.Core;
using UnityEngine;
using Verse;

namespace RimErrorChecker.UI;

[HarmonyPatch(typeof(EditWindow_Log), nameof(EditWindow_Log.DoWindowContents))]
public static class DebugLogButtonPatch
{
    [HarmonyPostfix]
    public static void Postfix(Rect inRect)
    {
        try
        {
            var errCount = ErrorStore.ErrorCount;
            var label = errCount > 0 ? $"Error Checker ({errCount})" : "Error Checker";
            var buttonRect = new Rect(inRect.width - 205f, 0f, 165f, 24f);

            if (Widgets.ButtonText(buttonRect, label))
            {
                Find.WindowStack.Add(new Dialog_ErrorChecker());
            }
        }
        catch
        {
            // Never break RimWorld's built-in Debug Log window.
        }
    }
}
