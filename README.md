<p align="center">
  <img src="Icon.png" alt="Casualties: Unknown Steam Deck Overhaul Logo" width="180" />
</p>

<h1 align="center">Casualties: Unknown — Steam Deck Overhaul (v1.1)</h1>

<p align="center">
  A complete Steam Deck overhaul for <b>Casualties: Unknown</b>, built specifically around the Deck's <code>1280×800</code> screen, dual sticks, rear paddles, and linear haptic motors. Features pixel-snapped camera zoom, persistent aim-ring targeting, tether-based quick looting with a 6-slot placement wheel, full gamepad navigation across all major menus, native XInput vibration, and an in-game Steam Deck settings tab.
</p>

---

## Screenshots

<p align="center">
  <img src="preview1.png" alt="Steam Deck Overhaul Preview 1" width="49%" />
  <img src="preview2.png" alt="Steam Deck Overhaul Preview 2" width="49%" />
</p>

---

## Key Features

- **Smart Quick Loot & Placement Wheel**: Highlight nearby items with tether lines, cycle targets with `LB`/`RB`, and place items directly via a 6-slot wheel showing container weight/capacity (e.g. `4.9/5.0u`).
- **Two-Panel Trade Menu Navigation**: Seamlessly swap D-Pad focus between your radial inventory and the trader's shop/action buttons with `Y`—no popup clutter, plus `Hold X` to sell items safely without accidental floor drops.
- **Liquid Transfer Gamepad Controls**: Auto-focuses the confirm checkmark (`A` to pour immediately) and adjusts volume in `5 mL` steps via `D-Pad Left/Right` with smooth hold acceleration.
- **Native Crafting Search OSK**: Navigate to the crafting search bar with `D-Pad` and press `A` to open Steam Deck's native floating on-screen keyboard.
- **Layer Transition & Ending Fixes**: `D-Pad Left/Right` quick choices on the layer-end screen (`Save & Quit` / `Continue`) with on-screen hints, and gamepad skip support on the Layer 11 surface art screen.
- **Tuned World Controls & Camera**: Pixel-snapped camera zoom, persistent aim-ring targeting, and clean game speed stepping (no accidental slow-mo below `1x`).
- **Native XInput Haptics**: Custom linear-actuator rumble patterns across combat, injuries, medical actions, radiation, and world events.

---

## Requirements

- **BepInEx 5.4.23.6 (Windows x64)**
  [Direct download](https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip)

---

## Installation on Steam Deck

1. Switch to **Desktop Mode**, download `BepInEx_win_x64_5.4.23.6.zip`, and extract its contents into your **Casualties Unknown** game folder.
2. In Steam, open the game's **Properties → Launch Options** and add:
   ```text
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```
3. Extract `CUSteamDeckMod_v1.1.zip` into the root **Casualties Unknown** directory so the DLL sits at:
   ```text
   BepInEx/plugins/CUSteamDeckMod.dll
   ```
4. Launch the game once so BepInEx generates its config file, then close it. Open `BepInEx/config/BepInEx.cfg` and set `HideManagerGameObject` under `[Chainloader]` to `true`:
   ```ini
   HideManagerGameObject = true
   ```
   *(Required — set to `false` by default.)*

---

## Steam Deck Controls

### Back Paddles (bind in Steam Input)
| Paddle | Key | Action |
| :--- | :--- | :--- |
| **L4** | `V` | Hold to smoothly zoom camera out to 100% |
| **L5** | `B` | Bark |
| **R4** | `T` | Drop item from active hand |
| **R5** | `X` | Toggle Ragdoll |

### Core Layout
| Input | In World | In Menus |
| :--- | :--- | :--- |
| **Left Stick** | Move | Move items (Inventory) / slow-drag medical items while holding `A` (Health) |
| **Right Stick** | Aim within persistent ring around character | Select slot in Quick Loot wheel / free cursor fallback |
| **R3** | Toggle free mouse cursor | Automatically enabled in menus |
| **RT / LT** | Attack (`RT`) / Interact & UI click (`LT`) | UI click (`LT`) — works with rebound attack keys |
| **A / B / X / Y** | Jump (`A`), Back / Pause (`B`), Swap Hands (`X`), Inventory / Quick Loot (`Y`) | Confirm (`A`), Back / Close (`B`), Sleep (`X` in Health), Exercise (`Y` in Health), Switch Shop ↔ Inv (`Y` in Trade) |
| **LB / RB** | Highlight nearby items with tether lines & cycle targets (`Y` opens 6-slot wheel) | — |
| **D-Pad** | Left/Right: Game speed `−/+` 1 step (clamped at `1x`), Up: `Ctrl`, Down: `Shift` | Slot / recipe / trader list navigation |

### Contextual Menu Shortcuts
- **Trade Menu**: `Y` toggles D-Pad focus between your inventory and the shop (`D-Pad Right` jumps to the trader's vertical action buttons, `A` buys/interacts, `Hold X` sells from your inventory).
- **Liquid Transfer**: `D-Pad Left / Right` adjusts volume by `±5 mL` (hold to accelerate), `A` confirms the checkmark immediately, `B` cancels.
- **Crafting Search**: Move to the search bar with `D-Pad` and press `A` to open Steam Deck's native on-screen keyboard.
- **Layer-End Screen**: `D-Pad Left` = Save & Quit, `D-Pad Right` = Continue / Next Layer.
- **Layer 11 Surface Art**: Press a gamepad button (e.g., `A`) to advance past the ending art screen.

---

## Native Haptic Feedback

Custom XInput rumble patterns tuned for Steam Deck's linear actuators:

- **Health & Status**: Heavy thud on sudden pain spikes, passive sharp buzz while exerted/exhausted, subtle swells while applying bandages, heartbeat micro-ticks in the Health menu, and a tense rising pulse during **Last Stand**.
- **Injuries & Impacts**: Differentiated feedback for hard impacts/falls, dislocations, broken bones, and dismemberment.
- **Weapons & Explosions**: Scaling rolling rumble when firing firearms (pistols, rifles, shotguns) and during nearby explosions (dynamite, mines, exploding turrets), plus a dry double-thud on **gun jams**.
- **World & Environment**: Micro-ticks when breaking blocks, crisp taps on killing hostile creatures, sharp buzz when shaking a Medcrate lock in the wrong spot, rolling rumble during earthquakes, and sporadic Geiger-counter micro-ticks when exposed to **radiation**.

---

## Configuration

Open **Settings → Steam Deck** directly in-game to configure:
- Vibration toggle and **Vibration Intensity** slider (`0%–100%`, default `100%`) with instant live test pulses
- `RingAimSensitivity`, `FreeMouseSensitivity`, and `MedicalDragSensitivity`
- Camera zoom multiplier and back paddle keybinds (with **Reset to Defaults**)

You can also edit `BepInEx/config/CUSteamDeckMod.cfg` manually after launching the game once.
