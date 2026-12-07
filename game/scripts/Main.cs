using System;
using Boao.Sim.Commands;
using Boao.Sim.Events;
using Boao.Sim.World;
using Godot;

namespace Boao.Game;

/// <summary>
/// Main screen: date, lens and speed controls; the world map; a region panel with the Weather
/// power; and a live feed of the Ledger (true history).
/// </summary>
public partial class Main : Control
{
    private const int MaxLedgerLines = 400;
    private const int WeatherSeasons = 8;

    private static readonly Color DivineColor = new(0.85f, 0.65f, 0.15f);
    private static readonly Color SystemColor = new(0.6f, 0.6f, 0.6f);
    private static readonly Color DateColor = new(0.62f, 0.58f, 0.5f);

    private SimRunner _runner = null!;
    private MapView _map = null!;
    private Label _date = null!;
    private RichTextLabel _regionInfo = null!;
    private Button _rain = null!;
    private Button _withhold = null!;
    private RichTextLabel _ledger = null!;
    private Button[] _speedButtons = null!;
    private int _ledgerLines;

    public override void _Ready()
    {
        _runner = new SimRunner { Name = "SimRunner" };
        AddChild(_runner);

        // Seed from the clock: each launch is a new world. The seed is shown so a run can be reproduced.
        ulong seed = (ulong)DateTime.UtcNow.Ticks;
        _runner.Start(seed);

        BuildUi(seed);
        _map.Setup(_runner.Map);
        _runner.TicksPerSecond = SimRunner.Speeds[2];
        ShowRegion(-1);

        // Smoke test / docs helper: `godot --path game -- --screenshot=out.png [--focus=REGION[:ZOOM]]`
        // runs a few decades, casts one divine drought, saves a screenshot and quits.
        string? shot = null, focus = null;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) shot = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--focus=")) focus = arg["--focus=".Length..];
        }
        if (shot != null) RunScreenshot(shot, focus);
    }

    private async void RunScreenshot(string path, string? focus)
    {
        _runner.TicksPerSecond = SimRunner.Speeds[4];
        _speedButtons[4].ButtonPressed = true;
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        _runner.TicksPerSecond = SimRunner.Speeds[3];   // slow down so the drought is visible
        _speedButtons[3].ButtonPressed = true;
        int hills = _runner.Map.Get("hill_country").Index;
        _map.Select(hills);
        CastWeather(WeatherIntent.WithholdRain);
        if (focus != null)
        {
            var parts = focus.Split(':');
            float zoom = parts.Length > 1 ? float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 4f;
            _map.FocusOn(_runner.Map.Get(parts[0]).Index, zoom);
        }
        await ToSignal(GetTree().CreateTimer(3.0), SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var err = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"Screenshot {path}: {err}");
        GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        var snap = _runner.Latest;
        if (snap != null)
        {
            _date.Text = snap.Date.ToString();
            _map.ShowSnapshot(snap);
            if (_map.Selected >= 0) ShowRegion(_map.Selected);
        }

        while (_runner.TryDequeueEvent(out var e))
        {
            Color? color = e.Cause switch
            {
                Cause.Divine => DivineColor,
                Cause.System => SystemColor,
                _ => null,
            };
            if (_ledgerLines++ > 0) _ledger.Newline();
            _ledger.PushColor(DateColor);
            _ledger.AddText($"{e.Date}  ");
            _ledger.Pop();
            if (color is { } c) _ledger.PushColor(c);
            _ledger.AddText(e.Cause == Cause.Divine ? $"✦ {e.Describe()}" : e.Describe());
            if (color != null) _ledger.Pop();
            if (_ledgerLines > MaxLedgerLines && _ledger.RemoveParagraph(0)) _ledgerLines--;
        }
    }

    private void BuildUi(ulong seed)
    {
        var root = new VBoxContainer();
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(root);

        // Top bar: title, date, speeds.
        var top = new HBoxContainer();
        root.AddChild(top);
        top.AddChild(new Label { Text = $"  Boao  ·  seed {seed}  ·  " });
        _date = new Label { CustomMinimumSize = new Vector2(200, 0) };
        top.AddChild(_date);
        top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var lensGroup = new ButtonGroup();
        foreach (var lens in Enum.GetValues<MapLens>())
        {
            var b = new Button { Text = lens.ToString(), ToggleMode = true, ButtonGroup = lensGroup, ButtonPressed = lens == MapLens.Terrain };
            b.Pressed += () => _map.Lens = lens;
            top.AddChild(b);
        }
        top.AddChild(new VSeparator());

        var group = new ButtonGroup();
        var buttons = new Button[SimRunner.Speeds.Length];
        string[] labels = { "Pause", "½ yr/s", "1 yr/s", "5 yr/s", "25 yr/s", "100 yr/s" };
        for (int i = 0; i < labels.Length; i++)
        {
            int speed = SimRunner.Speeds[i];
            var b = new Button { Text = labels[i], ToggleMode = true, ButtonGroup = group, ButtonPressed = i == 2 };
            b.Pressed += () => _runner.TicksPerSecond = speed;
            top.AddChild(b);
            buttons[i] = b;
        }

        // Body: map | side panel.
        var split = new HSplitContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(split);

        _map = new MapView { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(600, 400) };
        _map.RegionSelected += ShowRegion;
        split.AddChild(_map);

        var side = new VBoxContainer { CustomMinimumSize = new Vector2(460, 0) };
        split.AddChild(side);

        _regionInfo = new RichTextLabel { BbcodeEnabled = true, FitContent = true, ScrollActive = false };
        side.AddChild(_regionInfo);

        var powers = new HBoxContainer();
        side.AddChild(powers);
        _rain = new Button { Text = $"Send rain ({WeatherSeasons} seasons)" };
        _rain.Pressed += () => CastWeather(WeatherIntent.SendRain);
        _withhold = new Button { Text = $"Withhold rain ({WeatherSeasons} seasons)" };
        _withhold.Pressed += () => CastWeather(WeatherIntent.WithholdRain);
        _speedButtons = buttons;
        powers.AddChild(_rain);
        powers.AddChild(_withhold);

        side.AddChild(new HSeparator());
        side.AddChild(new Label { Text = "Ledger: what truly happened" });
        _ledger = new RichTextLabel { SizeFlagsVertical = SizeFlags.ExpandFill, ScrollFollowing = true };
        side.AddChild(_ledger);
    }

    private void ShowRegion(int index)
    {
        bool has = index >= 0;
        _rain.Disabled = _withhold.Disabled = !has;
        if (!has)
        {
            _regionInfo.Text = "[b]Select a region[/b] on the map.";
            return;
        }

        Region r = _runner.Map[index];
        var snap = _runner.Latest;
        double moisture = snap?.Moisture[index] ?? r.Moisture;
        bool drought = snap?.InDrought[index] ?? false;
        _regionInfo.Text =
            $"[b]{r.Name}[/b]\n" +
            $"{r.Terrain} · water: {r.Water} · fertility {r.Fertility:P0} · {r.AreaKm2:N0} km²\n" +
            $"Moisture now {moisture:P0} (usual {r.Moisture:P0})" +
            (drought ? "  [color=#ff7a5c]· in drought[/color]" : "");
    }

    private void CastWeather(WeatherIntent intent)
    {
        if (_map.Selected < 0) return;
        _runner.Submit(new WeatherCommand(_runner.Map[_map.Selected].Id, intent, WeatherSeasons));
    }
}
