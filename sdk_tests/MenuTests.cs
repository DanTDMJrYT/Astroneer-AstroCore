using AstroCore;

/// <summary>Several mods with their own menu parts at one player, and an imitation of the game's windows.</summary>
public sealed class MenuWorld
{
    public readonly SimObject Player = new("AstroPlayerController");
    public readonly Dictionary<string, SimObject> Files = new();
    public readonly List<string> Saves = new();
    public readonly List<Simulator> Sims = new();
    public string Key = "", Held = "", Click = ""; // Click: "label <" or "label >", or "X"
    public bool Open, Focus, Me = true, Children = true; public int Opened, Focused, Closed;
    public readonly List<(string Label, SimObject Less, SimObject More, SimObject Shows)> Rows = new();
    public readonly List<string> Seen = new();
    public List<object?> Tags => (List<object?>)Player.Fields["Tags"]!;
    readonly Dictionary<Simulator, SimObject> windows = new(); readonly HashSet<string> names = new();

    public MenuWorld() { Player.Fields["Tags"] = new List<object?> { "SomethingElse" }; Player.Fields["bShowMouseCursor"] = false; }

    static SimObject Part(string cls) { var o = new SimObject(cls); o.Fields["RootWidget"] = null; o.Fields["Text"] = ""; o.Fields["Kids"] = new List<SimObject>(); return o; }
    static List<SimObject> Kids(SimObject o) => (List<SimObject>)o.Fields["Kids"]!;
    static string TextOf(SimObject o) => Kids(o) is [var only] ? TextOf(only) : (string)o.Fields["Text"]!;

    public Simulator Add(string file)
    {
        var sim = new Simulator(file); Sims.Add(sim);
        // As in the game: a saved file only has the short name of its class. If several mods have one with that name, the game takes the first.
        string mine = Path.GetFileNameWithoutExtension(Directory.GetFiles(Path.GetDirectoryName(file)!, "*MenuSettings.uasset").Single()); bool first = names.Add(mine);
        SimObject window = new("UserWidget"); window.Fields["WidgetTree"] = Part("WidgetTree"); window.Fields["PressedClose"] = false; windows[sim] = window;
        sim.On("ActorComponent.GetOwner", _ => Player); sim.On("Controller.IsLocalPlayerController", _ => Me);
        sim.On("PlayerController.WasInputKeyJustPressed", c => Name(c.Args[0]) == Key && !Focus); sim.On("PlayerController.IsInputKeyDown", c => Name(c.Args[0]) == Held);
        sim.On("KismetStringLibrary.ParseIntoArray", c => ((string)c.Args[0]!).Split((string)c.Args[1]!).Cast<object?>().ToList());
        sim.On("KismetMathLibrary.Clamp", c => Math.Clamp((int)c.Args[0]!, (int)c.Args[1]!, (int)c.Args[2]!)); sim.On("KismetMathLibrary.Percent_IntInt", c => (int)c.Args[0]! % (int)c.Args[1]!);
        sim.On("KismetStringLibrary.Conv_StringToName", c => c.Args[0]); sim.On("KismetStringLibrary.Conv_NameToString", c => c.Args[0]);
        sim.On("GameplayStatics.DoesSaveGameExist", c => Files.ContainsKey((string)c.Args[0]!)); sim.On("GameplayStatics.LoadGameFromSlot", c => first ? Files[(string)c.Args[0]!] : null);
        sim.On("GameplayStatics.CreateSaveGameObject", c => new SimObject(((SimObject)c.Args[0]!).Name.Replace("_C", ""), ((SimObject)c.Args[0]!).Name) { Fields = { ["Speed"] = 0, ["Loud"] = 0, ["Way"] = 0, ["Other"] = 0 } });
        sim.On("GameplayStatics.SaveGameToSlot", c => { Files[(string)c.Args[1]!] = (SimObject)c.Args[0]!; Saves.Add((string)c.Args[1]!); return (byte)0; });
        sim.On("WidgetBlueprintLibrary.Create", _ => window); sim.On("GameplayStatics.SpawnObject", c => Part(((SimObject)c.Args[0]!).Name));
        sim.On("PanelWidget.AddChild", c =>
        {
            var child = (SimObject)c.Args[0]!; Kids(c.Object!).Add(child);
            if (c.Object!.Class == "ScrollBox")
            {
                if (child.Class == "TextBlock") Seen.Add("[" + TextOf(child) + "]");
                else { var k = Kids(child); Rows.Add((TextOf(k[0]), k[1], k[3], Kids(k[2])[0])); Seen.Add(TextOf(k[0])); }
            }
            return new SimObject(c.Object.Class + "Slot");
        });
        sim.On("PanelWidget.ClearChildren", c => { Kids(c.Object!).Clear(); Rows.Clear(); Seen.Clear(); return null; });
        sim.On("ContentWidget.SetContent", c => { Kids(c.Object!).Add((SimObject)c.Args[0]!); return new SimObject("PanelSlot"); });
        foreach (string f in new[] { "Border.SetBrushColor", "Border.SetPadding", "TextBlock.SetFont", "TextBlock.SetColorAndOpacity", "HorizontalBoxSlot.SetSize", "VerticalBoxSlot.SetSize", "VerticalBoxSlot.SetPadding", "ScrollBoxSlot.SetPadding",
            "SizeBox.SetWidthOverride", "TextLayoutWidget.SetJustification", "UserWidget.SetDesiredSizeInViewport", "UserWidget.SetAnchorsInViewport", "UserWidget.SetAlignmentInViewport" }) sim.On(f, _ => null);
        sim.On("KismetMathLibrary.MakeColor", _ => Simulator.EmptyStruct("LinearColor")); sim.On("KismetMathLibrary.MakeVector2D", _ => Simulator.EmptyStruct("Vector2D"));
        sim.On("TextBlock.SetText", c => { c.Object!.Fields["Text"] = c.Args[0]; return null; });
        sim.On("UserWidget.AddToViewport", _ => { Open = true; Opened++; return null; }); sim.On("Widget.RemoveFromParent", _ => { Open = Focus = false; Closed++; return null; });
        sim.On("WidgetBlueprintLibrary.SetInputMode_UIOnlyEx", _ => null); sim.On("WidgetBlueprintLibrary.SetInputMode_GameOnly", _ => null);
        sim.On("Widget.SetKeyboardFocus", _ => { Focus = true; Focused++; return null; }); sim.On("Widget.HasKeyboardFocus", _ => Focus); sim.On("Widget.HasFocusedDescendants", _ => false);
        sim.On("Button.IsPressed", c => Click != "" && (Click == "X" ? TextOf(c.Object!).Trim() == "X" : Rows.Any(r => (Click == r.Label + " <" && r.Less == c.Object) || (Click == r.Label + " >" && r.More == c.Object))));
        return sim;
    }
    static string Name(object? key) => (string)((Dictionary<string, object?>)key!)["KeyName"]!;

    public void Step(float dt = 0.05f) { foreach (var s in Sims) s.Run("ReceiveTick", dt); }
    public void Run(float seconds) { for (float t = 0; t < seconds; t += 0.05f) Step(); }
    public void Press(string key) { Key = Held = key; Step(); Key = ""; Step(); Held = ""; Step(); }
    public void CloseBy() { windows[Sims[0]].Fields["PressedClose"] = true; Step(); }
    public void Hit(string what) { Click = what; Step(); Step(); Click = ""; Step(); Run(0.3f); }
    public string Shows(string label) => (string)Rows.Single(r => r.Label == label).Shows.Fields["Text"]!;
}
