using System.Diagnostics;
using System.Text.Json;
using AstroCore;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.UnrealTypes;

int passed = 0, failed = 0;
void Is(string what, object? got, object? want)
{
    if (Equals(got, want)) passed++;
    else { failed++; Console.WriteLine($"FAILED {what}: got {got ?? "nothing"}, wanted {want ?? "nothing"}"); }
}
void Fails(string what, string message, Action run)
{
    try { run(); failed++; Console.WriteLine($"FAILED {what}: no error"); }
    catch (ModException e) { Is(what + " (" + e.Message + ")", e.Message.Contains(message), true); }
}
string work = Directory.CreateTempSubdirectory("astrocore-tests-").FullName;

string Unpack(Mod mod)
{
    string pak = mod.Build(work), dir = Path.Combine(work, Path.GetFileNameWithoutExtension(pak) + Guid.NewGuid().ToString("N"));
    Process.Start(Mod.Repak, ["unpack", "-q", "-o", dir, pak])!.WaitForExit();
    return dir;
}
string AssetOf(string dir, string name) => Directory.GetFiles(dir, name + ".uasset", SearchOption.AllDirectories).Single();
int number = 0;
Simulator Tick(Action<Script> body, Action<Script>? begin = null)
{
    var mod = new Mod("T" + ++number, "Test", "1.0.0", "Tester");
    mod.Component("Probe", body, begin);
    return new Simulator(AssetOf(Unpack(mod), "Probe"));
}

// ---- Language ----
{
    var sim = Tick(s =>
    {
        V n = s.State("N", T.Int), f = s.State("F", T.Float), t = s.State("Text", T.String), l = s.State("List", T.Array(T.Int)), v = s.State("Where", T.Vector);
        n.Set((n + 2) * 5 - 3); f.Set(n / 2f + 1); t.Set("a" + s.ToText(n) + "é" + f + true);
        s.For(6, i => { s.If(i == 1, () => s.Continue()); s.If(i == 4, () => s.Break()); s.Add(l, i * 10); });
        s.State("Size", T.Int).Set(s.Length(l)); s.State("Has", T.Bool).Set(s.Contains(l, 30) & !s.Contains(l, 10));
        s.State("Removed", T.Bool).Set(s.Remove(l, 20));
        v.Set(s.Vector(1, 2, 3) * 2f + s.Vector(0, 0, n)); s.State("Z", T.Float).Set(v.Get("Z")); v.Set("X", 9);
        s.State("Choice", T.Int).Set(s.Select(n > 3, 1, 2));
        V w = s.Var("w", 0); s.While(() => w < 100, () => w.Set(w + 7)); s.State("W", T.Int).Set(w);
        s.State("Nested", T.Int); s.ForEach(l, x => s.ForEach(l, y => s.If((x == 0) & (y != 0), () => s.State("Nested", T.Int).Set(s.State("Nested", T.Int) + y))));
        s.If(n > 0, () => { s.State("Before", T.Bool).Set(true); s.Return(); });
        s.State("After", T.Bool).Set(true);
    });
    sim.Run("ReceiveTick", 0.1f);
    object? S(string k) => sim.Self.Fields[k];
    Is("integers", S("N"), 7); Is("floats", S("F"), 4.5f); Is("text", S("Text"), "a7é4.5true"); Is("list size", S("Size"), 3); Is("contains", S("Has"), true); Is("remove", S("Removed"), true);
    Is("list", string.Join(",", (List<object?>)S("List")!), "0,30"); Is("vector field", S("Z"), 13f); Is("write field", ((Dictionary<string, object?>)S("Where")!)["X"], 9f);
    Is("select", S("Choice"), 1); Is("while", S("W"), 105); Is("nested loops", S("Nested"), 30); Is("before return", S("Before"), true); Is("after return", S("After"), false);
    sim.Run("ReceiveTick", 0.1f);
    Is("state is kept", S("N"), 42);
}
{
    var sim = Tick(s => s.Every("Slow", 1f, () => s.State("Runs", T.Int).Set(s.State("Runs", T.Int) + 1)), s => s.State("Began", T.Bool).Set(true));
    sim.Run("ReceiveBeginPlay"); Is("begin", sim.Self.Fields["Began"], true);
    for (int i = 0; i < 40; i++) sim.Run("ReceiveTick", 0.125f);
    Is("timer", sim.Self.Fields["Runs"], 5);
}
{
    // Changing the original list while working through it, and objects that vanish
    var a = new SimObject("PhysicalItem", "a"); var gone = new SimObject("PhysicalItem", "gone") { Destroyed = true }; var b = new SimObject("PhysicalItem", "b");
    var sim = Tick(s =>
    {
        V l = s.State("L", T.Array(T.Object("PhysicalItem")));
        s.ForEach(l, x => { s.Remove(l, x); s.State("Seen", T.String).Set(s.State("Seen", T.String) + s.ToText(x)); });
        V none = s.Var("none", T.Object("PhysicalItem"));
        s.State("Name", T.String).Set("old"); s.State("Name", T.String).Set(none.Call("GetItemName"));
    });
    sim.Self.Fields["L"] = new List<object?> { a, gone, b };
    sim.Run("ReceiveTick", 0f);
    Is("each item once", sim.Self.Fields["Seen"], "ab"); Is("call on nothing gives nothing", sim.Self.Fields["Name"], ""); Is("call on nothing is reported", sim.NullCalls.Count, 1);
}

// ---- Mistakes are found while building ----
Fails("unknown function", "Did you mean", () => Tick(s => s.Call("PhysicalItem.GetItemNam")));
Fails("unknown class", "no type", () => Tick(s => s.Call("Nonsense.Go")));
Fails("wrong number of values", "3 values given", () => Tick(s => s.Call("GameplayStatics.GetPlayerController", 1, 2, 3)));
Fails("wrong type", "needs int", () => Tick(s => s.Call("GameplayStatics.GetPlayerController", "one")));
Fails("wrong object", ".As(", () => Tick(s => s.Call("ActorComponent.GetOwner").Call("PhysicalItem.GetItemName")));
Fails("wrong enum value", "It has:", () => Tick(s => s.Enum("EPlanetIdentifier", "Pluto")));
Fails("unknown variable", "no variable", () => Tick(s => s.Player.Get("Nonsense")));
Fails("write to a result", "Only variables", () => Tick(s => s.Vector(1, 2, 3).Set(s.Vector(1, 2, 3))));
Fails("menu key", "F6", () => Tick(s => s.Pressed(s.Player, "Shift+F6")));
Fails("same variable twice", "already", () => Tick(s => { s.Var("a", 1); s.Var("a", 2); }));
Fails("break outside", "outside", () => Tick(s => s.Break()));
Fails("bad version", "1.0.0", () => new Mod("X", "X", "1.0", "X"));
Fails("file outside of the mod", "outside", () => { var m = new Mod("Out", "Out", "1.0.0", "X"); m.AddFile("Tests.cs", "../../evil.txt"); m.Build(work); });

// ---- The check mod, as players get it ----
{
    string dir = Unpack(Check.Create());
    using var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "metadata.json")));
    Is("no UE4SS", meta.RootElement.GetProperty("enable_ue4ss").GetBoolean(), false);
    Is("attached to the player", meta.RootElement.GetProperty("integrator").GetProperty("linked_actor_components").GetProperty(Mod.PlayerController)[0].GetString(), "/Game/Mods/slimeking29/AstroCoreCheck/AstroCoreCheck");
    Is("no UE4SS files", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Any(f => f.EndsWith(".lua") || f.EndsWith(".dll")), false);
    foreach (string f in Directory.GetFiles(dir, "*.uasset", SearchOption.AllDirectories))
    {
        var a = new UAsset(f, EngineVersion.VER_UE4_27);
        Is(Path.GetFileName(f) + " reads and writes the same", a.VerifyBinaryEquality(), true);
        Is(Path.GetFileName(f) + " has nothing left of the template", a.GetNameMapIndexList().Any(n => n.ToString().Contains("Thruster")), false);
        foreach (Export e in a.Exports) Is(f + " raw export", e is RawExport, false);
    }

    var mc = new SimObject("AstroPlayerController", "Me"); var pawn = new SimObject("AstroCharacter", "Astronaut"); var other = new SimObject("AstroPlayerController", "Friend");
    var db = new SimObject("AstroNotificationDatabase"); db.Fields["NotificationAstroBackpackFull"] = Simulator.EmptyStruct("AstroNotificationTagAuthoringData");
    var planet = new SimObject("AstroPlanet"); planet.Fields["Name"] = "Sylva";
    var pack = new SimObject("Actor", "Pack"); var theirs = new SimObject("Actor", "Theirs"); var missions = new SimObject("AstroMissionsManager");
    var disk = new Dictionary<string, SimObject>(); var said = new List<string>(); string key = ""; bool local = true, full = false, menu = false; SimObject? body = pawn;
    Simulator New()
    {
        var sim = new Simulator(AssetOf(dir, "AstroCoreCheck"));
        sim.On("ActorComponent.GetOwner", _ => mc); sim.On("Controller.IsLocalPlayerController", _ => local); sim.On("Controller.K2_GetPawn", _ => body);
        sim.On("PlayerController.WasInputKeyJustPressed", c => (string)((Dictionary<string, object?>)c.Args[0]!)["KeyName"]! == key); sim.On("PlayerController.IsInputKeyDown", _ => false);
        sim.On("AstroStatics.GetAstroMissionsManager", _ => menu ? null : missions);
        sim.On("AstroNotificationStatics.GetAstroNotificationDatabase", _ => db);
        sim.On("AstroNotificationStatics.EnqueueNotificationWidget", c => { said.Add((string)((Dictionary<string, object?>)c.Args[1]!)["TagText"]!); return null; });
        sim.On("PlanetStatics.GetPlanet", _ => planet); sim.On("ResearchSystem.GetCurrentResearchPointBalance", _ => 1234.6f);
        sim.On("GameplayStatics.GetAllActorsOfClass", c => { c.Args[^1] = new List<object?> { theirs, pack }; return null; });
        sim.On("Actor.GetOwner", c => c.Object == pack ? mc : other);
        sim.On("AstroMissionsManager.MissionsAreInitialized", _ => true); sim.On("AstroStatics.IsSaveRestoreInProgress", _ => false);
        sim.On("AstroStatics.GetChildrenRecursive", c => { c.Args[1] = c.Args[0] == pack ? new List<object?> { new SimObject("PhysicalItem"), new SimObject("Actor"), new SimObject("PhysicalItem") } : new List<object?>(); return null; });
        sim.On("GameplayStatics.DoesSaveGameExist", c => disk.ContainsKey((string)c.Args[0]!)); sim.On("GameplayStatics.LoadGameFromSlot", c => disk[(string)c.Args[0]!]);
        sim.On("GameplayStatics.CreateSaveGameObject", c => { var o = new SimObject("Totals"); o.Fields["Presses"] = 0; return o; });
        sim.On("GameplayStatics.SaveGameToSlot", c => { if (full) return (byte)1; var o = new SimObject("Totals"); foreach (var f in ((SimObject)c.Args[0]!).Fields) o.Fields[f.Key] = f.Value; disk[(string)c.Args[1]!] = o; return (byte)0; });
        return sim;
    }
    var g = New();
    menu = true; g.Run("ReceiveTick", 0.02f); Is("quiet before the world is there", said.Count, 0); menu = false;
    body = null; g.Run("ReceiveTick", 0.02f); Is("quiet while loading", said.Count, 0); body = pawn;
    local = false; g.Run("ReceiveTick", 0.02f); Is("quiet for others", said.Count, 0); local = true;
    for (int i = 0; i < 5; i++) g.Run("ReceiveTick", 0.02f);
    Is("greets once", string.Join("|", said), "AstroCore works without UE4SS. Press K.");
    Is("the game's own message is unchanged", ((Dictionary<string, object?>)db.Fields["NotificationAstroBackpackFull"]!)["TagText"], "");
    said.Clear(); key = "K"; g.Run("ReceiveTick", 0.02f);
    Is("K", string.Join("|", said), "Planet: Sylva, bytes: 1234|Items in the backpack: 2|K presses in all worlds: 1");
    g.Run("ReceiveTick", 0.02f); g = New(); said.Clear(); g.Run("ReceiveTick", 0.02f);
    Is("counts on after a restart", said[^1], "K presses in all worlds: 3");
    full = true; said.Clear(); g.Run("ReceiveTick", 0.02f); Is("says when saving fails", said[^1], "K presses in all worlds: 4 (could not be saved)");
    Is("no calls on nothing", string.Join(",", g.NullCalls), "");
}

// ---- Saving in a world, recipes ----
{
    var missions = new SimObject("AstroMissionsManager"); missions.Fields["CompletedCustomTags"] = new List<object?> { "Other.Count=9", "ProbeX.Count=8" };
    var sim = Tick(s => { V n = s.LoadInt("Count"); s.State("Was", T.Int).Set(n); s.Save("Count", n + 1); });
    sim.On("AstroStatics.GetAstroMissionsManager", _ => missions);
    for (int i = 0; i < 3; i++) sim.Run("ReceiveTick", 0f);
    Is("world value", sim.Self.Fields["Was"], 2); Is("others stay", string.Join(",", (List<object?>)missions.Fields["CompletedCustomTags"]!), "Other.Count=9,ProbeX.Count=8,Probe.Count=3");
    var m = new Mod("R", "R", "1.0.0", "Me"); m.AddRecipe(Printer.Large, "/Game/A"); m.AddRecipe(Printer.Large, "/Game/A"); m.AddRecipe(Printer.Backpack, "/Game/B");
    var o = JsonDocument.Parse(m.Metadata()).RootElement.GetProperty("integrator").GetProperty("item_list_entries");
    Is("recipe", o.GetProperty("/Game/Components_Large/Printer_Breadboards_T3").GetProperty("PrinterComponent.Blueprints").GetArrayLength(), 1);
}

// ---- Every helper ----
{
    var me = new SimObject("AstroPlayerController"); var pawn = new SimObject("AstroCharacter"); var battery = new SimObject("PhysicalItem", "Battery"); var power = new SimObject("PowerComponent"); power.Fields["NetPowerOutput"] = 1f;
    var spawned = new List<object?>(); float bytes = 0; var made = new SimObject("PhysicalItem", "Made");
    var sim = Tick(s =>
    {
        V player = s.Player, character = s.Character(player);
        s.State("Host", T.Bool).Set(s.IsHost);
        s.State("Shift", T.Bool).Set(s.Pressed(player, "Shift+K")); s.State("Plain", T.Bool).Set(s.Pressed(player, "K"));
        s.State("Planet", T.String).Set(s.ToText(s.PlanetOf(character))); s.State("Arid", T.Bool).Set(s.PlanetOf(character) == s.Enum("EPlanetIdentifier", "Arid"));
        V near = s.Nearest(s.Class("PhysicalItem"), character.Call("Actor.K2_GetActorLocation"), 500);
        s.State("Near", T.String).Set(s.ToText(near)); s.State("Far", T.String).Set(s.ToText(s.Nearest(s.Class("PhysicalItem"), s.Vector(9000, 0, 0), 500)));
        s.PowerOf(near).Set("NetPowerOutput", 12); s.State("Power", T.Float).Set(s.PowerOf(near).Get("NetPowerOutput"));
        s.GiveBytes(50, true); s.State("Unlocked", T.Bool).Set(s.IsUnlocked(player, s.ItemType(near)));
        s.State("Spawned", T.String).Set(s.ToText(s.Spawn(s.Class("/Game/Components_Small/Tether_BP", "PhysicalItem"), s.InFrontOf(character, 300, 100), character)));
        s.State("Attached", T.Int).Set(s.Length(s.ItemsOn(near)));
        s.State("Free", T.Bool).Set(s.Call("PowerStatics.GetFreePower"));
    });
    sim.On("ActorComponent.GetOwner", _ => me); sim.On("Controller.K2_GetPawn", _ => pawn); sim.On("Actor.HasAuthority", _ => true);
    sim.On("PlayerController.WasInputKeyJustPressed", _ => true); sim.On("PlayerController.IsInputKeyDown", c => (string)((Dictionary<string, object?>)c.Args[0]!)["KeyName"]! == "RightShift");
    sim.On("PlanetStatics.GetPlanetIdentifier", _ => (byte)5); sim.On("GameplayStatics.GetAllActorsOfClass", c => { c.Args[^1] = new List<object?> { battery }; return null; });
    sim.On("Actor.K2_GetActorLocation", c => c.Object == battery ? Simulator.Vector(100, 0, 0) : Simulator.Vector(0, 0, 0)); sim.On("Actor.GetActorForwardVector", _ => Simulator.Vector(1, 0, 0)); sim.On("Actor.GetActorUpVector", _ => Simulator.Vector(0, 0, 1));
    sim.On("PowerComponent.ActorPowerComponent", _ => power); sim.On("ResearchSystem.AuthorityGrantResearchPoints", c => { bytes += c.Args.OfType<int>().Single(); return true; });
    sim.On("ResearchSystem.IsItemTypeUnlocked", _ => true); sim.On("PhysicalItem.GetFunctionalItemTypeClass", _ => new SimObject("Class", "ItemType"));
    sim.On("GameplayStatics.BeginDeferredActorSpawnFromClass", c => { spawned.Add(((Dictionary<string, object?>)c.Args[2]!)["Translation"]); return made; }); sim.On("GameplayStatics.FinishSpawningActor", c => c.Args[0]);
    sim.On("AstroStatics.GetChildrenRecursive", c => { c.Args[1] = new List<object?> { made }; return null; }); sim.On("PowerStatics.GetFreePower", _ => true);
    sim.Run("ReceiveTick", 0f);
    foreach (var (k, want) in new (string, object)[] { ("Host", true), ("Shift", true), ("Plain", false), ("Planet", "5"), ("Arid", true), ("Near", "Battery"), ("Far", "None"), ("Power", 12f), ("Unlocked", true), ("Spawned", "Made"), ("Attached", 1), ("Free", true) }) Is(k, sim.Self.Fields[k], want);
    Is("bytes given", bytes, 50f); var at = (Dictionary<string, object?>)spawned[0]!; Is("spawn place", $"{at["X"]},{at["Y"]},{at["Z"]}", "300,0,100"); Is("helpers never call nothing", string.Join(",", sim.NullCalls), "");
}

Directory.Delete(work, true);
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
