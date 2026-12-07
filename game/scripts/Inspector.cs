using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Boao.Sim;
using Boao.Sim.Commands;
using Boao.Sim.Core;
using Boao.Sim.Systems;
using Boao.Sim.World;
using Godot;
using Theme = Boao.Sim.World.Theme;

namespace Boao.Game;

/// <summary>
/// The side-panel inspector: a small hypertext browser over the living world. Targets are
/// strings such as "r:3" (region), "s:12" (settlement), "p:345" (person), "h:7" (house),
/// "f:2" (faith), "d:4" (god), "m:1" (movement), "c:12" (a settlement's chronicle) and
/// "w:faiths", "w:prophets" or "w:echoes" (the world's); every name it shows is a link, and
/// Back walks the history.
/// </summary>
public partial class Inspector : VBoxContainer
{
    private const int MaxHistory = 64;

    private static readonly string[] TraitWords =
        { "pious", "ambitious", "charismatic", "sceptical", "mystical", "zealous", "compassionate", "cunning", "brave", "lettered" };

    private readonly Stack<string> _back = new();
    private SimRunner _runner = null!;
    private Button _backButton = null!;
    private RichTextLabel _text = null!;
    private double _sinceRefresh;

    /// <summary>The current target, or null when nothing is selected.</summary>
    public string? Target { get; private set; }

    /// <summary>The region the current target is in, for powers that act on regions; -1 if none.</summary>
    public int ContextRegion { get; private set; } = -1;

    /// <summary>The settlement the current target is in or about; -1 if none.</summary>
    public int ContextSettlement { get; private set; } = -1;

    /// <summary>The living person the current target is, for powers that act on people; -1 if none.</summary>
    public int ContextPerson { get; private set; } = -1;

    /// <summary>Raised whenever the target changes (by a link, Back, or <see cref="Show"/>).</summary>
    public event Action? Navigated;

    public void Setup(SimRunner runner)
    {
        _runner = runner;
        var bar = new HBoxContainer();
        AddChild(bar);
        _backButton = new Button { Text = "◂ Back", Disabled = true };
        _backButton.Pressed += GoBack;
        bar.AddChild(_backButton);

        _text = new RichTextLabel
        {
            BbcodeEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ScrollActive = true,
            SelectionEnabled = false,
        };
        _text.MetaClicked += meta => Show(meta.AsString());
        AddChild(_text);
        Render();
    }

    public void Show(string? target, bool remember = true)
    {
        if (target == Target) return;
        if (remember && Target != null)
        {
            _back.Push(Target);
            if (_back.Count > MaxHistory)
            {
                var keep = _back.Take(MaxHistory).Reverse().ToList();
                _back.Clear();
                foreach (var t in keep) _back.Push(t);
            }
        }
        Target = target;
        Render();
        Navigated?.Invoke();
    }

    private void GoBack()
    {
        if (_back.Count == 0) return;
        Show(_back.Pop(), remember: false);
    }

    public override void _Process(double delta)
    {
        // Live view: refresh a few times a second while the world runs.
        _sinceRefresh += delta;
        if (_sinceRefresh < 0.3) return;
        _sinceRefresh = 0;
        Render();
    }

    private void Render()
    {
        _sinceRefresh = 0;
        _backButton.Disabled = _back.Count == 0;
        if (Target == null)
        {
            ContextRegion = ContextSettlement = ContextPerson = -1;
            Set("[b]Select a region or settlement[/b] on the map.\n\n" +
                "[color=#9a927f]Names in this panel and in the ledger are links.[/color]");
            return;
        }

        var (text, region, settlement, person) = _runner.Query(sim =>
        {
            var b = new Builder(sim.World);
            char kind = Target[0];
            string arg = Target.Length > 2 ? Target[2..] : "";
            int id = int.TryParse(arg, out int v) ? v : -1;
            var (t, r, st) = kind switch
            {
                'r' => b.Region(id),
                's' => b.Settlement(id),
                'p' => b.Person(id),
                'h' => b.House(id),
                'f' => b.Faith(id),
                'd' => b.Deity(id),
                'm' => b.Movement(id),
                'c' => b.ChronicleOf(id),
                'w' => b.World(arg),
                _ => ("Unknown target.", -1, -1),
            };
            int who = kind == 'p' && sim.World.PersonOrNull(id) is { IsAlive: true } ? id : -1;
            return (t, r, st, who);
        });
        ContextRegion = region;
        ContextSettlement = settlement;
        ContextPerson = person;
        Set(text);
    }

    private void Set(string bbcode)
    {
        // Keep the reader's scroll position across live refreshes.
        var bar = _text.GetVScrollBar();
        double scroll = bar.Value;
        _text.Text = bbcode;
        bar.Value = scroll;
    }

    /// <summary>Builds inspector pages. Runs under the runner's lock: read only, return strings.</summary>
    private sealed class Builder
    {
        private readonly WorldState _w;

        public Builder(WorldState w) => _w = w;

        private static string Muted(string s) => $"[color=#9a927f]{s}[/color]";
        private static string Warn(string s) => $"[color=#ff7a5c]{s}[/color]";
        private static string Heading(string s) => $"\n[b]{s}[/b]\n";

        private string RegionLink(int r) => $"[url=r:{r}]{_w.Map.Regions[r].Name}[/url]";
        private string SettlementLink(int s) => $"[url=s:{s}]{_w.Settlements[s].Name}[/url]";
        private string HouseLink(int h) => $"[url=h:{h}]{_w.Houses[h].Name}[/url]";

        private string PersonLink(int id, bool withAge = false)
        {
            var p = _w.Persons[id];
            string mark = p.Status switch
            {
                PersonStatus.Dead => " †",
                PersonStatus.Faded => " ·",
                _ => "",
            };
            string age = withAge ? Muted($" ({Age(p)})") : "";
            return $"[url=p:{id}]{p.Name}[/url]{mark}{age}";
        }

        private string Age(Person p)
        {
            int age = (int)_w.AgeYears(p);
            return p.Status switch
            {
                PersonStatus.Dead => $"died at {age}",
                PersonStatus.Faded => "faded",
                _ => $"{age}",
            };
        }

        private static string Date(long tick) => new SimDate(tick).ToString();

        private static string Year(long tick)
        {
            var d = new SimDate(tick);
            return $"{d.DisplayYear} {(d.IsBce ? "BCE" : "CE")}";
        }

        private static string Pop(double n) => n >= 10000 ? $"{n / 1000:N0}k" : $"{n:N0}";

        private static string Gold(string s) => $"[color=#d9a63a]{s}[/color]";
        private string DeityLink(int d) => $"[url=d:{d}]{_w.Religion.Deities[d].Name}[/url]";
        private string FaithLink(int f) => $"[url=f:{f}]{_w.Religion.Faiths[f].Name}[/url]";
        private string MovementLink(int m) => $"[url=m:{m}]{_w.Religion.Movements[m].Name}[/url]";

        /// <summary>A horizontal bar for a 0..1 value.</summary>
        private static string Bar(double v, int width = 16)
        {
            int n = (int)Math.Round(Math.Clamp(v, 0, 1) * width);
            string fill = n > 0 ? $"[bgcolor=#b8902f]{new string('\u00a0', n * 2)}[/bgcolor]" : "";
            string rest = n < width ? $"[bgcolor=#3b352b]{new string('\u00a0', (width - n) * 2)}[/bgcolor]" : "";
            return fill + rest;
        }

        private static string ThemeName(Theme t) => t.ToString().ToLowerInvariant();

        /// <summary>The themes most strongly held, with their gist.</summary>
        private static string Doctrine(double[] doctrine, double min = 0.35, int count = 3)
        {
            var top = Enumerable.Range(0, doctrine.Length).Where(i => doctrine[i] >= min)
                .OrderByDescending(i => doctrine[i]).Take(count).ToList();
            if (top.Count == 0) return Muted("No teaching held strongly.") + "\n";
            return string.Join("\n", top.Select(i => $"{ThemeName((Theme)i)} {Muted($"{doctrine[i]:P0} · {Themes.Gist((Theme)i)}")}")) + "\n";
        }

        private void Devotion(StringBuilder sb, BeliefProfile b, int count = 4)
        {
            var gods = Enumerable.Range(0, b.Devotion.Length).Where(i => b.Devotion[i] >= 0.03)
                .OrderByDescending(i => b.Devotion[i]).Take(count);
            foreach (int d in gods) sb.Append($"{Bar(b.Devotion[d], 12)} {b.Devotion[d],4:P0}  {DeityLink(d)}\n");
        }

        private static string StageWords(ProphetStage s) => s switch
        {
            ProphetStage.Calling => "hearing the call",
            ProphetStage.Proclaiming => "proclaiming",
            ProphetStage.Opposed => "opposed by the powerful",
            ProphetStage.Imprisoned => "in prison",
            ProphetStage.Exiled => "in exile",
            ProphetStage.Triumphant => "vindicated",
            ProphetStage.Obscure => "forgotten, unheeded",
            ProphetStage.Dead => "dead",
            _ => s.ToString(),
        };

        private static string OriginWords(ProphetOrigin o) => o switch
        {
            ProphetOrigin.True => Gold("called by you"),
            ProphetOrigin.Sincere => Muted("sincere: took a natural event for revelation"),
            _ => Muted("political: claims revelation for advantage"),
        };

        // ------------------------------------------------------------------ region

        public (string, int, int) Region(int index)
        {
            if (index < 0 || index >= _w.Map.Regions.Count) return ("Unknown region.", -1, -1);
            var r = _w.Map.Regions[index];
            double moisture = _w.Climate.Moisture[index];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{r.Name}[/b][/font_size]\n");
            sb.Append(Muted($"{r.Terrain} · water: {r.Water} · fertility {r.Fertility:P0} · {r.AreaKm2:N0} km²") + "\n");
            sb.Append($"Moisture now {moisture:P0} (usual {r.Moisture:P0})");
            if (_w.Climate.InDrought[index]) sb.Append("  " + Warn("· in drought"));
            sb.Append('\n');
            double presence = _w.Religion.Presence[index];
            sb.Append($"Your Presence {Bar(presence / BeliefSystem.PresenceCap)} {Gold($"{presence:0}")}" +
                      Muted($"  · dream {Powers.DreamCost:0} · sign {Powers.SignCost:0} · weather {Powers.WeatherCost:0} · voice {Powers.VoiceCost:0}") + "\n");

            var here = _w.ActiveSettlements.Where(s => s.Region == index).OrderByDescending(s => s.Population).ToList();
            sb.Append(Heading($"Settlements ({here.Count}) · {Pop(here.Sum(s => s.Population))} people"));
            foreach (var s in here) sb.Append(SettlementLine(s));
            if (here.Count == 0) sb.Append(Muted("No one lives here now.") + "\n");

            var faiths = here.Where(s => _w.Religion.FaithOf.ContainsKey(s.Id))
                .GroupBy(s => _w.Religion.FaithOf[s.Id]).OrderByDescending(g => g.Sum(s => s.Population)).ToList();
            if (faiths.Count > 0)
            {
                sb.Append(Heading("Faiths"));
                foreach (var g in faiths) sb.Append($"{FaithLink(g.Key)}  {Muted($"{g.Count()} places · {Pop(g.Sum(s => s.Population))}")}\n");
            }

            var gone = _w.Settlements.Where(s => s.Region == index && s.Abandoned).ToList();
            if (gone.Count > 0)
                sb.Append(Heading("Ruins")).Append(string.Join(", ", gone.Select(s => SettlementLink(s.Id)))).Append('\n');

            sb.Append(Heading("Neighbours"));
            sb.Append(string.Join(", ", r.Neighbours.Select(RegionLink)));
            return (sb.ToString(), index, -1);
        }

        private string SettlementLine(Settlement s)
        {
            string famine = s.InFamine ? "  " + Warn("famine") : "";
            return $"{SettlementLink(s.Id)}  {Muted($"{s.Type.ToString().ToLowerInvariant()} · {Pop(s.Population)}")}{famine}\n";
        }

        // ------------------------------------------------------------------ settlement

        public (string, int, int) Settlement(int id)
        {
            if (id < 0 || id >= _w.Settlements.Count) return ("Unknown settlement.", -1, -1);
            var s = _w.Settlements[id];
            var culture = _w.Cultures[s.Culture];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{s.Name}[/b][/font_size]\n");
            string kind = s.Livelihood == Livelihood.Herding ? "herders'" : "farming";
            sb.Append(Muted($"{(s.Abandoned ? "Ruined " : "")}{kind} {s.Type.ToString().ToLowerInvariant()} of {culture.Name.Replace("The ", "the ")} in ") +
                      RegionLink(s.Region) + "\n");
            if (s.FoundedTick > 0)
            {
                sb.Append(Muted($"Founded {Year(s.FoundedTick)}"));
                if (s.FoundedFrom >= 0) sb.Append(Muted(" by settlers from ") + SettlementLink(s.FoundedFrom));
                sb.Append('\n');
            }
            if (s.Abandoned)
            {
                sb.Append(Warn("Abandoned.") + "\n");
                return (sb.ToString(), s.Region, id);
            }

            sb.Append($"\nPeople: [b]{s.Population:N0}[/b]\n");
            double needPerSeason = s.Population;
            double storeSeasons = needPerSeason > 0 ? s.Food / needPerSeason : 0;
            sb.Append($"Stores: {storeSeasons:0.0} seasons");
            if (s.InFamine) sb.Append("   " + Warn($"Famine · {s.Hunger:P0} go hungry"));
            else if (s.Hunger > 0.05) sb.Append("   " + Muted($"{s.Hunger:P0} go hungry"));
            sb.Append('\n');

            var ruler = _w.PersonOrNull(s.Ruler);
            if (ruler != null)
            {
                sb.Append(Heading("Ruler"));
                sb.Append($"{_w.RulerTitle(s, ruler)} {PersonLink(ruler.Id, true)}");
                if (ruler.House >= 0) sb.Append(" of the " + HouseLink(ruler.House));
                sb.Append('\n');
                if (ruler.Spouse >= 0) sb.Append(Muted("Consort: ") + PersonLink(ruler.Spouse, true) + "\n");
            }

            var houses = _w.Houses.Where(h => !h.Extinct && h.Seat == id).ToList();
            if (houses.Count > 0)
            {
                sb.Append(Heading("Houses"));
                foreach (var h in houses)
                {
                    sb.Append(HouseLink(h.Id));
                    if (h.Priestly) sb.Append(Muted(" · keepers of the shrine"));
                    if (h.Head >= 0) sb.Append(Muted(" · head ") + PersonLink(h.Head));
                    sb.Append('\n');
                }
            }

            Belief(sb, s);

            var residents = _w.Residents(id).ToList();
            sb.Append(Heading($"Notable people ({residents.Count})"));
            var shown = residents.Where(p => _w.IsAdult(p))
                .OrderByDescending(p => p.Id == s.Ruler).ThenByDescending(p => p.House >= 0 && _w.Houses[p.House].Head == p.Id)
                .ThenBy(p => p.BirthTick).Take(24);
            sb.Append(string.Join(", ", shown.Select(p => PersonLink(p.Id))));
            int children = residents.Count(p => !_w.IsAdult(p));
            if (children > 0) sb.Append(Muted($"; and {children} children"));
            sb.Append('\n');

            var annals = _w.Chronicle.Of(id);
            sb.Append(Heading("Chronicle"));
            if (annals.Count == 0) sb.Append(Muted("Nothing written here yet.") + "\n");
            foreach (var e in annals.Skip(Math.Max(0, annals.Count - 4))) sb.Append(ChronicleLine(e));
            if (annals.Count > 4) sb.Append($"[url=c:{id}]Read all {annals.Count} entries[/url]\n");
            return (sb.ToString(), s.Region, id);
        }

        private static string ChronicleLine(ChronicleEntry e) =>
            Muted(Year(e.Tick)) + "  " + (e.Echo ? $"[i]{Gold(e.Text)}[/i]" : e.Text) + "\n";

        private void Belief(StringBuilder sb, Settlement s)
        {
            sb.Append(Heading("Belief"));
            if (_w.Religion.FaithOf.TryGetValue(s.Id, out int f)) sb.Append(Muted("Faith: ") + FaithLink(f) + "\n");
            sb.Append(Muted($"Fervour {s.Fervour:P0}"));
            if (s.Sanctity >= 0.5) sb.Append(Muted(" · ") + Gold("a holy place" + (s.Sanctity >= 2 ? ", much revered" : "")));
            sb.Append('\n');
            Devotion(sb, s.Belief);
            sb.Append(Doctrine(s.Belief.Doctrine));
            var movements = _w.Religion.Movements.Where(m => !m.Dissolved && m.Share(s.Id) >= 0.02)
                .OrderByDescending(m => m.Share(s.Id)).ToList();
            foreach (var m in movements)
                sb.Append($"{MovementLink(m.Id)} {Muted($"· {m.Share(s.Id):P0} of the people{(m.Adopted.Contains(s.Id) ? ", established here" : "")}")}\n");
            foreach (var pr in _w.Religion.Prophets.Where(pr => pr.Active && _w.Persons[pr.Person].Settlement == s.Id))
                sb.Append(Gold("✦ ") + Muted("Prophet here: ") + PersonLink(pr.Person) + Muted($", {StageWords(pr.Stage)}") + "\n");
        }

        // ------------------------------------------------------------------ person

        public (string, int, int) Person(int id)
        {
            var p = _w.PersonOrNull(id);
            if (p == null) return ("Unknown person.", -1, -1);
            var s = _w.Settlements[p.Settlement];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{p.Name}[/b][/font_size]");
            if (p.House >= 0) sb.Append(" of the " + HouseLink(p.House));
            sb.Append('\n');

            string standing = p.IsAlive ? _w.Standing(p) : "";
            string sex = p.Sex == Sex.Male ? "Man" : "Woman";
            if (p.IsAlive)
            {
                string where = s.Ruler == p.Id ? $"{_w.RulerTitle(s, p)} of {SettlementLink(s.Id)}"
                    : standing.StartsWith("of ") ? Muted("of ") + SettlementLink(s.Id)
                    : standing + Muted(" · ") + SettlementLink(s.Id);
                sb.Append(Muted($"{sex}, {(int)_w.AgeYears(p)} · ") + where);
                sb.Append('\n');
            }
            sb.Append(Muted($"Born {Date(p.BirthTick)}") + "\n");
            if (p.Status == PersonStatus.Dead)
            {
                string cause = p.DeathCause switch
                {
                    DeathCause.Famine => Muted(" · ") + Warn("famine"),
                    DeathCause.Childbirth => Muted(" · in childbirth"),
                    _ => "",
                };
                sb.Append(Muted($"Died {Date(p.EndTick)}, aged {(int)_w.AgeYears(p)}, in ") + SettlementLink(s.Id) + cause + "\n");
            }
            else if (p.Status == PersonStatus.Faded)
            {
                sb.Append(Muted($"From {Year(p.EndTick)} lost to the record among the common folk of ") + SettlementLink(s.Id) + "\n");
            }

            var traits = Enumerable.Range(0, global::Boao.Sim.World.Person.TraitCount)
                .Where(i => p.Traits[i] >= 0.68f).OrderByDescending(i => p.Traits[i]).Take(3).Select(i => TraitWords[i]).ToList();
            if (traits.Count > 0) sb.Append(Muted("Known as ") + string.Join(", ", traits) + "\n");

            Faith(sb, p);
            sb.Append(Heading("Family"));
            Relation(sb, "Father", p.Father);
            Relation(sb, "Mother", p.Mother);
            if (p.Spouse >= 0) Relation(sb, p.Sex == Sex.Male ? "Wife" : "Husband", p.Spouse);
            if (p.FormerSpouses.Count > 0)
                sb.Append(Muted("Before: ") + string.Join(", ", p.FormerSpouses.Distinct().Select(i => PersonLink(i)))).Append('\n');

            var siblings = Siblings(p);
            if (siblings.Count > 0)
                sb.Append(Muted("Siblings: ") + string.Join(", ", siblings.Select(i => PersonLink(i)))).Append('\n');
            if (p.Children.Count > 0)
            {
                sb.Append(Muted("Children: ") + string.Join(", ", p.Children.OrderBy(c => _w.Persons[c].BirthTick).Select(c => PersonLink(c, true))));
                sb.Append('\n');
            }

            int grandchildren = p.Children.Sum(c => _w.Persons[c].Children.Count);
            if (grandchildren > 0) sb.Append(Muted($"{grandchildren} grandchildren") + "\n");
            return (sb.ToString(), s.Region, s.Id);
        }

        private void Faith(StringBuilder sb, Person p)
        {
            bool any = p.Prophet >= 0 || p.Follows >= 0 || p.Dreams > 0 || p.CallingsRefused > 0;
            if (!any) return;
            sb.Append(Heading("Faith"));
            if (p.Dreams > 0)
                sb.Append(Muted($"You have sent {p.Dreams} dream{(p.Dreams > 1 ? "s" : "")}") +
                          (p.DreamTheme is { } t ? Muted($", the last of {ThemeName(t)}") : "") + "\n");
            if (p.CallingsRefused > 0) sb.Append(Muted($"Refused the call {p.CallingsRefused} time{(p.CallingsRefused > 1 ? "s" : "")}") + "\n");
            if (p.Follows >= 0 && (p.Prophet < 0 || _w.Religion.Prophets[p.Prophet].Movement != p.Follows))
                sb.Append(Muted("Follows ") + MovementLink(p.Follows) + "\n");
            if (p.Prophet < 0) return;

            var pr = _w.Religion.Prophets[p.Prophet];
            sb.Append(Gold("✦ Prophet") + Muted($" since {Year(pr.CalledTick)}, ") + StageWords(pr.Stage) + "\n");
            sb.Append(OriginWords(pr.Origin) + "\n");
            if (pr.Deity >= 0) sb.Append(Muted("Speaks for ") + DeityLink(pr.Deity) + "\n");
            if (pr.Sent.Count > 0) sb.Append(Muted("You said: ") + string.Join(", ", pr.Sent.Select(t => $"{ThemeName(t)} {Muted($"({Themes.Gist(t)})")}")) + "\n");
            sb.Append(Muted("Proclaims:") + "\n" + Doctrine(pr.Themes, 0.25, 4));
            if (pr.LawForm != null) sb.Append(Muted("The law: ") + pr.LawForm + "\n");
            if (pr.Target >= 0) sb.Append(Muted("Against: ") + SettlementLink(pr.Target) + "\n");
            if (pr.Movement >= 0) sb.Append(Muted("Following: ") + MovementLink(pr.Movement) + "\n");
            if (pr.Disciples.Count > 0) sb.Append(Muted("Disciples: ") + string.Join(", ", pr.Disciples.Select(d => PersonLink(d)))) .Append('\n');
        }

        // ------------------------------------------------------------------ faith

        public (string, int, int) Faith(int id)
        {
            if (id < 0 || id >= _w.Religion.Faiths.Count) return ("Unknown faith.", -1, -1);
            var f = _w.Religion.Faiths[id];
            var places = f.Settlements.Where(i => _w.Settlements[i].IsActive).Select(i => _w.Settlements[i])
                .OrderByDescending(x => x.Population).ToList();
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{Capital(f.Name)}[/b][/font_size]\n");
            sb.Append(Muted($"Since {Year(f.FoundedTick)}"));
            if (f.Extinct) sb.Append("  " + Warn($"· gone by {Year(f.EndTick)}"));
            else sb.Append(Muted($" · {places.Count} places · {Pop(places.Sum(x => x.Population))} people"));
            sb.Append('\n');
            if (f.Movement >= 0) sb.Append(Muted("Grew from ") + MovementLink(f.Movement) + "\n");
            sb.Append(Heading("Gods"));
            Devotion(sb, f.Centre, 6);
            sb.Append(Heading("Teaching"));
            sb.Append(Doctrine(f.Centre.Doctrine, 0.3, 5));
            if (places.Count > 0)
            {
                sb.Append(Heading("Places"));
                foreach (var x in places.Take(40)) sb.Append(SettlementLine(x));
                if (places.Count > 40) sb.Append(Muted($"and {places.Count - 40} more") + "\n");
            }
            var centre = places.FirstOrDefault();
            return (sb.ToString(), centre?.Region ?? -1, -1);
        }

        private static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

        // ------------------------------------------------------------------ god

        public (string, int, int) Deity(int id)
        {
            if (id < 0 || id >= _w.Religion.Deities.Count) return ("Unknown god.", -1, -1);
            var d = _w.Religion.Deities[id];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{d.Name}[/b][/font_size]");
            if (d.Epithet.Length > 0) sb.Append(Muted($", {d.Epithet}"));
            sb.Append('\n');
            if (d.Domains != Domain.None) sb.Append(Muted("Governs " + d.Domains.ToString().ToLowerInvariant()) + "\n");
            if (d.Revealer >= 0)
                sb.Append(Muted($"First proclaimed {Year(d.FirstTick)} by ") + PersonLink(_w.Religion.Prophets[d.Revealer].Person) + "\n");
            else if (d.Culture >= 0) sb.Append(Muted($"An old god of {_w.Cultures[d.Culture].Name.Replace("The ", "the ")}") + "\n");
            sb.Append(Muted($"Transcendent {d.Transcendence:P0} · personal {d.Personal:P0} · moral {d.Morality:P0}") + "\n");

            sb.Append(Heading("Reputation"));
            sb.Append(Muted($"Credited with what befalls: {d.Attributed:0.0}") + "\n");
            sb.Append(Muted("Of that, truly your acts: ") + Gold($"{d.AttributedDivine:0.0}") + Muted($" · {d.DivineShare:P0} of worship of {d.Name} feeds your Presence") + "\n");

            var worship = _w.ActiveSettlements.Where(x => x.Belief.Devotion.Length > id && x.Belief.Devotion[id] >= 0.1)
                .OrderByDescending(x => x.Belief.Devotion[id] * x.Population).ToList();
            sb.Append(Heading($"Worshipped in {worship.Count} places · {Pop(worship.Sum(x => x.Belief.Devotion[id] * x.Population))} devotees"));
            foreach (var x in worship.Take(30))
                sb.Append($"{Bar(x.Belief.Devotion[id], 8)} {SettlementLink(x.Id)} {Muted($"{x.Belief.Devotion[id]:P0}")}\n");
            var chief = _w.Religion.Faiths.Where(f => !f.Extinct && f.ChiefDeity == id).ToList();
            if (chief.Count > 0) sb.Append(Heading("Chief god of")).Append(string.Join(", ", chief.Select(f => FaithLink(f.Id)))).Append('\n');
            return (sb.ToString(), worship.FirstOrDefault()?.Region ?? -1, -1);
        }

        // ------------------------------------------------------------------ movement

        public (string, int, int) Movement(int id)
        {
            if (id < 0 || id >= _w.Religion.Movements.Count) return ("Unknown movement.", -1, -1);
            var m = _w.Religion.Movements[id];
            var founder = _w.Religion.Prophets[m.Founder];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]{Capital(m.Name)}[/b][/font_size]\n");
            string state = m.Dissolved ? Warn("dissolved") : m.Settled ? "settled into an established faith" : $"spreading · momentum {m.Momentum:P0}";
            sb.Append(Muted($"Since {Year(m.FoundedTick)} · ") + state + "\n");
            sb.Append(Muted("Founded by ") + PersonLink(founder.Person) + Muted($" ({OriginWordsPlain(founder.Origin)})") + "\n");
            if (m.Leader >= 0 && m.Leader != founder.Person) sb.Append(Muted("Led by ") + PersonLink(m.Leader) + "\n");
            if (m.Parent >= 0) sb.Append(Muted("Split from ") + MovementLink(m.Parent) + "\n");
            if (founder.Deity >= 0) sb.Append(Muted("Their god: ") + DeityLink(founder.Deity) + "\n");
            sb.Append(Heading("Teaching"));
            sb.Append(Doctrine(m.Profile.Doctrine, 0.3, 5));
            if (founder.LawForm != null) sb.Append(Muted("The law: ") + founder.LawForm + "\n");
            var followers = m.Followers.Where(kv => kv.Value >= 0.01 && _w.Settlements[kv.Key].IsActive)
                .OrderByDescending(kv => kv.Value * _w.Settlements[kv.Key].Population).ToList();
            sb.Append(Heading($"Followers · {Pop(followers.Sum(kv => kv.Value * _w.Settlements[kv.Key].Population))}"));
            foreach (var (sid, share) in followers.Take(30))
                sb.Append($"{Bar(share, 8)} {SettlementLink(sid)} {Muted($"{share:P0}{(m.Adopted.Contains(sid) ? " · established" : "")}")}\n");
            if (followers.Count == 0) sb.Append(Muted("None remain.") + "\n");
            var at = _w.Settlements[founder.CalledAt];
            return (sb.ToString(), at.Region, at.Id);
        }

        private static string OriginWordsPlain(ProphetOrigin o) => o switch
        {
            ProphetOrigin.True => "called by you",
            ProphetOrigin.Sincere => "sincere",
            _ => "political",
        };

        // ------------------------------------------------------------------ chronicle

        public (string, int, int) ChronicleOf(int id)
        {
            if (id < 0 || id >= _w.Settlements.Count) return ("Unknown settlement.", -1, -1);
            var s = _w.Settlements[id];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]The Chronicle of {s.Name}[/b][/font_size]\n");
            sb.Append(Muted("What its people wrote down, as they understood it.") + "\n\n");
            var annals = _w.Chronicle.Of(id);
            foreach (var e in annals.Skip(Math.Max(0, annals.Count - 200))) sb.Append(ChronicleLine(e)).Append('\n');
            if (annals.Count == 0) sb.Append(Muted("Nothing written here yet.") + "\n");
            return (sb.ToString(), s.Region, id);
        }

        // ------------------------------------------------------------------ world

        public (string, int, int) World(string what)
        {
            var sb = new StringBuilder();
            switch (what)
            {
                case "faiths":
                    sb.Append("[font_size=20][b]The faiths of the world[/b][/font_size]\n");
                    var live = _w.Religion.Faiths.Where(f => !f.Extinct)
                        .Select(f => (f, people: f.Settlements.Where(i => _w.Settlements[i].IsActive).Sum(i => _w.Settlements[i].Population)))
                        .OrderByDescending(x => x.people).ToList();
                    sb.Append(Muted($"{live.Count} living · {_w.Religion.Faiths.Count - live.Count} gone · {_w.Religion.Deities.Count} gods known") + "\n\n");
                    foreach (var (f, people) in live)
                        sb.Append($"{FaithLink(f.Id)}  {Muted($"{f.Settlements.Count} places · {Pop(people)} · chief god")} {DeityLink(f.ChiefDeity)}\n");
                    var credited = _w.Religion.Deities.Where(d => d.AttributedDivine > 0).OrderByDescending(d => d.AttributedDivine).Take(8).ToList();
                    if (credited.Count > 0)
                    {
                        sb.Append(Heading("Gods credited with your acts"));
                        foreach (var d in credited) sb.Append($"{DeityLink(d.Id)} {Muted($"{d.AttributedDivine:0.0} of {d.Attributed:0.0} · {d.DivineShare:P0}")}\n");
                    }
                    break;
                case "prophets":
                    sb.Append("[font_size=20][b]Prophets[/b][/font_size]\n");
                    var all = _w.Religion.Prophets.OrderByDescending(p => p.Active).ThenByDescending(p => p.CalledTick).ToList();
                    sb.Append(Muted($"{all.Count(p => p.Active)} active · {all.Count} in all") + "\n\n");
                    foreach (var p in all.Take(80))
                    {
                        var who = _w.Persons[p.Person];
                        sb.Append((p.Origin == ProphetOrigin.True ? Gold("✦ ") : "") + PersonLink(p.Person) + Muted($" of {_w.Settlements[who.Settlement].Name} · {Year(p.CalledTick)} · {StageWords(p.Stage)}"));
                        if (p.Movement >= 0) sb.Append(Muted(" · ") + MovementLink(p.Movement));
                        sb.Append('\n');
                    }
                    break;
                case "echoes":
                    sb.Append("[font_size=20][b]Echoes[/b][/font_size]\n");
                    sb.Append(Muted("Where history has fallen into the shape of a story told before.") + "\n");
                    var echoes = _w.Chronicle.Echoes;
                    if (echoes.Count == 0) sb.Append("\n" + Muted("None yet."));
                    for (int i = echoes.Count - 1; i >= 0 && i >= echoes.Count - 60; i--)
                    {
                        var e = echoes[i];
                        sb.Append($"\n[b]{Capital(e.Title)}[/b] {Muted($"· {e.Strength:P0} · {Year(e.Tick)} · ")}{SettlementLink(e.Settlement)}\n");
                        sb.Append(e.Summary);
                        if (e.Person >= 0) sb.Append(Muted(" · ") + PersonLink(e.Person));
                        sb.Append($"\n[i]{Gold(e.Passage)}[/i]\n");
                    }
                    break;
                default:
                    return ("Unknown page.", -1, -1);
            }
            return (sb.ToString(), -1, -1);
        }

        private void Relation(StringBuilder sb, string label, int id)
        {
            if (id < 0) return;
            sb.Append(Muted(label + ": ") + PersonLink(id, true) + "\n");
        }

        private List<int> Siblings(Person p)
        {
            var set = new SortedSet<int>();
            foreach (int parent in new[] { p.Father, p.Mother })
                if (parent >= 0)
                    foreach (int c in _w.Persons[parent].Children)
                        if (c != p.Id) set.Add(c);
            return set.OrderBy(c => _w.Persons[c].BirthTick).ToList();
        }

        // ------------------------------------------------------------------ house

        public (string, int, int) House(int id)
        {
            if (id < 0 || id >= _w.Houses.Count) return ("Unknown house.", -1, -1);
            var h = _w.Houses[id];
            var seat = _w.Settlements[h.Seat];
            var sb = new StringBuilder();
            sb.Append($"[font_size=20][b]The {h.Name}[/b][/font_size]\n");
            sb.Append(Muted($"{_w.Cultures[h.Culture].Name.Replace("The ", "")} · ") + (h.Priestly ? "keepers of the shrine · " : "") +
                      Muted("seat ") + SettlementLink(seat.Id) + "\n");
            sb.Append(Muted($"Risen {Year(h.FoundedTick)}"));
            if (h.Extinct) sb.Append("  " + Warn("· extinct"));
            sb.Append('\n');
            if (h.Head >= 0) sb.Append(Muted("Head: ") + PersonLink(h.Head, true) + "\n");

            var living = _w.Active.Select(i => _w.Persons[i]).Count(p => p.IsAlive && p.House == id);
            sb.Append(Muted($"{living} living members on record") + "\n");

            sb.Append(Heading("Line"));
            var tree = new StringBuilder();
            int lines = 0;
            Tree(tree, h.Founder, h.Id, 0, ref lines);
            sb.Append(tree);
            if (lines >= TreeLimit) sb.Append(Muted("…") + "\n");
            return (sb.ToString(), seat.Region, seat.Id);
        }

        private const int TreeLimit = 80;

        private void Tree(StringBuilder sb, int id, int house, int depth, ref int lines)
        {
            if (lines >= TreeLimit || depth > 12) return;
            var p = _w.Persons[id];
            lines++;
            sb.Append(new string(' ', depth * 3)).Append(depth > 0 ? "└ " : "");
            sb.Append(PersonLink(id));
            string years = p.IsAlive ? $"b. {Year(p.BirthTick)}" : $"{Year(p.BirthTick)}–{Year(p.EndTick)}";
            sb.Append(Muted($"  {years}"));
            if (p.Spouse >= 0) sb.Append(Muted(" · m. ") + PersonLink(p.Spouse));
            sb.Append('\n');
            // Follow the house through members only (children born into another house end the line here).
            foreach (int c in p.Children.OrderBy(c => _w.Persons[c].BirthTick))
                if (_w.Persons[c].House == house) Tree(sb, c, house, depth + 1, ref lines);
        }
    }
}
