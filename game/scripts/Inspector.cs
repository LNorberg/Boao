using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Boao.Sim;
using Boao.Sim.Core;
using Boao.Sim.World;
using Godot;

namespace Boao.Game;

/// <summary>
/// The side-panel inspector: a small hypertext browser over the living world. Targets are
/// strings such as "r:3" (region), "s:12" (settlement), "p:345" (person) and "h:7" (house);
/// every name it shows is a link, and Back walks the history.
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
            ContextRegion = ContextSettlement = -1;
            Set("[b]Select a region or settlement[/b] on the map.\n\n" +
                "[color=#9a927f]Names in this panel and in the ledger are links.[/color]");
            return;
        }

        var (text, region, settlement) = _runner.Query(sim =>
        {
            var b = new Builder(sim.World);
            char kind = Target[0];
            int id = int.TryParse(Target.AsSpan(2), out int v) ? v : -1;
            return kind switch
            {
                'r' => b.Region(id),
                's' => b.Settlement(id),
                'p' => b.Person(id),
                'h' => b.House(id),
                _ => ("Unknown target.", -1, -1),
            };
        });
        ContextRegion = region;
        ContextSettlement = settlement;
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

            var here = _w.ActiveSettlements.Where(s => s.Region == index).OrderByDescending(s => s.Population).ToList();
            sb.Append(Heading($"Settlements ({here.Count}) · {Pop(here.Sum(s => s.Population))} people"));
            foreach (var s in here) sb.Append(SettlementLine(s));
            if (here.Count == 0) sb.Append(Muted("No one lives here now.") + "\n");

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

            var residents = _w.Residents(id).ToList();
            sb.Append(Heading($"Notable people ({residents.Count})"));
            var shown = residents.Where(p => _w.IsAdult(p))
                .OrderByDescending(p => p.Id == s.Ruler).ThenByDescending(p => p.House >= 0 && _w.Houses[p.House].Head == p.Id)
                .ThenBy(p => p.BirthTick).Take(24);
            sb.Append(string.Join(", ", shown.Select(p => PersonLink(p.Id))));
            int children = residents.Count(p => !_w.IsAdult(p));
            if (children > 0) sb.Append(Muted($"; and {children} children"));
            sb.Append('\n');
            return (sb.ToString(), s.Region, id);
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
