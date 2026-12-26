using System;
using HarmonyLib;
using RimErrorChecker.Core;
using UnityEngine;
using Verse;

namespace RimErrorChecker.UI;

[HarmonyPatch(typeof(UIRoot), nameof(UIRoot.UIRootOnGUI))]
public static class ErrorHudOverlay
{
    private const float PillHeight = 28f;
    private const float CloseBtnWidth = 22f;
    private const float DefaultRightMargin = 16f;
    private const float DefaultTopMargin = 16f;
    private const float DragThresholdSq = 25f;
    private const float RefreshIntervalSeconds = 0.5f;

    private static readonly Color BgErrorColor = new(0.24f, 0.08f, 0.08f, 0.90f);
    private static readonly Color BorderErrorColor = new(0.95f, 0.36f, 0.36f, 0.95f);
    private static readonly Color BgWarnColor = new(0.24f, 0.20f, 0.07f, 0.90f);
    private static readonly Color BorderWarnColor = new(0.95f, 0.78f, 0.28f, 0.95f);
    private static readonly Color BgSpamColor = new(0.35f, 0.05f, 0.05f, 0.95f);
    private static readonly Color BorderSpamColor = new(1f, 0.45f, 0.15f, 1f);

    private static int _cachedVersion = -1;
    private static int _cachedMuteVersion = -1;
    private static bool _cachedShowWarnings;
    private static float _nextRefreshTime;
    private static int _cachedErrors;
    private static int _cachedWarnings;
    private static bool _cachedHasSpam;
    private static string _cachedLabel = string.Empty;
    private static float _cachedPillWidth = 110f;

    private static bool _dismissed;
    private static int _dismissedErrors;
    private static int _dismissedWarnings;

    private static bool _dragging;
    private static bool _dragMoved;
    private static Vector2 _dragStartMouse;
    private static Vector2 _dragStartPos;

    public static void ResetDismiss()
    {
        _dismissed = false;
        _dismissedErrors = 0;
        _dismissedWarnings = 0;
    }

    [HarmonyPostfix]
    public static void Postfix()
    {
        try
        {
            var ev = Event.current;
            if (ev == null)
            {
                return;
            }

            // Optional toggle hotkey (works in Main Menu and in-game, Dev Mode ON or OFF).
            if (ev.type == EventType.KeyDown &&
                GUIUtility.keyboardControl == 0 &&
                RimErrorCheckerKeyBindings.RimErrorChecker_ToggleWindow != null &&
                RimErrorCheckerKeyBindings.RimErrorChecker_ToggleWindow.KeyDownEvent)
            {
                ToggleWindow();
                ev.Use();
                return;
            }

            var settings = RimErrorCheckerMod.Settings;
            var state = Current.ProgramState;
            var allowedOnScreen =
                (state == ProgramState.Entry && settings.ShowHudOnMainMenu) ||
                (state == ProgramState.Playing && settings.ShowHudInGame);

            if (!allowedOnScreen)
            {
                return;
            }

            var version = ErrorStore.Version;
            var muteVersion = MuteRegistry.Version;
            var now = Time.realtimeSinceStartup;
            var needsRefresh =
                version != _cachedVersion ||
                muteVersion != _cachedMuteVersion ||
                settings.ShowHudForWarnings != _cachedShowWarnings ||
                (_cachedHasSpam && now >= _nextRefreshTime);

            if (needsRefresh)
            {
                RefreshCache(version, muteVersion, settings.ShowHudForWarnings, now);
            }

            if (_cachedErrors == 0 && (!settings.ShowHudForWarnings || _cachedWarnings == 0))
            {
                _dismissed = false;
                _dismissedErrors = 0;
                _dismissedWarnings = 0;
                return;
            }

            if (_dismissed)
            {
                if (_cachedErrors > _dismissedErrors || (settings.ShowHudForWarnings && _cachedWarnings > _dismissedWarnings))
                {
                    _dismissed = false;
                }
                else
                {
                    return;
                }
            }

            var maxX = Math.Max(0f, Verse.UI.screenWidth - _cachedPillWidth);
            var maxY = Math.Max(0f, Verse.UI.screenHeight - PillHeight);
            var posX = settings.HudX >= 0f ? Mathf.Clamp(settings.HudX, 0f, maxX) : Math.Max(0f, Verse.UI.screenWidth - _cachedPillWidth - DefaultRightMargin);
            var posY = settings.HudY >= 0f ? Mathf.Clamp(settings.HudY, 0f, maxY) : DefaultTopMargin;

            var pillRect = new Rect(posX, posY, _cachedPillWidth, PillHeight);
            var closeRect = new Rect(pillRect.xMax - CloseBtnWidth, pillRect.y, CloseBtnWidth, PillHeight);

            HandleInput(ev, pillRect, closeRect, posX, posY, maxX, maxY, settings);

            if (ev.type == EventType.Repaint)
            {
                DrawPill(pillRect, closeRect);
            }
        }
        catch
        {
            // Never disrupt RimWorld UI rendering.
        }
    }

    private static void RefreshCache(int version, int muteVersion, bool showWarnings, float now)
    {
        _cachedVersion = version;
        _cachedMuteVersion = muteVersion;
        _cachedShowWarnings = showWarnings;
        _nextRefreshTime = now + RefreshIntervalSeconds;

        ErrorStore.GetLiveSummary(out _cachedErrors, out _cachedWarnings, out _cachedHasSpam, showWarnings);

        string baseLabel;
        if (_cachedErrors > 0 && showWarnings && _cachedWarnings > 0)
        {
            baseLabel = $"! {_cachedErrors}E  {_cachedWarnings}W";
        }
        else if (_cachedErrors > 0)
        {
            baseLabel = _cachedErrors == 1 ? "! 1 Error" : $"! {_cachedErrors} Errors";
        }
        else if (showWarnings && _cachedWarnings > 0)
        {
            baseLabel = _cachedWarnings == 1 ? "! 1 Warning" : $"! {_cachedWarnings} Warnings";
        }
        else
        {
            baseLabel = string.Empty;
        }

        _cachedLabel = !string.IsNullOrEmpty(baseLabel) && _cachedHasSpam
            ? $"{baseLabel} [SPAM]"
            : baseLabel;

        if (!string.IsNullOrEmpty(_cachedLabel))
        {
            var oldFont = Text.Font;
            Text.Font = GameFont.Small;
            var textWidth = Text.CalcSize(_cachedLabel).x;
            Text.Font = oldFont;
            _cachedPillWidth = Mathf.Max(92f, textWidth + 24f + CloseBtnWidth);
        }
    }

    private static void HandleInput(
        Event ev,
        Rect pillRect,
        Rect closeRect,
        float posX,
        float posY,
        float maxX,
        float maxY,
        RimErrorCheckerSettings settings)
    {
        if (ev.type == EventType.MouseDown && pillRect.Contains(ev.mousePosition))
        {
            if (ev.button == 1 || closeRect.Contains(ev.mousePosition))
            {
                _dismissed = true;
                _dismissedErrors = _cachedErrors;
                _dismissedWarnings = _cachedWarnings;
                _dragging = false;
                ev.Use();
                return;
            }

            if (ev.button == 0)
            {
                _dragging = true;
                _dragMoved = false;
                _dragStartMouse = ev.mousePosition;
                _dragStartPos = new Vector2(posX, posY);
                ev.Use();
            }
        }
        else if (ev.type == EventType.MouseDrag && _dragging)
        {
            var delta = ev.mousePosition - _dragStartMouse;
            if (!_dragMoved && delta.sqrMagnitude >= DragThresholdSq)
            {
                _dragMoved = true;
            }

            if (_dragMoved)
            {
                settings.HudX = Mathf.Clamp(_dragStartPos.x + delta.x, 0f, maxX);
                settings.HudY = Mathf.Clamp(_dragStartPos.y + delta.y, 0f, maxY);
            }

            ev.Use();
        }
        else if (ev.type == EventType.MouseUp && _dragging)
        {
            _dragging = false;
            if (_dragMoved)
            {
                settings.Write();
            }
            else
            {
                ToggleWindow();
            }

            ev.Use();
        }
    }

    private static void DrawPill(Rect pillRect, Rect closeRect)
    {
        Color bg;
        Color border;
        if (_cachedHasSpam)
        {
            bg = BgSpamColor;
            border = BorderSpamColor;
        }
        else if (_cachedErrors > 0)
        {
            bg = BgErrorColor;
            border = BorderErrorColor;
        }
        else
        {
            bg = BgWarnColor;
            border = BorderWarnColor;
        }

        var oldFont = Text.Font;
        var oldAnchor = Text.Anchor;
        var oldColor = GUI.color;
        var oldWrap = Text.WordWrap;

        try
        {
            Widgets.DrawBoxSolidWithOutline(pillRect, bg, border);

            Text.Font = GameFont.Small;
            Text.WordWrap = false;
            Text.Anchor = TextAnchor.MiddleCenter;

            GUI.color = border;
            var labelRect = new Rect(pillRect.x + 6f, pillRect.y, pillRect.width - CloseBtnWidth - 8f, pillRect.height);
            Widgets.Label(labelRect, _cachedLabel);

            GUI.color = Color.white;
            Widgets.Label(closeRect, "×");
        }
        finally
        {
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            Text.WordWrap = oldWrap;
            GUI.color = oldColor;
        }
    }

    private static void ToggleWindow()
    {
        if (Find.WindowStack == null)
        {
            return;
        }

        if (Find.WindowStack.IsOpen<Dialog_ErrorChecker>())
        {
            Find.WindowStack.TryRemove(typeof(Dialog_ErrorChecker));
        }
        else
        {
            Find.WindowStack.Add(new Dialog_ErrorChecker());
        }
    }
}
