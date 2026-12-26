# RimErrorChecker

Lightweight in-game error companion for **RimWorld 1.6 & 1.7** (designed to complement **RimSort**, not replace it).

## What It Adds Beyond RimSort
- **Live Harmony patch & conflict detection**: inspects `Harmony.GetPatchInfo()` on the live stack frame to name the patching mod(s) even when `Player.log` only shows a vanilla method, plus a dedicated **Harmony Conflicts** tab listing every method patched by 2+ mods (with `HIGH`/`MED`/`LOW` risk tags) before anything throws.
- **Active spam / TPS-killer indicator**: tracks rolling per-second error rates and flags live spam (`[SPAM 42/s]`) on both the viewer cards and the mini-HUD, sorting active spam to the top.
- **Exact XML / `PatchOperation` source tracking**: hooks `ModContentPack.LoadDefs`, `LoadPatches`, `DirectXmlLoader`, and `PatchOperation.Apply` to capture the blamed mod, XML file path, and failing XPath while RimWorld loads.
- **Per-mod & per-error mute list**: silence known harmless spam persistently in `ModSettings` so the mini-HUD stays clean (`Show Muted` toggle and `Clear All Muted` in settings).
- **Draggable mini-HUD (Dev Mode ON or OFF)**: stays hidden when there are 0 unmuted errors. When a red error fires on the Main Menu or in-game, a compact badge appears — left-click to open, drag anywhere (saved automatically), right-click or click `×` to dismiss until a new error arrives.
- **Zero-lag safeguards**: deduplicates repeat errors *before* walking the stack, rate-limits deep stack capture to 20/sec during error storms, and viewport-culls cards inside the viewer window.
- **RimSort / manual-edit bridge**: search/filter by text, confidence, severity, spam, or muted status; **Copy PackageId** to disable in RimSort; **Open Mod Folder** via allowlisted `file://` URI; **Copy Report** as Markdown; or **Save .md** to RimWorld's `SaveData/RimErrorChecker_Reports/` folder.

## Requirements & Load Order
- **RimWorld**: 1.6 or 1.7
- **Dependency**: Harmony (`brrainz.harmony`)
- **Recommended load order**: load `RimErrorChecker` immediately after `Harmony` so it captures startup XML/patch errors from mods below it.

## Installation
1. Download the release zip (or clone this repo).
2. Extract the folder into your RimWorld `Mods/` directory.
3. Enable **Harmony** and **RimErrorChecker** in your mod manager (RimSort) or in-game Mods menu.

## Controls & Settings
- **Debug Log button**: `Error Checker (N)` inside RimWorld's Debug Log window.
- **Optional hotkey**: bind in *Options → Keyboard Configuration → RimErrorChecker* (unbound by default).
- **Mod Settings**: toggle Main Menu HUD, in-game HUD, yellow warnings on HUD (off by default), auto-open on startup errors (off by default), **Reset HUD Position**, and **Clear All Muted**.

## Build & Test
```powershell
dotnet build Source\RimErrorChecker\RimErrorChecker.csproj -c Release -m:1
dotnet test Tests\RimErrorChecker.Tests\RimErrorChecker.Tests.csproj -c Release
```
Builds output directly to `1.6\Assemblies\RimErrorChecker.dll` (`net472` / Harmony 2.4.3) and `1.7\Assemblies\RimErrorChecker.dll` (`net10.0` / Harmony 3).

## License
MIT — Copyright (c) 2026 JGraham.
