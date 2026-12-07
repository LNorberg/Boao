using System.Security.Cryptography;
using System.Text;

namespace Boao.Sim.Events;

/// <summary>
/// The true history of the world: every published event, in order, with its real cause.
/// The Chronicle (what people remember) is a separate, later system.
/// </summary>
public sealed class Ledger
{
    private readonly List<SimEvent> _entries = new();

    public IReadOnlyList<SimEvent> Entries => _entries;

    public int Count => _entries.Count;

    internal void Append(SimEvent e) => _entries.Add(e);

    public static string FormatLine(SimEvent e) => $"{e.Date} [{e.Cause}] {e.Kind}: {e.Describe()}";

    public void WriteText(TextWriter writer)
    {
        foreach (var e in _entries) writer.WriteLine(FormatLine(e));
    }

    /// <summary>
    /// Hash of the full Ledger text. Two runs with the same seed and inputs must produce the
    /// same hash; this is the main determinism check.
    /// </summary>
    public string ComputeHash()
    {
        using var sha = SHA256.Create();
        foreach (var e in _entries)
        {
            var bytes = Encoding.UTF8.GetBytes(FormatLine(e) + "\n");
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }
}
