using System.Reflection;

namespace Boao.Sim.Core;

/// <summary>
/// Access to game data files under /data, which are embedded into this assembly at build time.
/// Paths are relative to /data and use forward slashes, e.g. "map/regions.json".
/// </summary>
public static class DataFiles
{
    private static readonly Assembly Asm = typeof(DataFiles).Assembly;

    public static IEnumerable<string> List() =>
        Asm.GetManifestResourceNames()
           .Where(n => n.StartsWith("data/") || n.StartsWith("data\\"))
           .Select(n => n[5..].Replace('\\', '/'));

    public static string ReadText(string path)
    {
        string? name = Asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.Replace('\\', '/') == "data/" + path);
        if (name == null) throw new FileNotFoundException($"Embedded data file not found: {path}");
        using var stream = Asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
