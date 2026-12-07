using System;
using System.Linq;
using Boao.Sim.Commands;
using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;
using Godot;

namespace Boao.Game;

/// <summary>
/// Main screen: date, lens and speed controls; the world map; an inspector over regions,
/// settlements, people and houses, with the Weather power; and a live feed of the Ledger
/// (true history), whose lines link to what they are about.
/// </summary>
public partial class Main : Control
{
    private const int MaxLedgerLines = 400;
    private const int WeatherSeasons = 8;

    private static readonly Color DivineColor = new(0.85f, 0.65f, 0.15f);
    private static readonly Color SystemColor = new(0.6f, 0.6f, 0.6f);
    private static readonly Color DateColor = new(0.62f, 0.58f, 0.5f);
    private static readonly Color MinorColor = new(0.72f, 0.7f, 0.65f);

    private SimRunner _runner = null!;
    private MapView _map = null!;
    private Label _date = null!;
    private Label _population = null!;
    private Inspector _inspector = null!;
    private Label _powerTarget = null!;
    private CheckButton _familyLife = null!;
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
        _inspector.Setup(_runner);
        _runner.TicksPerSecond = SimRunner.Speeds[2];
        OnNavigated();

        // Smoke test / docs helper: `godot --path game -- --screenshot=out.png [--focus=REGION[:ZOOM]]`
        // runs a few decades, casts one divine drought, saves a screenshot and quits.
        string? shot = null, focus = null, inspect = null;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) shot = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--focus=")) focus = arg["--focus=".Length..];
            else if (arg.StartsWith("--inspect=")) inspect = arg["--inspect=".Length..];
        }
        if (shot != null) RunScreenshot(shot, focus, inspect);
    }

    private async void RunScreenshot(string path, string? focus, string? inspect)
    {
        _runner.TicksPerSecond = SimRunner.Speeds[4];
        _speedButtons[4].ButtonPressed = true;
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        _runner.TicksPerSecond = SimRunner.Speeds[3];   // slow down so the drought is visible
        _speedButtons[3].ButtonPressed = true;
        int hills = _runner.Map.Get("hill_country").Index;
        Navigate($"r:{hills}");
        CastWeather(WeatherIntent.WithholdRain);
        if (focus != null)
        {
            var parts = focus.Split(':');
            float zoom = parts.Length > 1 ? float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 4f;
            int region = _runner.Map.Get(parts[0]).Index;
            _map.FocusOn(region, zoom);
            // Inspect the largest place there, or its ruler with --inspect=ruler.
            var biggest = _runner.Latest!.Settlements.Where(x => x.Region == region && !x.Abandoned)
                .OrderByDescending(x => x.Population).FirstOrDefault();
            if (biggest != null)
            {
                Navigate($"s:{biggest.Id}");
                if (inspect == "ruler") Navigate($"p:{biggest.Ruler}");
                if (inspect == "house")
                {
                    int house = _runner.Query(sim => sim.World.Persons[biggest.Ruler].House);
                    if (house >= 0) Navigate($"h:{house}");
                }
            }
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
            _population.Text = $"{snap.TotalPopulation:N0} people · {snap.Settlements.Count(x => !x.Abandoned)} settlements · {snap.LivingNamed:N0} named";
            _map.ShowSnapshot(snap);
        }

        while (_runner.TryDequeueEvent(out var e))
        {
            if (e.Significance == Significance.Minor && !_familyLife.ButtonPressed) continue;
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
            if (e.Significance == Significance.Minor) color ??= MinorColor;
            if (color is { } c) _ledger.PushColor(c);
            string? link = Subject(e);
            if (link != null) _ledger.PushMeta(link, RichTextLabel.MetaUnderline.OnHover);
            if (e.Significance == Significance.Major) _ledger.PushBold();
            _ledger.AddText(e.Cause == Cause.Divine ? $"✦ {e.Describe()}" : e.Describe());
            if (e.Significance == Significance.Major) _ledger.Pop();
            if (link != null) _ledger.Pop();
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
        _date = new Label { CustomMinimumSize = new Vector2(170, 0) };
        top.AddChild(_date);
        _population = new Label { Modulate = new Color(1, 1, 1, 0.7f) };
        top.AddChild(_population);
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
        _map.RegionSelected += r => Navigate($"r:{r}");
        _map.SettlementSelected += id => Navigate($"s:{id}");
        split.AddChild(_map);

        var side = new VSplitContainer { CustomMinimumSize = new Vector2(480, 0) };
        split.AddChild(side);

        var top2 = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.1f };
        side.AddChild(top2);
        _inspector = new Inspector { SizeFlagsVertical = SizeFlags.ExpandFill };
        _inspector.Navigated += OnNavigated;
        top2.AddChild(_inspector);

        var powers = new HBoxContainer();
        top2.AddChild(powers);
        _powerTarget = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
        powers.AddChild(_powerTarget);
        _rain = new Button { Text = "Send rain", TooltipText = $"Send rain for {WeatherSeasons} seasons" };
        _rain.Pressed += () => CastWeather(WeatherIntent.SendRain);
        _withhold = new Button { Text = "Withhold rain", TooltipText = $"Withhold rain for {WeatherSeasons} seasons" };
        _withhold.Pressed += () => CastWeather(WeatherIntent.WithholdRain);
        _speedButtons = buttons;
        powers.AddChild(_rain);
        powers.AddChild(_withhold);

        var bottom = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        side.AddChild(bottom);
        var ledgerBar = new HBoxContainer();
        bottom.AddChild(ledgerBar);
        ledgerBar.AddChild(new Label { Text = "Ledger: what truly happened", SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _familyLife = new CheckButton { Text = "Family life", TooltipText = "Also show births, marriages and deaths of minor people, and hardship in villages" };
        ledgerBar.AddChild(_familyLife);
        _ledger = new RichTextLabel { SizeFlagsVertical = SizeFlags.ExpandFill, ScrollFollowing = true };
        _ledger.MetaClicked += meta => Navigate(meta.AsString());
        bottom.AddChild(_ledger);
    }

    /// <summary>Shows a target ("r:3", "s:12", "p:345", "h:7") in the inspector and on the map.</summary>
    private void Navigate(string target) => _inspector.Show(target);

    private void OnNavigated()
    {
        int region = _inspector.ContextRegion;
        _map.Select(region, notify: false);
        _map.SelectSettlement(_inspector.ContextSettlement);
        bool has = region >= 0;
        _rain.Disabled = _withhold.Disabled = !has;
        _powerTarget.Text = has ? $"Weather over {_runner.Map[region].Name}:" : "Select a place to act on.";
    }

    /// <summary>What a ledger line links to.</summary>
    private static string? Subject(SimEvent e) => e switch
    {
        RulerSucceeded r => $"p:{r.NewRuler}",
        PersonBorn b => $"p:{b.Person}",
        PersonDied d => $"p:{d.Person}",
        Married m => $"p:{m.A}",
        HouseholdMigrated h => $"p:{h.Head}",
        HouseRose h => $"h:{h.House}",
        HouseExtinct h => $"h:{h.House}",
        FamineBegan f => $"s:{f.Settlement}",
        FamineEnded f => $"s:{f.Settlement}",
        MigrationBegan m => $"s:{m.To}",
        SettlementFounded f => $"s:{f.Settlement}",
        SettlementAbandoned a => $"s:{a.Settlement}",
        SettlementGrew g => $"s:{g.Settlement}",
        DroughtBegan d => $"r:{d.Region}",
        DroughtEnded d => $"r:{d.Region}",
        RiverFlood f => $"r:{f.Region}",
        DivineWeather w => $"r:{w.Region}",
        _ => null,
    };

    private void CastWeather(WeatherIntent intent)
    {
        int region = _inspector.ContextRegion;
        if (region < 0) return;
        _runner.Submit(new WeatherCommand(_runner.Map[region].Id, intent, WeatherSeasons));
    }
}
