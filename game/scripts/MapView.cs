using System;
using Boao.Sim;
using Boao.Sim.World;
using Godot;

namespace Boao.Game;

/// <summary>
/// Schematic map for M0: regions as nodes, coloured by moisture, joined by neighbour links.
/// Replaced by the painted region map in M1.
/// </summary>
public partial class MapView : Control
{
    private const float NodeRadius = 20f;

    private static readonly Color Parchment = new(0.93f, 0.87f, 0.74f);
    private static readonly Color Ink = new(0.27f, 0.2f, 0.13f);
    private static readonly Color Dry = new(0.76f, 0.56f, 0.3f);
    private static readonly Color Green = new(0.42f, 0.6f, 0.3f);
    private static readonly Color Wet = new(0.2f, 0.42f, 0.65f);
    private static readonly Color Drought = new(0.72f, 0.16f, 0.1f);
    private static readonly Color Lapis = new(0.15f, 0.25f, 0.6f);

    private WorldMap? _map;
    private WorldSnapshot? _snapshot;

    public event Action<int>? RegionSelected;

    public int Selected { get; private set; } = -1;

    public void Setup(WorldMap map)
    {
        _map = map;
        QueueRedraw();
    }

    public void Show(WorldSnapshot snapshot)
    {
        if (ReferenceEquals(snapshot, _snapshot)) return;
        _snapshot = snapshot;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), Parchment);
        if (_map == null) return;

        var font = ThemeDB.FallbackFont;

        foreach (var r in _map.Regions)
            foreach (int n in r.Neighbours)
                if (n > r.Index)
                    DrawLine(ToScreen(r), ToScreen(_map[n]), Ink with { A = 0.35f }, 2f, true);

        foreach (var r in _map.Regions)
        {
            var p = ToScreen(r);
            double moisture = _snapshot?.Moisture[r.Index] ?? r.Moisture;
            DrawCircle(p, NodeRadius, MoistureColor((float)moisture));
            DrawArc(p, NodeRadius, 0, Mathf.Tau, 32, Ink, 1.5f, true);

            if (_snapshot?.InDrought[r.Index] == true)
                DrawArc(p, NodeRadius + 4, 0, Mathf.Tau, 32, Drought, 3f, true);
            if (r.Index == Selected)
                DrawArc(p, NodeRadius + 8, 0, Mathf.Tau, 32, Lapis, 3f, true);

            DrawString(font, p + new Vector2(-110, NodeRadius + 16), r.Name,
                HorizontalAlignment.Center, 220, 13, Ink);
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (_map == null || @event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
            return;

        int hit = -1;
        float best = (NodeRadius + 6) * (NodeRadius + 6);
        foreach (var r in _map.Regions)
        {
            float d = ToScreen(r).DistanceSquaredTo(click.Position);
            if (d < best) (best, hit) = (d, r.Index);
        }
        if (hit < 0) return;

        Select(hit);
        AcceptEvent();
    }

    public void Select(int region)
    {
        Selected = region;
        QueueRedraw();
        RegionSelected?.Invoke(region);
    }

    /// <summary>Fits the map canvas into the control, preserving aspect ratio, with a margin.</summary>
    private Vector2 ToScreen(Region r)
    {
        const float margin = 50f;
        float scale = Mathf.Min((Size.X - 2 * margin) / _map!.Width, (Size.Y - 2 * margin) / _map.Height);
        var offset = (Size - new Vector2(_map.Width, _map.Height) * scale) / 2;
        return offset + new Vector2(r.X, r.Y) * scale;
    }

    private static Color MoistureColor(float m) =>
        m < 0.5f ? Dry.Lerp(Green, m / 0.5f) : Green.Lerp(Wet, (m - 0.5f) / 0.5f);
}
