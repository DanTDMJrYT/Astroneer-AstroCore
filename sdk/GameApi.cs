using System.IO.Compression;
using System.Text.Json;

namespace AstroCore;

public sealed record Param(string Name, string Type, string Direction);

[Flags]
public enum FunctionFlag : uint { Final = 1, Net = 0x40, Native = 0x400, Event = 0x800, Static = 0x2000, BlueprintCallable = 0x04000000, BlueprintEvent = 0x08000000 }

public sealed record GameFunction(string Class, string Name, FunctionFlag Flags, Param[] Params)
{
    public bool Has(FunctionFlag f) => (Flags & f) != 0;
    public Param? Return => Params.FirstOrDefault(p => p.Direction == "return");
    public Param[] Args => Params.Where(p => p.Direction != "return").ToArray();
    public override string ToString() => $"{Class}.{Name}({string.Join(", ", Args.Select(p => (p.Direction == "out" ? "out " : "") + p.Type + " " + p.Name))})" + (Return == null ? "" : " -> " + Return.Type);
}

public sealed record GameType(string Name, string Package, bool IsStruct, string? Super, int Size, Dictionary<string, string> Fields, Dictionary<string, GameFunction> Functions);

/// <summary>Every class, struct, enum and callable function of the game, read from the game itself (tools/ApiDump).</summary>
public static class GameApi
{
    public static string GameVersion { get; private set; } = "";
    public static readonly Dictionary<string, GameType> Types = new();
    public static readonly Dictionary<string, Dictionary<string, long>> Enums = new();

    static GameApi()
    {
        using Stream raw = typeof(GameApi).Assembly.GetManifestResourceStream("api.json.gz")!;
        using JsonDocument doc = JsonDocument.Parse(new GZipStream(raw, CompressionMode.Decompress));
        GameVersion = doc.RootElement.GetProperty("game").GetString()!;
        foreach (var t in doc.RootElement.GetProperty("types").EnumerateObject())
        {
            var functions = new Dictionary<string, GameFunction>();
            if (t.Value.TryGetProperty("functions", out var fs))
                foreach (var f in fs.EnumerateObject())
                    functions[f.Name] = new GameFunction(t.Name, f.Name, (FunctionFlag)f.Value[0].GetUInt32(),
                        f.Value[1].EnumerateArray().Select(p => new Param(p[0].GetString()!, p[1].GetString()!, p[2].GetString()!)).ToArray());
            Types[t.Name] = new GameType(t.Name, t.Value.GetProperty("package").GetString()!, t.Value.GetProperty("kind").GetString() == "struct",
                t.Value.GetProperty("super").GetString(), t.Value.GetProperty("size").GetInt32(),
                t.Value.GetProperty("fields").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!), functions);
        }
        foreach (var e in doc.RootElement.GetProperty("enums").EnumerateObject())
            Enums[e.Name] = e.Value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt64());
    }

    public static GameType Type(string name) => Types.TryGetValue(name, out var t) ? t : throw new ModException($"Astroneer has no type '{name}'.{Similar(name, Types.Keys)}");

    /// <summary>"PhysicalItem.GetItemName". Functions of parent classes are found as well.</summary>
    public static GameFunction Function(string path)
    {
        int dot = path.IndexOf('.');
        if (dot < 0) throw new ModException($"'{path}' should look like Class.Function.");
        string cls = path[..dot], name = path[(dot + 1)..];
        for (GameType? t = Type(cls); t != null; t = t.Super == null ? null : Types.GetValueOrDefault(t.Super))
            if (t.Functions.TryGetValue(name, out var f)) return f;
        throw new ModException($"{cls} has no function '{name}'.{Similar(name, Type(cls).Functions.Keys)}");
    }

    public static (string Owner, string Type) Field(string type, string name)
    {
        for (GameType? t = Type(type); t != null; t = t.Super == null ? null : Types.GetValueOrDefault(t.Super))
            if (t.Fields.TryGetValue(name, out var f)) return (t.Name, f);
        throw new ModException($"{type} has no variable '{name}'.{Similar(name, Type(type).Fields.Keys)}");
    }

    public static long Enum(string name, string value) =>
        !Enums.TryGetValue(name, out var e) ? throw new ModException($"Astroneer has no enum '{name}'.")
        : e.TryGetValue(value, out long v) ? v : throw new ModException($"{name} has no value '{value}'. It has: {string.Join(", ", e.Keys)}");

    public static bool IsA(string cls, string parent)
    {
        for (string? c = cls; c != null; c = Types.GetValueOrDefault(c)?.Super) if (c == parent) return true;
        return false;
    }

    static string Similar(string name, IEnumerable<string> all)
    {
        var hits = all.Where(n => n.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(n, StringComparison.OrdinalIgnoreCase) && n.Length > 4).OrderBy(n => Math.Abs(n.Length - name.Length)).Take(5).ToArray();
        return hits.Length == 0 ? "" : " Did you mean: " + string.Join(", ", hits) + "?";
    }
}

/// <summary>A mistake in a mod, found while building it.</summary>
public sealed class ModException(string message) : Exception(message);
