# RimErrorChecker

Lightweight in-game error companion for **RimWorld 1.6 & 1.7** (designed to complement **RimPy / RimSort**, not replace them).

## What It Adds Beyond RimPy's Log Analyzer
- **Live Harmony patch & conflict detection**: inspects `Harmony.GetPatchInfo()` on the live stack frame to name the patching mod(s) even when `Player.log` only shows a vanilla method.
- **Exact XML / `PatchOperation` source tracking**: hooks `ModContentPack.LoadDefs`, `LoadPatches`, `DirectXmlLoader`, and `PatchOperation.Apply` to capture the blamed mod, XML file path, and failing XPath while RimWorld loads.
- **Draggable mini-HUD (Dev Mode ON or OFF)**: stays hidden when there are 0 errors. When a red error fires on the Main Menu or in-game, a compact badge appears — left-click to open, drag anywhere (saved automatically), right-click or click `×` to dismiss until a new error arrives.
- **Zero-lag safeguards**: deduplicates repeat errors *before* walking the stack, rate-limits deep stack capture to 20/sec during error storms, and viewport-culls cards inside the viewer window.
- **RimPy / manual-edit bridge**: search/filter by text, confidence, or severity, **Copy PackageId** to disable in RimPy/RimSort, **Open Mod Folder** to inspect/edit files, or **Copy Report** as Markdown.

## Requirements & Load Order
- **RimWorld**: 1.6 or 1.7
- **Dependency**: Harmony (`brrainz.harmony`)
- **Recommended load order**: load `RimErrorChecker` immediately after `Harmony` so it captures startup XML/patch errors from mods below it.

## Installation
1. Download the release zip (or clone this repo).
2. Extract the folder into your RimWorld `Mods/` directory.
3. Enable **Harmony** and **RimErrorChecker** in your mod manager (RimPy/RimSort) or in-game Mods menu.

## Controls & Settings
- **Debug Log button**: `Error Checker (N)` inside RimWorld's Debug Log window.
- **Optional hotkey**: bind in *Options → Keyboard Configuration → RimErrorChecker* (unbound by default).
- **Mod Settings**: toggle Main Menu HUD, in-game HUD, yellow warnings on HUD (off by default), auto-open on startup errors (off by default), and Reset HUD Position.

## Build & Test
```powershell
dotnet build Source\RimErrorChecker\RimErrorChecker.csproj -c Release
dotnet test Tests\RimErrorChecker.Tests\RimErrorChecker.Tests.csproj -c Release
```
Builds output directly to `1.6\Assemblies\RimErrorChecker.dll` (`net472` / Harmony 2.4.3) and `1.7\Assemblies\RimErrorChecker.dll` (`net10.0` / Harmony 3).

## License
MIT — Copyright (c) 2026 JGraham.
