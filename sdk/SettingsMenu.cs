using System.Text.RegularExpressions;

namespace AstroCore;

/// <summary>One line of the settings menu. Every value is a whole number: 0 or 1 for a switch, the position for a choice.</summary>
public sealed class Setting
{
    internal enum Kinds { Switch, Number, Choice }
    public string Key { get; }
    internal string Label { get; }
    internal Kinds Kind { get; }
    internal int Default { get; }
    internal int Min { get; }
    internal int Max { get; }
    internal int Step { get; }
    internal string Extra { get; } // the unit, or the choices

    Setting(string key, string label, Kinds kind, int start, int min, int max, int step, string extra)
    {
        if (!Regex.IsMatch(key, "^[A-Za-z][A-Za-z0-9]*$")) throw new ModException($"'{key}' is not a valid name for a setting.");
        if ((label + extra).Contains('|')) throw new ModException($"The setting {key} must not have a | in its texts.");
        if (min >= max || step < 1 || start < min || start > max || Math.Abs((long)min) > 100000 || max > 100000) throw new ModException($"The numbers of the setting {key} do not fit.");
        Key = key; Label = label; Kind = kind; Default = start; Min = min; Max = max; Step = step; Extra = extra;
    }

    public static Setting Switch(string key, string label, bool start) => new(key, label, Kinds.Switch, start ? 1 : 0, 0, 1, 1, "");
    public static Setting Number(string key, string label, int start, int min, int max, int step = 1, string unit = "") => new(key, label, Kinds.Number, start, min, max, step, unit);
    public static Setting Choice(string key, string label, int start, params string[] choices)
    {
        if (choices.Any(c => c.Contains(';') || c == "")) throw new ModException($"The choices of {key} must not be empty or have a ; in them.");
        return new(key, label, Kinds.Choice, start, 0, choices.Length - 1, 1, string.Join(";", choices));
    }
}

/// <summary>The settings of a mod. Made by Mod.Settings, read with s.Setting and s.IsOn.</summary>
public sealed class Settings
{
    internal ModAsset Part { get; }
    internal IReadOnlyList<Setting> All { get; }
    internal Settings(ModAsset part, IReadOnlyList<Setting> all) { Part = part; All = all; }
    internal Setting this[string key] => All.FirstOrDefault(x => x.Key == key) ?? throw new ModException($"There is no setting '{key}'.");
}

/// <summary>
/// One settings menu for all mods, opened with the \ key. Every mod brings its own AstroCore, and none knows the others. So they meet at the
/// tags of the player: each mod writes its settings there, and the first one shows the window for all of them. A click there leaves a note
/// for the mod it belongs to, which takes over the new value and saves it. The texts below must stay the same in every version of AstroCore.
/// </summary>
public static class SettingsMenu
{
    public const string Key = "Backslash";
    // Entry|mod|name|key|kind|min|max|step|label|extra    Value|mod|key|value    Wish|mod|key|value    Host|mod
    internal const string Entry = "ACMenu1Entry|", Value = "ACMenu1Value|", Wish = "ACMenu1Wish|", Host = "ACMenu1Host|";
    const int Kept = 1000000; // added to a saved value, so that 0 means "never changed"

    /// <summary>Adds settings to a mod. Call it once, before the components that read them.</summary>
    public static Settings Settings(this Mod mod, params Setting[] all)
    {
        if (all.Length == 0) throw new ModException("There are no settings.");
        if (all.GroupBy(x => x.Key).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ModException($"There are two settings '{twice.Key}'.");
        if (mod.Name.Contains('|')) throw new ModException("The name of a mod with settings must not have a | in it.");
        // A saved file only has the short name of its class, so this name must not be the same in two mods: the game would load the wrong one
        Store store = mod.Store(mod.Id + "MenuSettings", all.Select(x => (x.Key, T.Int)).ToArray());
        ModAsset window = mod.Add("MenuWindow", "UserWidget", [], 0);
        window.WriteKeys((s, key) =>
        {
            V mine = s.Own("Mine", T.Bool);
            mine.Set(s.Call("KismetInputLibrary.EqualEqual_KeyKey", key, s.Key("Escape")) | s.Call("KismetInputLibrary.EqualEqual_KeyKey", key, s.Key(Key)));
            s.If(mine, () => s.State("PressedClose", T.Bool).Set(true));
            return mine;
        });
        // The mod loader puts the parts of all mods on the same player, so every mod needs a name of its own here
        ModAsset part = mod.Component(mod.Id + "Menu", s =>
        {
            V player = s.Player;
            s.If(player.IsValid & s.IsMe(player), () => Tick(s, player, mod, store, window, all));
        });
        return new Settings(part, all);
    }

    /// <summary>The value a setting has now.</summary>
    public static V Setting(this Script s, Settings settings, V player, string key)
    {
        Setting setting = settings[key];
        V part = s.State("MenuPartOfMine", T.Object("ActorComponent")), value = s.Own("Setting" + key, T.Int);
        value.Set(setting.Default);
        s.If(!part.IsValid & player.IsValid, () => part.Set(player.Call("Actor.GetComponentByClass", s.Class(settings.Part.Path, "ActorComponent"))));
        s.If(part.IsValid, () => s.If(s.BlueprintField(part, settings.Part.Path, "MenuReady", T.Bool), () => value.Set(s.BlueprintField(part, settings.Part.Path, "Now" + key, T.Int))));
        return value;
    }
    /// <summary>Is a switch on?</summary>
    public static V IsOn(this Script s, Settings settings, V player, string key) => s.Setting(settings, player, key) != 0;

    static V Tag(Script s, V text) => s.Call("KismetStringLibrary.Conv_StringToName", text);
    static V Starts(Script s, V text, string with) => s.Call("KismetStringLibrary.StartsWith", text, with, "CaseSensitive");
    internal static V Parts(Script s, string name, V text) => s.Own(name, s.Call("KismetStringLibrary.ParseIntoArray", text, "|", false));
    internal static V Whole(Script s, V text) => s.Call("KismetStringLibrary.Conv_StringToInt", text);
    /// <summary>Every tag that starts like this, as text.</summary>
    internal static void Each(Script s, V tags, string start, Action<V> body) => s.ForEach(tags, tag =>
    {
        V text = s.Own("TagText", s.Call("KismetStringLibrary.Conv_NameToString", tag));
        s.If(Starts(s, text, start), () => body(text));
    });

    static void Tick(Script s, V player, Mod mod, Store store, ModAsset asset, Setting[] all)
    {
        V ready = s.State("MenuReady", T.Bool), host = s.State("MenuHost", T.Bool), seen = s.State("TagsSeen", T.Int), tags = s.ListOf(player, "Tags");
        V Now(Setting x) => s.State("Now" + x.Key, T.Int);
        void Tell(Setting x) => s.Add(tags, Tag(s, (V)$"{Value}{mod.Id}|{x.Key}|" + Now(x)));

        s.If(!ready, () =>
        {
            OpenStore file = s.Open(store);
            foreach (Setting x in all)
            {
                V kept = s.Own("Kept", file.Get(x.Key));
                Now(x).Set(x.Default);
                s.If(kept != 0, () => Now(x).Set(s.Call("KismetMathLibrary.Clamp", kept - Kept, x.Min, x.Max)));
                s.Add(tags, Tag(s, $"{Entry}{mod.Id}|{mod.Name}|{x.Key}|{(int)x.Kind}|{x.Min}|{x.Max}|{x.Step}|{x.Label}|{x.Extra}"));
                Tell(x);
            }
            V taken = s.Own("Taken", false);
            Each(s, tags, Host, _ => taken.Set(true));
            s.If(!taken, () => { host.Set(true); s.Add(tags, Tag(s, Host + mod.Id)); });
            ready.Set(true);
        });

        // Is there a note for this mod? The list is only read when it has changed, and now and then to be sure.
        s.Every("Notes", 0.1f, () =>
        {
            V look = s.Own("LookAtNotes", s.Length(tags) != seen);
            s.Every2("NotesAgain", 20, () => look.Set(true));
            s.If(look, () =>
            {
                V note = s.Own("Note", T.String), any = s.Own("AnyNote", T.Bool);
                note.Set("");
                Each(s, tags, $"{Wish}{mod.Id}|", text => note.Set(text));
                any.Set(note != "");
                s.If(any, () =>
                {
                    s.Remove(tags, Tag(s, note));
                    V part = Parts(s, "NoteParts", note);
                    OpenStore file = s.Open(store);
                    foreach (Setting x in all)
                        s.If(s.At(part, 2) == x.Key, () =>
                        {
                            s.Remove(tags, Tag(s, (V)$"{Value}{mod.Id}|{x.Key}|" + Now(x)));
                            Now(x).Set(s.Call("KismetMathLibrary.Clamp", Whole(s, s.At(part, 3)), x.Min, x.Max));
                            Tell(x);
                            file.Set(x.Key, Now(x) + Kept);
                            s.Own("Saved", file.Save());
                        });
                });
                seen.Set(s.Length(tags));
                s.If(any, () => seen.Set(-1)); // there can be more
            });
        });

        s.If(host, () =>
        {
            var window = new SettingsWindow(s, asset, player, tags);
            window.Tick();
            s.If(!window.IsOpen, () => s.If(s.Pressed(player, Key), window.Open));
        });
    }

    // Like Every, but it counts the calls. An Every inside of an Every would only see a few of the frames.
    static void Every2(this Script s, string name, int calls, Action body)
    {
        V left = s.State("Calls" + name, T.Int);
        left.Set(left - 1);
        s.If(left <= 0, () => { left.Set(calls); body(); });
    }
}

sealed class SettingsWindow(Script s, ModAsset file, V player, V tags) : WindowParts(s, "Menu")
{
    private protected override V Window => Object("Window", "UserWidget");
    V Rows => Object("Rows", "ScrollBox");
    V Cross => Object("Cross", "Button");
    V Ready => s.State(id + "FocusReady", T.Bool);
    V Lost => s.State(id + "Lost", T.Float);
    V Held => s.State(id + "Held", T.Int); // which button is down: the row times 2, plus 1 for the right one, or -1
    V HeldFor => s.State(id + "HeldFor", T.Float);
    public V IsOpen => s.State(id + "Open", T.Bool);
    V List(string name, T of) => s.State(id + "Row" + name, T.Array(of));
    V Texts(string name) => List(name, T.String);
    V Numbers(string name) => List(name, T.Int);
    V Less => List("Less", T.Object("Button"));
    V More => List("More", T.Object("Button"));
    V Shows => List("Shows", T.Object("TextBlock"));
    V CloseKey => s.BlueprintField(Window, file.Path, "PressedClose", T.Bool);
    void ReleaseKey() => s.SetBlueprintField(Window, file.Path, "PressedClose", T.Bool, false);

    void Build()
    {
        Window.Set(s.Call("WidgetBlueprintLibrary.Create", s.Class(file.Path, "UserWidget"), player));
        s.If(Window.IsValid, () =>
        {
            Cross.Set(New("Button"));
            Cross.Call("ContentWidget.SetContent", Text("  X  ", 16, Colour(0.02f, 0.04f, 0.06f)));
            V top = New("HorizontalBox"), wide = Fresh("SlateChildSize");
            Fill(wide);
            top.Call("PanelWidget.AddChild", Text("Mod settings", 20, Colour(0.45f, 0.9f, 1))).As("HorizontalBoxSlot").Call("HorizontalBoxSlot.SetSize", wide);
            top.Call("PanelWidget.AddChild", Cross);
            Rows.Set(New("ScrollBox"));
            V all = New("VerticalBox"), tall = Fresh("SlateChildSize");
            Fill(tall);
            all.Call("PanelWidget.AddChild", top);
            V middle = all.Call("PanelWidget.AddChild", Rows).As("VerticalBoxSlot");
            middle.Call("VerticalBoxSlot.SetSize", tall);
            middle.Call("VerticalBoxSlot.SetPadding", Space(0, 12, 0, 4));
            all.Call("PanelWidget.AddChild", Text("Changes are saved right away. \\, Escape or X closes the menu.", 14, Colour(0.5f, 0.55f, 0.6f)));
            Window.Get("WidgetTree").Set("RootWidget", Box(Colour(0.15f, 0.6f, 0.75f), Space(3, 3, 3, 3), Box(Colour(0.01f, 0.025f, 0.04f, 0.95f), Space(20, 14, 20, 16), all)));
        });
    }

    // Everything the mods have written down, again each time the menu opens
    void FillRows()
    {
        foreach (V list in new[] { Less, More, Shows, Texts("Mod"), Texts("Key"), Texts("Extra"), Numbers("Kind"), Numbers("Min"), Numbers("Max"), Numbers("Step"), Numbers("Now") }) s.Clear(list);
        Rows.Call("PanelWidget.ClearChildren");
        V last = s.Own("LastMod", T.String);
        last.Set("");
        SettingsMenu.Each(s, tags, SettingsMenu.Entry, text =>
        {
            V p = SettingsMenu.Parts(s, "EntryParts", text), mod = s.Own("EntryMod", s.At(p, 1)), key = s.Own("EntryKey", s.At(p, 3));
            s.If(last != mod, () =>
            {
                last.Set(mod);
                Rows.Call("PanelWidget.AddChild", Text(s.At(p, 2), 18, Colour(1, 0.75f, 0.3f))).As("ScrollBoxSlot").Call("ScrollBoxSlot.SetPadding", Space(0, 10, 0, 4));
            });
            s.Add(Texts("Mod"), mod); s.Add(Texts("Key"), key); s.Add(Texts("Extra"), s.At(p, 9));
            foreach (var (name, at) in new[] { ("Kind", 4), ("Min", 5), ("Max", 6), ("Step", 7) }) s.Add(Numbers(name), SettingsMenu.Whole(s, s.At(p, at)));
            s.Add(Numbers("Now"), 0);

            V row = New("HorizontalBox"), wide = Fresh("SlateChildSize");
            Fill(wide);
            row.Call("PanelWidget.AddChild", Text(s.At(p, 8), 16, Colour(0.85f, 0.9f, 0.95f))).As("HorizontalBoxSlot").Call("HorizontalBoxSlot.SetSize", wide);
            V shows = s.Own("NewShows", Text(" ", 16, Colour(0.45f, 0.9f, 1))), space = New("SizeBox");
            shows.Call("TextLayoutWidget.SetJustification", "Center");
            space.Call("SizeBox.SetWidthOverride", 190f);
            space.Call("ContentWidget.SetContent", shows);
            V Side(string name, string label)
            {
                V b = s.Own(name, New("Button"));
                b.Call("ContentWidget.SetContent", Text(label, 16, Colour(0.02f, 0.04f, 0.06f)));
                return b;
            }
            V less = Side("NewLess", "  <  "), more = Side("NewMore", "  >  ");
            row.Call("PanelWidget.AddChild", less); row.Call("PanelWidget.AddChild", space); row.Call("PanelWidget.AddChild", more);
            s.Add(Less, less); s.Add(More, more); s.Add(Shows, shows);
            Rows.Call("PanelWidget.AddChild", row).As("ScrollBoxSlot").Call("ScrollBoxSlot.SetPadding", Space(12, 0, 14, 8));
        });
        SettingsMenu.Each(s, tags, SettingsMenu.Value, text =>
        {
            V p = SettingsMenu.Parts(s, "ValueParts", text);
            s.For(s.Length(Shows), i => s.If((s.At(Texts("Mod"), i) == s.At(p, 1)) & (s.At(Texts("Key"), i) == s.At(p, 2)), () => s.SetAt(Numbers("Now"), i, SettingsMenu.Whole(s, s.At(p, 3)))));
        });
        s.For(s.Length(Shows), Show);
    }

    void Show(V i)
    {
        V kind = s.Own("ShowKind", s.At(Numbers("Kind"), i)), now = s.Own("ShowNow", s.At(Numbers("Now"), i)), extra = s.Own("ShowExtra", s.At(Texts("Extra"), i)), says = s.Own("ShowText", T.String);
        s.If(kind == (int)Setting.Kinds.Switch, () => says.Set(s.Select(now != 0, "On", "Off")));
        s.If(kind == (int)Setting.Kinds.Number, () => says.Set((V)"" + now + s.Select(extra == "", "", (V)" " + extra)));
        s.If(kind == (int)Setting.Kinds.Choice, () =>
        {
            V choices = s.Own("ShowChoices", s.Call("KismetStringLibrary.ParseIntoArray", extra, ";", false));
            says.Set("?");
            s.If((now >= 0) & (now < s.Length(choices)), () => says.Set(s.At(choices, now)));
        });
        s.At(Shows, i).Call("TextBlock.SetText", says);
    }

    public void Open()
    {
        s.If(!Window.IsValid, Build);
        s.If(Window.IsValid, () =>
        {
            FillRows();
            V anchors = Fresh("Anchors"), half = s.Own($"{id}_{++number}", s.Call("KismetMathLibrary.MakeVector2D", 0.5f, 0.5f));
            anchors.Set("Minimum", half); anchors.Set("Maximum", half);
            Window.Call("UserWidget.AddToViewport", 600);
            Window.Call("UserWidget.SetDesiredSizeInViewport", s.Call("KismetMathLibrary.MakeVector2D", 900f, 640f));
            Window.Call("UserWidget.SetAnchorsInViewport", anchors); // after the size: setting the size puts the anchors back into the corner
            Window.Call("UserWidget.SetAlignmentInViewport", half);
            ReleaseKey();
            Ready.Set(false); Lost.Set(0f); Held.Set(-1); IsOpen.Set(true);
        });
    }

    void Close()
    {
        IsOpen.Set(false);
        Window.Call("Widget.RemoveFromParent");
        player.Set("bShowMouseCursor", false);
        s.Call("WidgetBlueprintLibrary.SetInputMode_GameOnly", player);
    }

    void Focus()
    {
        s.Call("WidgetBlueprintLibrary.SetInputMode_UIOnlyEx", player, Cross, s.Enum("EMouseLockMode", "DoNotLock"));
        Cross.Call("Widget.SetKeyboardFocus");
        Lost.Set(0f);
    }

    void Change(V i, V up)
    {
        V kind = s.Own("ChangeKind", s.At(Numbers("Kind"), i)), was = s.Own("ChangeWas", s.At(Numbers("Now"), i)), now = s.Own("ChangeNow", T.Int);
        V min = s.Own("ChangeMin", s.At(Numbers("Min"), i)), max = s.Own("ChangeMax", s.At(Numbers("Max"), i)), step = s.Own("ChangeStep", s.At(Numbers("Step"), i));
        now.Set(was + s.Select(up, step, 0 - step));
        s.If(kind == (int)Setting.Kinds.Number, () => now.Set(s.Call("KismetMathLibrary.Clamp", now, min, max)), () => // the others start again at the other end
        {
            s.If(now > max, () => now.Set(min));
            s.If(now < min, () => now.Set(max));
        });
        s.If(now != was, () =>
        {
            s.SetAt(Numbers("Now"), i, now);
            Show(i);
            // Two notes about the same setting: the newer one counts
            V start = s.Own("WishStart", (V)SettingsMenu.Wish + s.At(Texts("Mod"), i) + "|" + s.At(Texts("Key"), i) + "|");
            s.Remove(tags, s.Call("KismetStringLibrary.Conv_StringToName", start + was));
            s.Add(tags, s.Call("KismetStringLibrary.Conv_StringToName", start + now));
        });
    }

    public void Tick() => s.If(IsOpen, () => s.If(!Ready, () =>
    {
        // It takes the keyboard when the key that opened it is up again, or that key would close it at once
        s.If(!player.Call("PlayerController.IsInputKeyDown", SettingsMenu.Key), () => { Ready.Set(true); player.Set("bShowMouseCursor", true); ReleaseKey(); Focus(); });
    }, () =>
    {
        V down = s.Own("ButtonDown", T.Int), close = s.Own("CloseMenu", T.Bool);
        down.Set(-1);
        s.For(s.Length(Shows), i =>
        {
            s.If(s.At(Less, i).Call("Button.IsPressed"), () => down.Set(i * 2));
            s.If(s.At(More, i).Call("Button.IsPressed"), () => down.Set(i * 2 + 1));
        });
        s.If(down != Held, () =>
        {
            Held.Set(down);
            HeldFor.Set(0f);
            s.If(down >= 0, () => Change(s.Own("DownRow", down / 2), s.Call("KismetMathLibrary.Percent_IntInt", down, 2) == 1));
        }, () => s.If(down >= 0, () =>
        {
            // Held down: a number goes on counting
            HeldFor.Set(HeldFor + s.Parameter("DeltaSeconds"));
            s.If(HeldFor > 0.5f, () =>
            {
                HeldFor.Set(0.42f);
                V row = s.Own("HeldRow", down / 2);
                s.If(s.At(Numbers("Kind"), row) == (int)Setting.Kinds.Number, () => Change(row, s.Call("KismetMathLibrary.Percent_IntInt", down, 2) == 1));
            });
        }));
        close.Set(Cross.Call("Button.IsPressed") | CloseKey);
        // A click next to the buttons takes the keyboard away from the window
        s.If(Cross.Call("Widget.HasKeyboardFocus") | Window.Call("Widget.HasFocusedDescendants"), () => Lost.Set(0f), () =>
        {
            Lost.Set(Lost + s.Parameter("DeltaSeconds"));
            s.If(Lost > 0.25f, Focus);
        });
        s.If(close, Close);
    }));
}
