# Live Gear Preview

**English** | [简体中文](README_zh.md)

Replaces the static `character_pmc` silhouette behind the left equipment slots on the **GEAR** tab with the live, interactive 3D character model from the **OVERALL** screen for **SPT 4.1.6** .

## Features

- **Full Scope Support**: Works on the **GEAR** tab in the main menu / stash / hideout, in-raid inventory, and post-raid Scav loot transfer — without affecting looted enemy corpse panels (`ComplexStashPanel`).
- **Auto-Hide Vanilla Silhouette**: Automatically hides the `character_pmc` silhouette image behind your equipment slots without global `OnPopulateMesh` hooks or per-frame UI scans.
- **Drag-to-Rotate**: Left-click and drag on the open character area between equipment slots to rotate your PMC/Scav, with optional rotation memory and adjustable sensitivity.
- **Real-Time Equipment & Weapon Sync**:
  - Helmets, armor, rigs, backpacks, eyewear, masks, headsets, armbands, and slung weapons update automatically via native `PlayerBody.SlotView` events.
  - Equipping, swapping, unequipping, or modding the weapon held in hands asynchronously preloads missing bundles via `ObjectsFactory.CreateItemAsync` and immediately updates the character pose and held weapon model.
- **Performance First**:
  - Zero per-frame UI hierarchy scans.
  - Suspends (`SetActive(false)`) when switching tabs inside `InventoryScreen` (`GEAR <-> HEALTH <-> OVERALL <-> TASKS`) for instant zero-reload resume.
  - Releases `PlayerModelView`, asset bundles, `RenderTexture`, and pooled weapons immediately upon closing `InventoryScreen` so in-raid FPS and VRAM are unaffected.

## Installation

1. Close Escape from Tarkov.
2. Download `LiveGearPreview-1.0.0.zip` from [Releases](https://github.com/SakurabaMio/SPT-LiveGearPreview/releases) and extract it into your SPT root folder (so `LiveGearPreview.dll` lands in `BepInEx\plugins\LiveGearPreview.dll`).
3. Launch the game and press `F12` → **Live Gear Preview** to customize visibility, rotation, scale, and offsets live.

## Configuration (`F12`)

- **Visibility**: Independent switches for Stash/Menu, In-Raid Inventory, and Scav Loot Transfer.
- **Appearance & Controls**: Auto-hide silhouette, remember rotation angle, drag sensitivity, initial yaw offset.
- **Transform**: Model scale and X / Y / Z offsets.

## Building from Source

Run in Windows PowerShell:

```powershell
.\build.ps1
```

## License

MIT License — see [LICENSE](LICENSE).
