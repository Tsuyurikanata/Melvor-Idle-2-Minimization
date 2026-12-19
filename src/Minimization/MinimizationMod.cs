using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.GameMenus;
using MelvorModLoader;

namespace Minimization;

/// <summary>
/// Melvor Idle 2 real mini window with a compact, readable HUD.
/// Shows current action/progress, dual health bars in combat, or the player's
/// own health in thieving/agility. A food button appears only for those three
/// action types. Nothing is written to the save.
/// </summary>
public sealed class MinimizationMod : IMod
{
    // Dark palette close to the game's own UI. Borders reuse the same slim beveled
    // style as the health bars (dark edge + top highlight), no gold frame.
    private static readonly Color StripEdge = new(0.03f, 0.035f, 0.045f);
    private static readonly Color StripHi = new(0.16f, 0.17f, 0.21f);
    private static readonly Color StripTop = new(0.075f, 0.08f, 0.105f);
    private static readonly Color StripBottom = new(0.04f, 0.045f, 0.06f);
    private static readonly Color SkillBg = new(0.13f, 0.22f, 0.38f);
    private static readonly Color SkillTop = new(0.18f, 0.31f, 0.50f);
    private static readonly Color PanelFill = new(0.09f, 0.10f, 0.13f);
    // Same-hue slim edges: much softer than the near-black StripEdge, so the
    // skill/food/restore chips read as thin frames instead of heavy outlines.
    private static readonly Color SkillEdge = new Color(0.13f, 0.22f, 0.38f).Darkened(0.45f);
    private static readonly Color FoodEdge = new Color(0x01 / 255f, 0x61 / 255f, 0x01 / 255f).Darkened(0.5f);
    private static readonly Color TextMain = new(0.95f, 0.94f, 0.90f);
    private static readonly Color TextDim = new(0.70f, 0.72f, 0.76f);
    private static readonly Color Gold = new(0.95f, 0.80f, 0.35f);
    private static readonly Color FoodGreen = new(0x01 / 255f, 0x61 / 255f, 0x01 / 255f); // #016101

    private ModContext _ctx = null!;
    private ModWindow _window = null!;
    private CanvasLayer _layer = null!;
    private PanelContainer _panel = null!;
    private PanelContainer _skillBox = null!;
    private Label _skill = null!;
    private Label _target = null!;
    private Label _detail = null!;
    private Button _eat = null!;
    private Button _restore = null!;
    private HBoxContainer _progressRow = null!;
    private ProgressBar _bar = null!;
    private Label _percent = null!;
    private VBoxContainer _hpRow = null!;
    private Control _playerHost = null!;
    private ProgressBar _playerBar = null!;
    private Label _playerText = null!;
    private Control _enemyHost = null!;
    private ProgressBar _enemyBar = null!;
    private Label _enemyText = null!;

    private bool _mini;
    private bool _dragging;
    private Vector2I _dragStartMouse;
    private Vector2I _dragStartWindow;
    private Vector2I? _miniPos;
    private Vector2I _savedSize;
    private Vector2I _savedPos;
    private Vector2I _savedMinSize;
    private DisplayServer.WindowMode _savedMode;
    private bool _savedBorderless;
    private bool _savedAlwaysOnTop;
    private bool _savedTransparent;
    private bool _savedTransparentBg;
    private Color _savedClearColor;
    private bool _windowChanged;
    private readonly Dictionary<CanvasItem, bool> _hiddenNodes = new();
    private int _frame;
    private Game? _game;

    private const int MiniWidth = 300;
    private const int MiniHeight = 80;

    /// <summary>Pick a UI string by the game's current locale (zh_* vs everything else).</summary>
    private static string T(string en, string zh) =>
        TranslationServer.GetLocale().StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;

    public void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        // Enable per-pixel transparency so the borderless window's clear color
        // becomes truly transparent (needed for the rounded HUD to show through).
        ProjectSettings.SetSetting("application/window/per_pixel_transparency/enabled", true);
        _ctx.Log($"Minimization 0.10.0 loaded (loader {Loader.Version}).");

        _window = _ctx.AddWindow(T("Minimization Mini Mode", "Minimization 迷你模式"), Toggle, Key.F10);
        _ctx.Log($"切换键: {(_window.KeyLabel.Length == 0 ? "请在 F1 菜单中设置" : _window.KeyLabel)}，或 F1 菜单点击本项。");

        BuildHud();
        _ctx.Frame += OnFrame;
        _ctx.Tree.Root.TreeExiting += RestoreOnExit;
    }

    private void BuildHud()
    {
        _layer = new CanvasLayer { Layer = 110, Visible = false };

        _panel = MakeRoundPanel(PanelFill, StripEdge, 10, 4);
        _panel.Position = new Vector2(2, 2);
        _panel.CustomMinimumSize = new Vector2(294, 0);
        _panel.GuiInput += OnDragGuiInput;
        _panel.TooltipText = T("Drag panel to move window", "拖动面板移动窗口");
        _layer.AddChild(_panel);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 2);
        _panel.AddChild(column);

        // Row 1: skill | target | eat button
        var row1 = new HBoxContainer();
        row1.AddThemeConstantOverride("separation", 4);
        row1.CustomMinimumSize = new Vector2(0, 20);
        column.AddChild(row1);

        _skillBox = MakeRoundPanel(SkillBg, SkillEdge, 6, 2);
        _skillBox.CustomMinimumSize = new Vector2(60, 20);
        _skill = MakeLabel("", 14, TextMain, true);
        _skillBox.AddChild(_skill);
        row1.AddChild(_skillBox);

        _target = MakeLabel("—", 13, TextMain, false);
        _target.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _target.HorizontalAlignment = HorizontalAlignment.Center;
        row1.AddChild(_target);

        _eat = new Button { Text = T("Eat", "进食") };
        _eat.AddThemeFontSizeOverride("font_size", 12);
        _eat.CustomMinimumSize = new Vector2(44, 20);
        _eat.AddThemeStyleboxOverride("normal", MakeFlat(FoodGreen, FoodEdge, 5));
        _eat.AddThemeStyleboxOverride("hover", MakeFlat(FoodGreen.Lightened(0.15f), FoodEdge, 5));
        _eat.AddThemeStyleboxOverride("pressed", MakeFlat(FoodGreen.Darkened(0.15f), FoodEdge, 5));
        _eat.AddThemeColorOverride("font_color", TextMain);
        _eat.Pressed += OnEat;
        row1.AddChild(_eat);

        // Row 2a: normal progress (thin bar with percent)
        _progressRow = new HBoxContainer();
        _progressRow.AddThemeConstantOverride("separation", 4);
        _progressRow.CustomMinimumSize = new Vector2(0, 12);
        column.AddChild(_progressRow);

        _bar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 0,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 12),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        _bar.AddThemeStyleboxOverride("background", MakeBarStyle(new Color(0.05f, 0.05f, 0.06f), new Color(0.12f, 0.12f, 0.14f), new Color(0.10f, 0.10f, 0.12f), new Color(0.06f, 0.06f, 0.08f)));
        _bar.AddThemeStyleboxOverride("fill", MakeBarStyle(new Color(0.02f, 0.10f, 0.02f), new Color(0.35f, 0.72f, 0.38f), new Color(0.05f, 0.32f, 0.06f), new Color(0.02f, 0.20f, 0.03f)));
        _progressRow.AddChild(_bar);
        _percent = MakeLabel("—", 12, Gold, true);
        _percent.CustomMinimumSize = new Vector2(40, 0);
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        _progressRow.AddChild(_percent);

        // Row 2b: health bars
        _hpRow = new VBoxContainer();
        _hpRow.AddThemeConstantOverride("separation", 2);
        _hpRow.Visible = false;
        column.AddChild(_hpRow);

        _playerHost = MakeHpLine(
            new Color(0.02f, 0.10f, 0.02f), new Color(0.30f, 0.68f, 0.32f), new Color(0.02f, 0.24f, 0.02f), new Color(0.01f, 0.14f, 0.01f),
            out _playerBar, out _playerText);
        _hpRow.AddChild(_playerHost);

        _enemyHost = MakeHpLine(
            new Color(0.16f, 0.02f, 0.02f), new Color(0.92f, 0.20f, 0.18f), new Color(0.52f, 0.05f, 0.04f), new Color(0.32f, 0.03f, 0.02f),
            out _enemyBar, out _enemyText);
        _hpRow.AddChild(_enemyHost);

        // Row 3: detail (left) + restore button (bottom right)
        var detailRow = new HBoxContainer();
        detailRow.AddThemeConstantOverride("separation", 4);
        detailRow.CustomMinimumSize = new Vector2(0, 16);
        column.AddChild(detailRow);

        _detail = MakeLabel("", 11, TextDim, false);
        _detail.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _detail.CustomMinimumSize = new Vector2(0, 16);
        detailRow.AddChild(_detail);

        _restore = new Button { Text = T("Restore", "还原") };
        _restore.AddThemeFontSizeOverride("font_size", 10);
        _restore.CustomMinimumSize = new Vector2(38, 16);
        _restore.AddThemeStyleboxOverride("normal", MakeFlat(SkillBg, SkillEdge, 5));
        _restore.AddThemeStyleboxOverride("hover", MakeFlat(SkillTop, SkillEdge, 5));
        _restore.AddThemeStyleboxOverride("pressed", MakeFlat(SkillBg.Darkened(0.15f), SkillEdge, 5));
        _restore.AddThemeColorOverride("font_color", TextMain);
        _restore.Pressed += OnRestore;
        detailRow.AddChild(_restore);

        _ctx.Tree.Root.AddChild(_layer);
    }

    /// <summary>
    /// A thin bar with a value label centered on top of it, like the game's health bars.
    /// </summary>
    private static Control MakeHpLine(Color edge, Color highlight, Color fillTop, Color fillBottom, out ProgressBar bar, out Label text)
    {
        var host = new Control { CustomMinimumSize = new Vector2(0, 12) };

        bar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bar.AddThemeStyleboxOverride("background", MakeBarStyle(new Color(0.04f, 0.04f, 0.05f), new Color(0.10f, 0.10f, 0.12f), new Color(0.09f, 0.09f, 0.11f), new Color(0.05f, 0.05f, 0.07f)));
        bar.AddThemeStyleboxOverride("fill", MakeBarStyle(edge, highlight, fillTop, fillBottom));
        host.AddChild(bar);

        text = MakeLabel("—", 11, TextMain, false);
        text.AddThemeConstantOverride("font_outline_size", 1);
        text.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.MouseFilter = Control.MouseFilterEnum.Ignore;
        host.AddChild(text);

        foreach (Control child in new Control[] { bar, text })
        {
            child.AnchorLeft = 0;
            child.AnchorTop = 0;
            child.AnchorRight = 1;
            child.AnchorBottom = 1;
            child.OffsetLeft = 0;
            child.OffsetTop = 0;
            child.OffsetRight = 0;
            child.OffsetBottom = 0;
        }
        return host;
    }

    /// <summary>
    /// Builds a 1px dark edge + 1px highlight + vertical gradient texture, so the bar
    /// looks like the game's slim beveled health bar instead of a flat block.
    /// </summary>
    private static StyleBoxTexture MakeBarStyle(Color edge, Color highlight, Color top, Color bottom)
    {
        const int w = 8;
        const int h = 8;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        for (int y = 0; y < h; y++)
        {
            Color c;
            if (y == 0 || y == h - 1) c = edge;
            else if (y == 1) c = highlight;
            else c = top.Lerp(bottom, (y - 2) / (float)(h - 3));
            for (int x = 0; x < w; x++) img.SetPixel(x, y, c);
        }
        return new StyleBoxTexture
        {
            Texture = ImageTexture.CreateFromImage(img),
            TextureMarginLeft = 1,
            TextureMarginRight = 1,
            TextureMarginTop = 1,
            TextureMarginBottom = 1,
        };
    }

    /// <summary>
    /// A rounded, anti-aliased panel. Godot exposes no window-level corner-radius
    /// API, so the HUD panel itself is rounded and the window background is clear.
    /// </summary>
    private static PanelContainer MakeRoundPanel(Color bg, Color border, int radius, int margin)
    {
        var box = new PanelContainer();
        var style = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            AntiAliasing = true,
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(radius);
        style.SetContentMarginAll(margin);
        box.AddThemeStyleboxOverride("panel", style);
        return box;
    }

    private static StyleBoxFlat MakeFlat(Color bg, Color border, int radius)
    {
        var style = new StyleBoxFlat { BgColor = bg, BorderColor = border, AntiAliasing = true };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(radius);
        return style;
    }

    private static Label MakeLabel(string text, int size, Color color, bool bold)
    {
        var label = new Label { Text = text, ClipText = true, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        if (bold) label.AddThemeConstantOverride("font_shadow_size", 0);
        return label;
    }

    /// <summary>
    /// The game root viewport uses a fixed design resolution and scales all canvas
    /// items down to the window. Compensate so the HUD is drawn in real pixels.
    /// </summary>
    private void ApplyHudScale()
    {
        Vector2I win = DisplayServer.WindowGetSize();
        Vector2 vis = _ctx.Tree.Root.GetViewport().GetVisibleRect().Size;
        float sx = win.X / Mathf.Max(vis.X, 1f);
        float sy = win.Y / Mathf.Max(vis.Y, 1f);
        float scale = Mathf.Min(sx, sy);
        if (!float.IsFinite(scale) || scale <= 0.01f || scale > 4f) scale = 1f;
        float compensation = 1f / scale;
        _layer.Scale = new Vector2(compensation, compensation);
        _ctx.Log($"HUD 缩放补偿: 视口 {vis.X:F0}x{vis.Y:F0} -> 窗口 {win.X}x{win.Y}, 倍率 {compensation:F2}");
    }

    private void OnDragGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton button && button.ButtonIndex == MouseButton.Left)
        {
            _dragging = button.Pressed;
            if (_dragging)
            {
                _dragStartMouse = DisplayServer.MouseGetPosition();
                _dragStartWindow = DisplayServer.WindowGetPosition();
            }
        }
        else if (@event is InputEventMouseMotion && _dragging)
        {
            Vector2I delta = DisplayServer.MouseGetPosition() - _dragStartMouse;
            DisplayServer.WindowSetPosition(_dragStartWindow + delta);
            _miniPos = DisplayServer.WindowGetPosition();
        }
    }

    private void OnEat()
    {
        if (GameAccess.IsComputingOffline) return;
        CombatEntity? combat = FindCombatEntity();
        if (combat?.Food == null)
        {
            _ctx.Log("进食失败：未找到战斗实体。");
            return;
        }
        combat.Food.ManualEat();
        _ctx.Log("已触发手动进食。");
        RefreshHud();
    }

    private CombatEntity? FindCombatEntity()
    {
        Game? game = _game;
        if (game == null) return null;
        try
        {
            CombatEntity? found = game.LeveledEntities.OfType<CombatEntity>().FirstOrDefault();
            if (found != null) return found;
            return game.Entities.GetAllObjects().OfType<CombatEntity>().FirstOrDefault();
        }
        catch (Exception ex)
        {
            _ctx.Log($"查找战斗实体失败: {ex.Message}");
            return null;
        }
    }

    private void OnFrame()
    {
        if (++_frame % 30 != 0) return;
        if (GameAccess.IsComputingOffline) return;

        Game? now = GameAccess.CurrentGame;
        if (now is not { IsSaveLoaded: true }) now = null;
        if (!ReferenceEquals(now, _game))
        {
            _game = now;
            if (now != null) _ctx.Log($"角色 {now.CharacterName} 已打开。");
            RefreshView();
        }

        if (_mini) RefreshHud();
    }

    private void RefreshHud()
    {
        Game? game = _game;
        if (game == null)
        {
            ShowProgress(T("No Character", "未打开角色"), "—", "—", "", 0);
            return;
        }

        var action = game.ActionManager.ActiveActions.LastOrDefault();
        if (action == null || !action.IsStarted)
        {
            ShowProgress(T("Idle", "空闲"), "—", "—", "", 0);
            return;
        }

        string skill = action.Entity?.DisplayName?.Text ?? T("Unknown", "未知技能");
        string target = action.CurrentDescription?.DisplayName?.Text ?? "—";

        // Combat: two health bars (player + enemy), food button shown.
        if (action is CombatActionComponent combat)
        {
            _progressRow.Visible = false;
            _hpRow.Visible = true;
            _playerHost.Visible = true;
            _enemyHost.Visible = true;
            _eat.Visible = true;
            _skill.Text = skill;
            _target.Text = target;
            SetHealth(_playerBar, _playerText, combat.Player?.Health?.Current, combat.Player?.Health?.Max);
            SetHealth(_enemyBar, _enemyText, combat.Enemy?.Health?.Current, combat.Enemy?.Health?.Max);
            _detail.Text = combat.IsPaused ? T("Combat Paused", "战斗已暂停") : T("In Combat", "战斗中");
            return;
        }

        // Thieving & agility: single player-health bar, food button shown.
        if (action is ThievingActionComponent thieving)
        {
            ShowOwnHealth(thieving.Health, skill, target, T("Thieving", "扒窃中"));
            return;
        }
        if (action is AgilityActionComponent agility)
        {
            ShowOwnHealth(agility.Health, skill, target, T("Agility", "灵巧中"));
            return;
        }

        // All other actions: normal progress and NO food button.
        // NOTE: fishing/hunting override IsTimerIndeterminate=true, but their
        // ActionTimer still carries a real Progress, so we ignore that flag here.
        var timer = action.ActionTimer;
        if (timer == null)
        {
            ShowProgress(skill, target, "—", T("Indeterminate", "进度: 不确定"), 0);
            return;
        }

        double progress = double.IsFinite(timer.Progress) ? Math.Clamp(timer.Progress, 0, 1) : 0;
        double wait = double.IsFinite(timer.WaitTime) && timer.WaitTime > 0 ? timer.WaitTime : 0;
        double left = wait * (1 - progress);
        string detail = TranslationServer.GetLocale().StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? $"剩余 {left:F1}s  ·  {timer.TicksLeft} tick"
            : $"{left:F1}s left  ·  {timer.TicksLeft} ticks";
        ShowProgress(skill, target, $"{progress:P0}", detail, progress * 100);
    }

    private void ShowOwnHealth(ICharacterHealth? health, string skill, string target, string detail)
    {
        _progressRow.Visible = false;
        _hpRow.Visible = true;
        _playerHost.Visible = true;
        _enemyHost.Visible = false;
        _eat.Visible = true;
        _skill.Text = skill;
        _target.Text = target;
        SetHealth(_playerBar, _playerText, health?.Current, health?.Max);
        _detail.Text = detail;
    }

    private void SetHealth(ProgressBar bar, Label text, int? current, int? max)
    {
        if (current == null || max == null || max <= 0)
        {
            bar.Value = 0;
            text.Text = "—";
            return;
        }
        bar.Value = Math.Clamp((double)current.Value / max.Value * 100, 0, 100);
        text.Text = $"{current.Value} / {max.Value}";
    }

    private void ShowProgress(string skill, string target, string percent, string detail, double value)
    {
        _progressRow.Visible = true;
        _hpRow.Visible = false;
        _eat.Visible = false;
        _skill.Text = skill;
        _target.Text = target;
        _percent.Text = percent;
        _detail.Text = detail;
        _bar.Value = value;
    }

    private void Toggle() => SetMini(!_mini);

    private void OnRestore()
    {
        if (_mini) SetMini(false);
    }

    private void SetMini(bool on)
    {
        if (_mini == on) return;
        _mini = on;
        _layer.Visible = on;

        if (on)
        {
            SaveWindowState();
            DisplayServer.WindowSetMinSize(new Vector2I(1, 1));
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            Callable.From(ApplyMiniWindow).CallDeferred();
            _ctx.Log($"迷你模式已开启：窗口缩小为 {MiniWidth}x{MiniHeight}，游戏视图已隐藏。");
        }
        else
        {
            RestoreWindowState();
            _ctx.Log("迷你模式已关闭：窗口与游戏视图已还原。");
        }

        RefreshView();
        if (on) RefreshHud();
    }

    private void ApplyMiniWindow()
    {
        if (!_mini) return;
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.AlwaysOnTop, true);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Transparent, true);
        // The root viewport otherwise clears every frame to an opaque color,
        // which shows as a black rectangle behind the rounded HUD. TransparentBg
        // makes that clear transparent so the panel corners reveal the desktop.
        _ctx.Tree.Root.TransparentBg = true;
        RenderingServer.SetDefaultClearColor(new Color(0, 0, 0, 0));
        DisplayServer.WindowSetColor(new Color(0, 0, 0, 0));
        DisplayServer.WindowSetSize(new Vector2I(MiniWidth, MiniHeight));
        if (_miniPos.HasValue) DisplayServer.WindowSetPosition(_miniPos.Value);
        ApplyHudScale();
    }

    private void SaveWindowState()
    {
        _savedSize = DisplayServer.WindowGetSize();
        _savedPos = DisplayServer.WindowGetPosition();
        _savedMinSize = DisplayServer.WindowGetMinSize();
        _savedMode = DisplayServer.WindowGetMode();
        _savedBorderless = DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.Borderless);
        _savedAlwaysOnTop = DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.AlwaysOnTop);
        _savedTransparent = DisplayServer.WindowGetFlag(DisplayServer.WindowFlags.Transparent);
        _savedTransparentBg = _ctx.Tree.Root.TransparentBg;
        _savedClearColor = RenderingServer.GetDefaultClearColor();
        _windowChanged = true;
    }

    private void RestoreWindowState()
    {
        if (!_windowChanged) return;
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.AlwaysOnTop, _savedAlwaysOnTop);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Transparent, _savedTransparent);
        _ctx.Tree.Root.TransparentBg = _savedTransparentBg;
        RenderingServer.SetDefaultClearColor(_savedClearColor);
        DisplayServer.WindowSetColor(_savedClearColor);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, _savedBorderless);
        DisplayServer.WindowSetMode(_savedMode);
        DisplayServer.WindowSetMinSize(_savedMinSize);
        DisplayServer.WindowSetSize(_savedSize);
        DisplayServer.WindowSetPosition(_savedPos);
        _windowChanged = false;
    }

    private void RefreshView()
    {
        if (_mini)
        {
            HideCanvasExcept(_ctx.Tree.Root, _layer);
        }
        else
        {
            RestoreChildren();
        }
    }

    private void HideCanvasExcept(Node node, CanvasLayer keep)
    {
        if (node == keep) return;
        foreach (Node child in node.GetChildren())
        {
            if (child == keep) continue;
            if (child is CanvasItem item)
            {
                if (!_hiddenNodes.ContainsKey(item))
                {
                    _hiddenNodes[item] = item.Visible;
                    item.Visible = false;
                }
            }
            else
            {
                HideCanvasExcept(child, keep);
            }
        }
    }

    private void RestoreChildren()
    {
        foreach ((CanvasItem item, bool wasVisible) in _hiddenNodes)
        {
            if (GodotObject.IsInstanceValid(item)) item.Visible = wasVisible;
        }
        _hiddenNodes.Clear();
    }

    private void RestoreOnExit()
    {
        _mini = false;
        RestoreWindowState();
        RestoreChildren();
    }
}
