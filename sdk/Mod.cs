using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AstroCore;

/// <summary>
/// A mod for Astroneer, written in C# and built into a single .pak. Players need a mod loader and that file, nothing else:
/// no UE4SS and no AstroCore.
/// </summary>
public sealed class Mod
{
    /// <summary>The player's controller. It exists once per player as long as they are in a world, so this is where most mods belong.</summary>
    public const string PlayerController = "/Game/Globals/PlayControllerInstance";

    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public string Author { get; }
    public string Description { get; init; } = "";
    /// <summary>Who needs the mod in co-op: "serverclient" (everyone), "client", "server" or "none".</summary>
    public string Sync { get; init; } = "serverclient";
    public string Homepage { get; init; } = "";

    readonly List<ModAsset> assets = new();
    readonly SortedDictionary<string, SortedSet<string>> components = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, SortedDictionary<string, SortedSet<string>>> lists = new(StringComparer.Ordinal);
    readonly List<(string From, string To)> files = new();
    readonly List<ItemCopy> copies = new();
    readonly List<(string Path, Shape Shape, string From, string Material)> models = new();

    public Mod(string id, string name, string version, string author)
    {
        if (!Regex.IsMatch(id, "^[A-Za-z][A-Za-z0-9]*$")) throw new ModException("The id may only have letters and digits.");
        if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+$")) throw new ModException("The version has to look like 1.0.0.");
        Id = id; Name = name; Version = version; Author = author;
    }

    string Folder => $"/Game/Mods/{Regex.Replace(Author, "[^A-Za-z0-9]", "")}/{Id}";

    /// <summary>Where the game's own files are unpacked to (only a few, on the first build).</summary>
    public static string GameFiles { get; set; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstroCore", "game-files");
    public static string GamePak { get; set; } = Environment.GetEnvironmentVariable("GAME_PAK") ?? System.IO.Path.Combine(
        Environment.GetFolderPath(OperatingSystem.IsWindows() ? Environment.SpecialFolder.ProgramFilesX86 : Environment.SpecialFolder.UserProfile),
        OperatingSystem.IsWindows() ? "Steam/steamapps/common/ASTRONEER/Astro/Content/Paks/pakchunk0-WindowsNoEditor.pak" : ".steam/debian-installation/steamapps/common/ASTRONEER/Astro/Content/Paks/pakchunk0-WindowsNoEditor.pak");
    public static string Repak { get; set; } = Environment.GetEnvironmentVariable("REPAK") ?? "repak";

    internal static string GameFile(string path)
    {
        string file = System.IO.Path.Combine(GameFiles, path + ".uasset");
        if (File.Exists(file)) return file;
        if (!File.Exists(GamePak)) throw new ModException($"Astroneer was not found at {GamePak}. Set GAME_PAK to its pakchunk0-WindowsNoEditor.pak.");
        Directory.CreateDirectory(GameFiles);
        Run(null, "unpack", "-q", "-f", "-i", path + ".*", "-o", GameFiles, GamePak);
        return File.Exists(file) ? file : throw new ModException($"The game has no file {path}.");
    }

    static void Run(string? folder, params string[] args)
    {
        var info = new ProcessStartInfo(Repak) { WorkingDirectory = folder ?? "", RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string a in args) info.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception) { throw new ModException("repak was not found. Install it from https://github.com/trumank/repak or set REPAK to its path."); }
        var output = p.StandardOutput.ReadToEndAsync();
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new ModException($"repak {args[0]} failed: {error}{output.Result}");
    }

    /// <summary>Adds code to every player (or to every object of another Blueprint).</summary>
    /// <param name="name">Name of the component, for example "MyMod".</param>
    /// <param name="tick">Runs over and over.</param>
    /// <param name="begin">Runs once, when the object appears.</param>
    /// <param name="every">Seconds between two ticks. 0 is every frame, which keys need.</param>
    /// <param name="attachTo">The Blueprint that gets it. The mod loader adds it there, together with those of other mods.</param>
    public ModAsset Component(string name, Action<Script>? tick = null, Action<Script>? begin = null, float every = 0, string attachTo = PlayerController)
    {
        if (tick == null && begin == null) throw new ModException("A component needs a tick or a begin script.");
        var events = new List<string>();
        if (begin != null) events.Add("ReceiveBeginPlay");
        if (tick != null) events.Add("ReceiveTick");
        ModAsset a = Add(name, "ActorComponent", events.ToArray(), every);
        if (begin != null) a.Write("ReceiveBeginPlay", begin);
        if (tick != null) a.Write("ReceiveTick", tick);
        if (!components.TryGetValue(attachTo, out var list)) components[attachTo] = list = new(StringComparer.Ordinal);
        list.Add(a.Path);
        return a;
    }

    /// <summary>Settings or progress that belong to the player and not to one world. Use it in scripts with s.Open(store).</summary>
    public Store Store(string name, params (string Name, T Type)[] fields)
    {
        ModAsset a = Add(name, "SaveGame", [], 0);
        foreach (var (field, type) in fields) a.AddField(field, type, UAssetAPI.UnrealTypes.EPropertyFlags.CPF_Edit | UAssetAPI.UnrealTypes.EPropertyFlags.CPF_BlueprintVisible);
        return new Store(a, $"{Id}_{name}");
    }

    /// <summary>Your own version of an item of the game, for example Copy("MyStorage", "/Game/Components_Large/Storage_Large").</summary>
    public ItemCopy Copy(string name, string original)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]*$")) throw new ModException($"'{name}' is not a valid name.");
        var c = new ItemCopy(GameFile("Astro/Content" + original["/Game".Length..]), original, $"{Folder}/{name}");
        if (assets.Any(x => x.Path == c.Path) || copies.Any(x => x.Path == c.Path)) throw new ModException($"There already is a '{name}'.");
        copies.Add(c);
        return c;
    }

    /// <summary>A 3D model of your own. Returns its path, for SetModel or s.Asset(path, "StaticMesh"). It has the collision of the game's model "from":
    /// choose one of about the same shape if it is for an item, any other for something that is only looked at.</summary>
    public string Model(string name, Shape shape, string from = "/Game/Models/Sockets/Socket_T4", string material = "/Game/Materials/modules/palette_exo_modern")
    {
        string path = $"{Folder}/{name}";
        if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]*$")) throw new ModException($"'{name}' is not a valid name.");
        if (assets.Any(x => x.Path == path) || copies.Any(x => x.Path == path) || models.Any(x => x.Path == path)) throw new ModException($"There already is a '{name}'.");
        models.Add((path, shape, from, material));
        return path;
    }

    internal ModAsset Add(string name, string parent, string[] events, float every)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9_]*$")) throw new ModException($"'{name}' is not a valid name.");
        var a = new ModAsset(GameFile(ModAsset.Template), $"{Folder}/{name}", parent, events, every);
        if (assets.Any(x => x.Path == a.Path)) throw new ModException($"There already is a '{name}'.");
        assets.Add(a);
        return a;
    }

    /// <summary>Lets a printer print another item. The item is a Blueprint path such as "/Game/Components_Medium/MyItem".</summary>
    public void AddRecipe(Printer printer, string item) => AddToList(printer switch
    {
        Printer.Backpack => "/Game/Items/BackpackRail",
        Printer.Small => "/Game/Components_Small/Printer_Breadboards_T1",
        Printer.Medium => "/Game/Components_Medium/Printer_Breadboards_T2",
        _ => "/Game/Components_Large/Printer_Breadboards_T3",
    }, printer == Printer.Backpack ? "Printer.Blueprints" : "PrinterComponent.Blueprints", item);

    /// <summary>Adds an entry to a list inside one of the game's files. The mod loader merges it with other mods.</summary>
    public void AddToList(string asset, string list, string entry)
    {
        if (!lists.TryGetValue(asset, out var a)) lists[asset] = a = new(StringComparer.Ordinal);
        if (!a.TryGetValue(list, out var l)) a[list] = l = new(StringComparer.Ordinal);
        l.Add(entry);
    }

    /// <summary>Puts a file of yours into the mod, for example a cooked model. "to" is its place in the game: Astro/Content/...</summary>
    public void AddFile(string from, string to) => files.Add((from, to));

    public string Metadata()
    {
        var o = new JsonObject
        {
            ["schema_version"] = 2, ["name"] = Name, ["mod_id"] = Id, ["author"] = Author, ["description"] = Description, ["version"] = Version,
            ["game_build"] = GameApi.GameVersion, ["sync"] = Sync, ["enable_ue4ss"] = false,
        };
        if (Homepage != "") o["homepage"] = Homepage;
        var integrator = new JsonObject();
        JsonArray Array(IEnumerable<string> l) => new(l.Select(x => (JsonNode)x!).ToArray());
        if (components.Count > 0) integrator["linked_actor_components"] = new JsonObject(components.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)Array(c.Value))));
        if (lists.Count > 0) integrator["item_list_entries"] = new JsonObject(lists.Select(a => KeyValuePair.Create(a.Key, (JsonNode?)new JsonObject(a.Value.Select(l => KeyValuePair.Create(l.Key, (JsonNode?)Array(l.Value)))))));
        if (integrator.Count > 0) o["integrator"] = integrator;
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    /// <summary>Writes the finished mod to this folder and returns the path of the .pak.</summary>
    public string Build(string folder)
    {
        folder = System.IO.Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        string stage = Directory.CreateTempSubdirectory("astrocore-").FullName;
        try
        {
            foreach (ModAsset a in assets) a.Save(stage);
            foreach (ItemCopy c in copies) c.Save(stage);
            foreach (var (path, shape, from, material) in models) shape.Save(GameFile("Astro/Content" + from["/Game".Length..]), from, path, material, stage);
            foreach (var (from, to) in files)
            {
                string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(stage, to));
                if (!target.StartsWith(stage + System.IO.Path.DirectorySeparatorChar)) throw new ModException($"{to} is outside of the mod.");
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                File.Copy(from, target);
            }
            File.WriteAllText(System.IO.Path.Combine(stage, "metadata.json"), Metadata());
            string pak = System.IO.Path.Combine(folder, $"000-{Id}-{Version}_P.pak");
            Run(null, "pack", "--version", "V8B", stage, pak);
            return pak;
        }
        finally { Directory.Delete(stage, true); }
    }
}

public enum Printer { Backpack, Small, Medium, Large }

/// <summary>Values kept in a file of their own, across worlds.</summary>
public sealed record Store(ModAsset Asset, string FileName);
