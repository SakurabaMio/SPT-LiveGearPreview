# Live Gear Preview

**English** | [简体中文](README_zh.md)

Replaces the static `character_pmc` silhouette behind the left equipment slots on the **GEAR** tab with the live, interactive 3D character model from the **OVERALL** screen for **SPT 4.1.6** .

## Features

- **Three Built-in Layouts (`Perimeter (Horizontal)` / `Perimeter (Vertical)` / `Vanilla`)**:
  - **`Perimeter (Horizontal)` (Default)**: Arranges equipment slots around the character with proportional scaling across resolutions, keeping the centered 3D operator (`Scale 1.10`, `X 0.20`, `Y -1.30`, `Z 5.00`) unobstructed.
  - **`Perimeter (Vertical)`**: Places primary weapon slots vertically (`90°` rotated icons and silhouettes, horizontal headers/stats preserved) along both sides of the character, with selectable **Vertical Weapon Orientation** (`Muzzle Up` / `Muzzle Down`).
  - **`Vanilla`**: Switch back to the classic EFT equipment slot layout anytime in `F12`.
- **Full Scope Support**: Works on the **GEAR** tab in the main menu / stash / hideout, in-raid inventory, and post-raid Scav loot transfer — without affecting looted enemy corpse panels (`ComplexStashPanel`).
- **Auto-Hide Vanilla Silhouette**: Automatically hides the `character_pmc` silhouette image behind your equipment slots without global `OnPopulateMesh` hooks or per-frame UI scans.
- **Interactive Camera Controls**:
  - Left-click drag on the open character area to rotate your PMC/Scav, with rotation memory and adjustable sensitivity.
  - Optional **Mouse Wheel Camera Control** (disabled by default): scroll wheel to zoom in/out and middle-mouse drag to pan vertically, matching the **OVERALL** screen.
- **Weapon Inspect Animations Toggle**: Disabled by default so the character holds a calm breathing idle stance; enable in `F12` to play random weapon inspect, reload, and gesture animations.
- **Real-Time Equipment & Weapon Sync**:
  - Helmets, armor, rigs, backpacks, eyewear, masks, headsets, armbands, and slung weapons update automatically via native `PlayerBody.SlotView` events.
  - Equipping, swapping, unequipping, or modding the weapon held in hands preloads missing bundles asynchronously via `ObjectsFactory.CreateItemAsync` and attaches the instantiated weapon directly.
- **Trilingual `F12` Menu**: Supports **English** (default), **中文**, and **Русский**, plus an optional GUI Slot Layout Editor at the bottom of `F12` with per-weapon-slot `Rotate 90°` toggle and JSON import/export.
- **Performance First**:
  - Zero per-frame UI hierarchy scans, and skips redundant slot layout rebuilds on tab switches.
  - Filters out non-visual weapon refreshes (ammo counts, durability), defers weapon swaps during active in-raid hands actions, and avoids passing non-weapon held items (meds, consumables, grenades) to `PlayerModelLoader`.
  - Keeps the hidden preview cached (`0 FPS` when closed) between `Tab` presses in both Stash and Raid (`Cache Preview During Raid`, default: on) and automatically releases raid resources at raid end via `GameWorld.Dispose`.

## Saving your layout

Open the Layout Editor from F12 on the GEAR page. After editing, click **Save 1**, **Save 2**, or **Save 3** to save and select a layout. The game reloads your selection on startup. Switch layouts with **Load 1–3** or the F12 layout menu. Optional auto-save starts off and applies to subsequent edits to the active Custom layout.

If you used **Save & Copy JSON** in a previous version, select **Custom 1** to load that file. Adjust model position, scale and yaw globally in F12. **Load Clipboard** also imports model settings included in a shared JSON file.

**Experimental DualWield support** lets you edit both holster slots independently when DualWield is installed. Screenshots and feedback are welcome.

## Installation

1. Close Escape from Tarkov.
2. Download `LiveGearPreview-1.4.0.zip` from [Releases](https://github.com/SakurabaMio/SPT-LiveGearPreview/releases) and extract it into your SPT root folder (so `LiveGearPreview.dll` lands in `BepInEx\plugins\LiveGearPreview.dll`).
3. Launch the game and press `F12` → **Live Gear Preview** to customize layout mode, weapon orientation, animations, wheel camera controls, visibility, rotation, scale, and offsets live.

## Configuration (`F12`)

- **General**: Language (`English` / `中文` / `Русский`), Enable 3D Gear Preview, Equipment Slot Layout (`Perimeter (Horizontal)` / `Perimeter (Vertical)` / `Vanilla` / `Custom 1–3`), Vertical Weapon Orientation (`Muzzle Up` / `Muzzle Down`).
- **Visibility**: Independent switches for Stash/Menu, In-Raid Inventory, Cache Preview During Raid (default on), and Scav Loot Transfer.
- **Appearance & Controls**: Auto-hide silhouette, Play Weapon Inspect Animations (default off), Mouse Wheel Camera Control (default off), remember rotation angle, drag sensitivity, initial yaw offset.
- **Transform**: Model scale (`1.10`) and X / Y / Z offsets (`0.20`, `-1.30`, `5.00`).
- **Layout Editor**: Optional in-game GUI slot layout editor.

## Building from Source

Run in Windows PowerShell:

```powershell
.\build.ps1
```

## License

MIT License — see [LICENSE](LICENSE).
