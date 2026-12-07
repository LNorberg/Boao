using System;
using System.Linq;
using Boao.Sim;
using Boao.Sim.Commands;
using Boao.Sim.Events;
using Boao.Sim.Systems;
using Boao.Sim.World;
using Godot;
using Theme = Boao.Sim.World.Theme;

namespace Boao.Game;

/// <summary>
/// Main screen: date, lens and speed controls; the world map; an inspector over regions,
/// settlements, people, houses, faiths, gods and movements, with the divine powers (Weather,
/// Sign, Dream, Voice) paid for from the regional Presence; and a live feed of the Ledger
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
    private static readonly Color EchoColor = new(0.78f, 0.62f, 0.95f);

    private SimRunner _runner = null!;
    private MapView _map = null!;
    private Label _date = null!;
    private Label _population = null!;
    private Inspector _inspector = null!;
    private Label _powerTarget = null!;
    private CheckButton _familyLife = null!;
    private Button _rain = null!;
    private Button _withhold = null!;
    private Button _sign = null!;
    private Button _dream = null!;
    private Button _voice = null!;
    private OptionButton _theme1 = null!;
    private OptionButton _theme2 = null!;
    private Label _personTarget = null!;
    private Button _echoes = null!;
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
        string? shot = null, focus = null, inspect = null, page = null, lens = null;
        int years = 0;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) shot = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--focus=")) focus = arg["--focus=".Length..];
            else if (arg.StartsWith("--inspect=")) inspect = arg["--inspect=".Length..];
            else if (arg.StartsWith("--page=")) page = arg["--page=".Length..];
            else if (arg.StartsWith("--lens=")) lens = arg["--lens=".Length..];
            else if (arg.StartsWith("--years=")) years = int.Parse(arg["--years=".Length..]);
            else if (arg == "--free") _free = _runner.Query(sim => sim.World.Religion.FreePowers = true);
        }
        if (lens != null)
        {
            _map.Lens = Enum.Parse<MapLens>(lens, ignoreCase: true);
            foreach (var b in _lensButtons) b.ButtonPressed = b.Text.Equals(lens, StringComparison.OrdinalIgnoreCase);
        }
        if (shot != null) RunScreenshot(shot, focus, inspect, page, years);
    }

    private async void RunScreenshot(string path, string? focus, string? inspect, string? page, int years)
    {
        _runner.TicksPerSecond = SimRunner.Speeds[4];
        _speedButtons[4].ButtonPressed = true;
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        if (years > 0)
        {
            _runner.TicksPerSecond = 100000;
            while (_runner.Latest!.Tick < years * 4L)
                await ToSignal(GetTree().CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        }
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
                if (inspect == "prophet")
                {
                    // Speak to the likeliest listener until they answer, then show them.
                    _runner.TicksPerSecond = 0;
                    int who = _runner.Query(sim => sim.World.Residents(biggest.Id)
                        .Where(p => sim.World.IsAdult(p) && p.Id != biggest.Ruler && p.Prophet < 0)
                        .OrderByDescending(p => p[Trait.Courage] + p[Trait.Piety] - p[Trait.Scepticism]).First().Id);
                    for (int i = 0; i < 12 && _runner.Query(sim => sim.World.Persons[who].Prophet) < 0; i++)
                    {
                        _runner.Submit(new VoiceCommand(who, Boao.Sim.World.Theme.Exclusivity, Boao.Sim.World.Theme.Law));
                        _runner.TicksPerSecond = 4;
                        await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
                        _runner.TicksPerSecond = 0;
                    }
                    for (int i = 0; i < 4; i++) _runner.Submit(new SignCommand(biggest.Id));
                    _runner.TicksPerSecond = SimRunner.Speeds[3];
                    await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
                    Navigate($"p:{who}");
                }
                if (inspect == "house")
                {
                    int house = _runner.Query(sim => sim.World.Persons[biggest.Ruler].House);
                    if (house >= 0) Navigate($"h:{house}");
                }
            }
        }
        if (page != null) Navigate(page);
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
            _echoes.Text = $"Echoes ({snap.Echoes})";
            UpdatePowers(snap);
        }

        while (_runner.TryDequeueEvent(out var e))
        {
            if (e.Significance == Significance.Minor && !_familyLife.ButtonPressed) continue;
            Color? color = e is EchoDetected ? EchoColor : e.Cause switch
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
        top.AddChild(new Label { Text = "  Boao  ·  ", TooltipText = $"World seed {seed}", MouseFilter = MouseFilterEnum.Pass });
        _date = new Label { CustomMinimumSize = new Vector2(170, 0) };
        top.AddChild(_date);
        _population = new Label { Modulate = new Color(1, 1, 1, 0.7f), SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
        top.AddChild(_population);

        foreach (var (label, page) in new[] { ("Faiths", "w:faiths"), ("Prophets", "w:prophets"), ("Echoes", "w:echoes") })
        {
            var b = new Button { Text = label, Flat = true };
            b.Pressed += () => Navigate(page);
            top.AddChild(b);
            if (page == "w:echoes") _echoes = b;
        }
        top.AddChild(new VSeparator());

        var lensGroup = new ButtonGroup();
        foreach (var lens in Enum.GetValues<MapLens>())
        {
            var b = new Button { Text = lens.ToString(), ToggleMode = true, ButtonGroup = lensGroup, ButtonPressed = lens == MapLens.Terrain };
            b.Pressed += () => _map.Lens = lens;
            top.AddChild(b);
            _lensButtons.Add(b);
        }
        top.AddChild(new VSeparator());

        var group = new ButtonGroup();
        var buttons = new Button[SimRunner.Speeds.Length];
        string[] labels = { "Pause", "½", "1", "5", "25", "100" };
        for (int i = 0; i < labels.Length; i++)
        {
            int speed = SimRunner.Speeds[i];
            var b = new Button { Text = labels[i], ToggleMode = true, ButtonGroup = group, ButtonPressed = i == 2 };
            b.Pressed += () => _runner.TicksPerSecond = speed;
            top.AddChild(b);
            buttons[i] = b;
        }
        top.AddChild(new Label { Text = "yr/s  ", Modulate = new Color(1, 1, 1, 0.6f) });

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

        top2.AddChild(new HSeparator());
        _powerTarget = new Label { ClipText = true };
        top2.AddChild(_powerTarget);
        var powers = new HFlowContainer();
        top2.AddChild(powers);
        _rain = new Button { Text = "Send rain", TooltipText = $"Send rain over the region for {WeatherSeasons} seasons" };
        _rain.Pressed += () => CastWeather(WeatherIntent.SendRain);
        _withhold = new Button { Text = "Withhold rain", TooltipText = $"Withhold rain from the region for {WeatherSeasons} seasons" };
        _withhold.Pressed += () => CastWeather(WeatherIntent.WithholdRain);
        _sign = new Button { Text = $"Sign ({Powers.SignCost:0})", TooltipText = "Send a strange sign over this place. What it means is for them to decide." };
        _sign.Pressed += () => { if (_inspector.ContextSettlement >= 0) _runner.Submit(new SignCommand(_inspector.ContextSettlement)); };
        _speedButtons = buttons;
        powers.AddChild(_rain);
        powers.AddChild(_withhold);
        powers.AddChild(_sign);

        var words = new HFlowContainer();
        top2.AddChild(words);
        _personTarget = new Label();
        words.AddChild(_personTarget);
        _theme1 = ThemePicker(allowNone: false);
        _theme2 = ThemePicker(allowNone: true);
        words.AddChild(_theme1);
        words.AddChild(_theme2);
        _dream = new Button { Text = $"Dream ({Powers.DreamCost:0})", TooltipText = "Send a dream of the first theme. Cheap; easily forgotten, unless repeated." };
        _dream.Pressed += () => { if (_inspector.ContextPerson >= 0) _runner.Submit(new DreamCommand(_inspector.ContextPerson, SelectedTheme(_theme1)!.Value)); };
        _voice = new Button { Text = $"Voice ({Powers.VoiceCost:0})", TooltipText = "Speak to them awake, with one or two themes. They may refuse; if not, a prophet rises, and says it in their own words." };
        _voice.Pressed += () =>
        {
            if (_inspector.ContextPerson < 0) return;
            var first = SelectedTheme(_theme1)!.Value;
            var second = SelectedTheme(_theme2);
            _runner.Submit(new VoiceCommand(_inspector.ContextPerson, first, second == first ? null : second));
        };
        words.AddChild(_dream);
        words.AddChild(_voice);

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

    private static OptionButton ThemePicker(bool allowNone)
    {
        var o = new OptionButton { TooltipText = allowNone ? "Optional second theme" : "Theme" };
        if (allowNone) o.AddItem("—", 0);
        foreach (var t in Themes.All)
        {
            o.AddItem(t.ToString().ToLowerInvariant(), (int)t + 1);
            o.SetItemTooltip(o.ItemCount - 1, Themes.Gist(t));
        }
        return o;
    }

    private static Theme? SelectedTheme(OptionButton o)
    {
        int id = o.GetSelectedId();
        return id <= 0 ? null : (Theme)(id - 1);
    }

    /// <summary>Enables each power when it has a target and the region can pay for it.</summary>
    private void UpdatePowers(WorldSnapshot snap)
    {
        bool free = _free;
        int region = _inspector.ContextRegion;
        double presence = region >= 0 && region < snap.Presence.Length ? snap.Presence[region] : 0;
        bool Afford(double cost) => free || presence >= cost;
        double weather = Powers.WeatherCost * WeatherSeasons / 8.0;
        _rain.Disabled = _withhold.Disabled = region < 0 || !Afford(weather);
        _sign.Disabled = _inspector.ContextSettlement < 0 || !Afford(Powers.SignCost);
        bool person = _inspector.ContextPerson >= 0;
        _dream.Disabled = !person || !Afford(Powers.DreamCost);
        _voice.Disabled = !person || !Afford(Powers.VoiceCost);
        _powerTarget.Text = region >= 0
            ? $"Your Presence in {_runner.Map[region].Name}: {(free ? "unbounded" : presence.ToString("0"))}"
            : "Select a place to act on.";
        _personTarget.Text = person ? "Speak of" : "Choose a person to speak to:";
    }

    private bool _free;
    private readonly System.Collections.Generic.List<Button> _lensButtons = new();

    /// <summary>Shows a target ("r:3", "s:12", "p:345", "h:7") in the inspector and on the map.</summary>
    private void Navigate(string target) => _inspector.Show(target);

    private void OnNavigated()
    {
        int region = _inspector.ContextRegion;
        _map.Select(region, notify: false);
        _map.SelectSettlement(_inspector.ContextSettlement);
        if (_runner.Latest is { } snap) UpdatePowers(snap);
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
        DivineDream d => $"p:{d.Person}",
        DivineVoice v => $"p:{v.Person}",
        DivineSign g => $"s:{g.Settlement}",
        EchoDetected x => $"c:{x.Settlement}",
        ReligionEvent r when r.Person >= 0 => $"p:{r.Person}",
        ReligionEvent r when r.Movement >= 0 => $"m:{r.Movement}",
        ReligionEvent r when r.Faith >= 0 => $"f:{r.Faith}",
        ReligionEvent r when r.Deity >= 0 => $"d:{r.Deity}",
        ReligionEvent r when r.Settlement >= 0 => $"s:{r.Settlement}",
        _ => null,
    };

    private void CastWeather(WeatherIntent intent)
    {
        int region = _inspector.ContextRegion;
        if (region < 0) return;
        _runner.Submit(new WeatherCommand(_runner.Map[region].Id, intent, WeatherSeasons));
    }
}
