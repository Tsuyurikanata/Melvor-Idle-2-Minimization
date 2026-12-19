MINIMIZATION 0.13.0 - Melvor Idle 2 real mini window
=====================================================

What it does
------------
Shrinks the actual game window to 300x80, hides the full game view and its
background image, and shows a compact rounded HUD. The game keeps running
normally; nothing is written to your save.

HUD content
-----------
- Combat: two slim beveled health bars (player green, enemy red) with the
  value centered on each bar, styled after the game's own health bars.
- Thieving / Agility: a single player health bar, since those actions damage
  the player.
- All other actions: skill name, target, thin progress bar, percent, remaining
  time. Fishing and hunting report an indeterminate timer in the game, but the
  mod reads their real ActionTimer.Progress so the bar still advances.
- The "Eat" button (green #016101) appears ONLY for combat / thieving /
  agility, and triggers the game's manual-eat action. It is hidden for all
  other actions.

The HUD panel has rounded, anti-aliased corners and the window background is
transparent, so it appears as a small rounded floating card instead of a black
rectangle. Godot has no window-level corner-radius API, so the rounding is on
the HUD panel itself. The skill / Eat / restore chips use a 9-patch texture
with an exact 3px border and 3px rounded corners. StyleBoxFlat borders are
multiplied by the canvas scale compensation (~13.5x here), which turned a
"1px" border into a ~13px heavy frame; StyleBoxTexture keeps its margin pixels
at real screen size (same mechanism as the health bars). The game scales its
whole canvas down to the window, so the mod compensates for that scale to draw
the HUD in real, readable pixels (log line "HUD 缩放补偿").

IMPORTANT - transparency setup: per-pixel transparency must be enabled before
the game window is created, so the mod writes it into the game's override.cfg:
    [display]
    window/per_pixel_transparency/enabled=true
The correct Godot 4 key is display/window/... (NOT application/window/...).
If you uninstall the mod, you may remove those two lines from override.cfg.
On start, the log shows "透明诊断: 项目设置=True, 系统支持=True" when
transparency is available. If 系统支持=False, your GPU/driver does not support
transparent windows and the corners will stay black.

Language
--------
All built-in HUD labels follow the game's current locale: "Eat" / "Restore" /
"In Combat" etc. on an English interface, 进食 / 还原 / 战斗中 on a Chinese
( zh_* ) interface. The labels are re-evaluated on every HUD refresh, so
switching language in-game updates them live. Skill and target names always
come from the game itself.

Install
-------
Requires Melvor Mod Loader 0.3.x. Download the latest Minimization-v*.zip from
the GitHub or Gitee Releases page and extract it into the game root, so that
you end up with:
    Melvor Idle 2\mods\Minimization\Minimization.dll
Then start the game from Steam. The loader log (MelvorModLoader.log) should
show "Mod loaded: Minimization 0.13.0" and "4 mod(s) loaded".

The compiled DLL is not stored in this repo; it is shipped only as a release
zip. To build the zip yourself, run pack-release.ps1 (needs .NET 10 SDK).

Use
---
- Press Ctrl+M (also works while another program has focus: the mod polls the
  chord with Win32 GetAsyncKeyState when the game window is unfocused), or
  open the Mods menu (F1) and click "Minimization Mini Mode" /
  "Minimization 迷你模式", to switch between full and mini mode. The chord can
  be changed in the Mods menu; the unfocused poller follows the same chord.
- Drag anywhere on the panel to move the window. The mini-mode position is
  remembered: the next time you shrink, the window reappears where you last
  left it, not at the top-left corner.
- Click "Eat" (when visible) to eat the currently selected food.
- Click "Restore" in the bottom-right corner, or press the toggle key again,
  to restore the original window size, position, border, background and the
  full game screen.

Removing it
-----------
Delete the mods\Minimization folder. The source project is kept in
mods\Minimization\src and is not loaded by the game.

Notes
-----
- Built against Melvor Mod Loader 0.3.1 / Godot 4.8 and the game version
  installed on 19 December 2026. The game is in alpha; a game update may
  require a rebuild.
- The game view is a plain Node, not a CanvasItem, so the mod hides every
  visible canvas item under the root (except its own HUD) and restores their
  original state when leaving mini mode.
