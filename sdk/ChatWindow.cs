namespace AstroCore;

/// <summary>A window with text and an input line, made from the game's basic UI parts while the game runs. Create it with Mod.ChatWindow.</summary>
public sealed record ChatWindowFile(ModAsset Asset);

public static class ChatWindowExtension
{
    /// <summary>Adds a chat window to a mod. Use it in a script that ticks every frame with s.Window(...).</summary>
    public static ChatWindowFile ChatWindow(this Mod mod, string name) 
    {
        ModAsset window = mod.Add(name, "UserWidget", [], 0);
        // While the window has the keyboard, the game does not see any keys. So the window itself looks for these two.
        window.WriteKeys((s, key) =>
        {
            V enter = s.State("PressedEnter", T.Bool), escape = s.State("PressedEscape", T.Bool), mine = s.Var("Mine", T.Bool);
            V Is(string k) => s.Call("KismetInputLibrary.EqualEqual_KeyKey", key, s.Key(k));
            mine.Set(false);
            s.If(Is("Enter"), () => { enter.Set(true); mine.Set(true); });
            s.If(Is("Escape"), () => { escape.Set(true); mine.Set(true); });
            return mine;
        });
        return new(window);
    }

    /// <summary>Reads a file of values again, also when another program has written it. "Exists" is false if there is none.</summary>
    public static OpenStore Reread(this Script s, Store store)
    {
        V file = s.State("Reread" + store.Asset.Name, T.Object("SaveGame"));
        file.Set(V.Null);
        s.If(s.Call("GameplayStatics.DoesSaveGameExist", store.FileName, "Configuration", 0), () =>
            file.Set(s.CastTo(s.Call("GameplayStatics.LoadGameFromSlot", store.FileName, "Configuration", 0), store.Asset.Path, "SaveGame")));
        return new OpenStore(s, store, file);
    }

    public static ChatWindow Window(this Script s, ChatWindowFile file, V player) => new(s, file, player);
}

/// <summary>
/// It opens in the middle of the screen. The player types a line and presses Enter. The X button closes the window, and so does Escape.
/// While it is open the keys of the game do nothing.
/// </summary>
public sealed class ChatWindow
{
    const string Font = "/Game/UI/fonts/NDAstroneer-Regular_Font";
    const int MostLines = 80;
    readonly Script s; readonly ChatWindowFile file; readonly V player; readonly string id;
    int number;

    internal ChatWindow(Script s, ChatWindowFile file, V player) { this.s = s; this.file = file; this.player = player; id = file.Asset.Name; }

    V Object(string name, string cls) => s.State(id + name, T.Object(cls));
    V Window => Object("Window", "UserWidget");
    V Lines => Object("Lines", "ScrollBox");
    V Input => Object("Input", "MultiLineEditableTextBox");
    V Cross => Object("Cross", "Button");
    V Title => Object("Title", "TextBlock");
    V Status => Object("Status", "TextBlock");
    V Ready => s.State(id + "Ready", T.Bool);
    readonly List<(string Label, string Says)> quick = new();
    V Pressed(string key) => s.BlueprintField(Window, file.Asset.Path, "Pressed" + key, T.Bool);
    void Release(string key) => s.SetBlueprintField(Window, file.Asset.Path, "Pressed" + key, T.Bool, false);
    V Lost => s.State(id + "Lost", T.Float);
    V Fresh(string cls) => s.Var($"{id}_{++number}", T.Struct(cls));

    public V IsOpen => s.State(id + "Open", T.Bool);

    V Colour(float r, float g, float b, float a = 1) => s.Call("KismetMathLibrary.MakeColor", r, g, b, a);
    V Space(float left, float top, float right, float bottom)
    {
        V m = Fresh("Margin");
        m.Set("Left", left); m.Set("Top", top); m.Set("Right", right); m.Set("Bottom", bottom);
        return m;
    }
    V Letters(int size)
    {
        V f = Fresh("SlateFontInfo");
        f.Set("FontObject", s.Asset(Font, "Font")); f.Set("Size", size);
        return f;
    }
    V New(string cls) => s.Call("GameplayStatics.SpawnObject", s.Class(cls, "Object"), Window.Get("WidgetTree")).As(cls);
    V Text(V text, int size, V colour)
    {
        V t = New("TextBlock"), paint = Fresh("SlateColor");
        paint.Set("SpecifiedColor", colour); paint.Set("ColorUseRule", s.Enum("ESlateColorStylingMode", "UseColor_Specified"));
        t.Call("TextBlock.SetFont", Letters(size));
        t.Call("TextBlock.SetColorAndOpacity", paint);
        t.Call("TextBlock.SetText", text);
        return t;
    }
    V Box(V colour, V space, V content)
    {
        V b = New("Border");
        b.Call("Border.SetBrushColor", colour); b.Call("Border.SetPadding", space); b.Call("ContentWidget.SetContent", content);
        return b;
    }
    void Fill(V size) { size.Set("SizeRule", s.Enum("ESlateSizeRule", "Fill")); size.Set("Value", 1f); }

    /// <summary>A button above the input line. Pressing it says the text, as if the player had typed it. Call this before Open and Tick.</summary>
    public void Button(string label, string says) => quick.Add((label, says));

    void Build(V title, V hint)
    {
        Window.Set(s.Call("WidgetBlueprintLibrary.Create", s.Class(file.Asset.Path, "UserWidget"), player));
        s.If(Window.IsValid, () =>
        {
            Title.Set(Text(title, 20, Colour(0.45f, 0.9f, 1)));
            Cross.Set(New("Button"));
            Cross.Call("ContentWidget.SetContent", Text("  X  ", 16, Colour(0.02f, 0.04f, 0.06f)));
            V top = New("HorizontalBox"), wide = Fresh("SlateChildSize");
            Fill(wide);
            top.Call("PanelWidget.AddChild", Title).As("HorizontalBoxSlot").Call("HorizontalBoxSlot.SetSize", wide);
            top.Call("PanelWidget.AddChild", Cross);

            Lines.Set(New("ScrollBox"));
            Status.Set(Text(" ", 14, Colour(0.5f, 0.55f, 0.6f)));
            V row = New("HorizontalBox");
            for (int i = 0; i < quick.Count; i++)
            {
                V button = Object("Quick" + i, "Button");
                button.Set(New("Button"));
                button.Call("ContentWidget.SetContent", Text("  " + quick[i].Label + "  ", 14, Colour(0.02f, 0.04f, 0.06f)));
                row.Call("PanelWidget.AddChild", button).As("HorizontalBoxSlot").Call("HorizontalBoxSlot.SetPadding", Space(0, 0, 8, 8));
            }
            Input.Set(New("MultiLineEditableTextBox"));
            V style = Fresh("TextBlockStyle");
            style.Set(Input.Get("TextStyle")); style.Set("Font", Letters(16)); Input.Set("TextStyle", style);
            Input.Call("MultiLineEditableTextBox.SetHintText", hint);
            V low = New("SizeBox");
            low.Call("SizeBox.SetHeightOverride", 64f);
            low.Call("ContentWidget.SetContent", Box(Colour(0.75f, 0.92f, 1), Space(4, 4, 4, 4), Input));

            V all = New("VerticalBox"), tall = Fresh("SlateChildSize");
            Fill(tall);
            all.Call("PanelWidget.AddChild", top);
            V middle = all.Call("PanelWidget.AddChild", Lines).As("VerticalBoxSlot");
            middle.Call("VerticalBoxSlot.SetSize", tall);
            middle.Call("VerticalBoxSlot.SetPadding", Space(0, 12, 0, 4));
            all.Call("PanelWidget.AddChild", Status).As("VerticalBoxSlot").Call("VerticalBoxSlot.SetPadding", Space(0, 0, 0, 6));
            if (quick.Count > 0) all.Call("PanelWidget.AddChild", row);
            all.Call("PanelWidget.AddChild", low);
            Window.Get("WidgetTree").Set("RootWidget", Box(Colour(0.15f, 0.6f, 0.75f), Space(3, 3, 3, 3), Box(Colour(0.01f, 0.025f, 0.04f, 0.95f), Space(20, 14, 20, 16), all)));
        });
    }

    /// <summary>
    /// Shows the window. What was said before is still in it. It takes the keyboard only when the "held" keys of Tick are up again,
    /// or the key that opened it would be typed into the input line.
    /// </summary>
    public void Open(V title, V hint) => s.If(!IsOpen, () =>
    {
        s.If(!Window.IsValid, () => Build(title, hint));
        s.If(Window.IsValid, () =>
        {
            V anchors = Fresh("Anchors"), half = s.Var($"{id}_{++number}", s.Call("KismetMathLibrary.MakeVector2D", 0.5f, 0.5f));
            anchors.Set("Minimum", half); anchors.Set("Maximum", half);
            Title.Call("TextBlock.SetText", title);
            Window.Call("UserWidget.AddToViewport", 500);
            Window.Call("UserWidget.SetDesiredSizeInViewport", s.Call("KismetMathLibrary.MakeVector2D", 900f, 600f));
            Window.Call("UserWidget.SetAnchorsInViewport", anchors); // after the size: setting the size puts the anchors back into the corner
            Window.Call("UserWidget.SetAlignmentInViewport", half);
            Input.Call("MultiLineEditableTextBox.SetText", "");
            Release("Enter"); Release("Escape");
            Ready.Set(false); Lost.Set(0f); IsOpen.Set(true);
        });
    });

    public void Close() => s.If(IsOpen, () =>
    {
        IsOpen.Set(false);
        Window.Call("Widget.RemoveFromParent");
        player.Set("bShowMouseCursor", false);
        s.Call("WidgetBlueprintLibrary.SetInputMode_GameOnly", player);
    });

    /// <summary>Adds a line and scrolls down to it.</summary>
    public void Line(V text, (float R, float G, float B) colour) => s.If(Window.IsValid, () =>
    {
        V t = Text(text, 16, Colour(colour.R, colour.G, colour.B));
        t.Call("TextBlock.SetAutoWrapText", true);
        s.If(Lines.Call("PanelWidget.GetChildrenCount") >= MostLines, () => Lines.Call("PanelWidget.RemoveChildAt", 0));
        Lines.Call("PanelWidget.AddChild", t).As("ScrollBoxSlot").Call("ScrollBoxSlot.SetPadding", Space(0, 0, 14, 8));
        Lines.Call("ScrollBox.ScrollToEnd");
    });

    /// <summary>A small line above the input line, for example "...is thinking". Empty text hides it.</summary>
    public void Working(V text)
    {
        V shown = s.State(id + "Shown", T.String);
        s.If(IsOpen & (shown != text), () => { shown.Set(text); Status.Call("TextBlock.SetText", s.Select(text == "", " ", text)); });
    }

    void Focus()
    {
        s.Call("WidgetBlueprintLibrary.SetInputMode_UIOnlyEx", player, Input, s.Enum("EMouseLockMode", "DoNotLock"));
        Input.Call("Widget.SetKeyboardFocus");
        Lost.Set(0f);
    }

    /// <summary>Call this every frame. "said" runs with the text when the player presses Enter, "closed" when the player closes the window. "held" are the keys that open it.</summary>
    public void Tick(Action<V> said, Action closed, params string[] held) => s.If(IsOpen, () =>
    {
        s.If(!Ready, () =>
        {
            V up = s.Var($"{id}_{++number}", T.Bool);
            up.Set(true);
            foreach (string key in held) s.If(player.Call("PlayerController.IsInputKeyDown", key), () => up.Set(false));
            s.If(up, () => { Ready.Set(true); player.Set("bShowMouseCursor", true); Input.Call("MultiLineEditableTextBox.SetText", ""); Focus(); });
        }, () =>
        {
            V line = s.Var($"{id}_{++number}", T.String), send = s.Var($"{id}_{++number}", Pressed("Enter")), text = s.Var($"{id}_{++number}", s.ToText(Input.Call("MultiLineEditableTextBox.GetText")));
            Release("Enter");
            line.Set("");
            // Pasted text can have line breaks as well
            s.If(send | s.Call("KismetStringLibrary.Contains", text, "\n", false, false), () =>
            {
                text.Set(s.Call("KismetStringLibrary.Replace", s.Call("KismetStringLibrary.Replace", text, "\r", "", "IgnoreCase"), "\n", " ", "IgnoreCase"));
                line.Set(s.Call("KismetStringLibrary.Left", s.Call("KismetStringLibrary.TrimTrailing", s.Call("KismetStringLibrary.Trim", text)), 400));
                Input.Call("MultiLineEditableTextBox.SetText", "");
            });
            for (int i = 0; i < quick.Count; i++)
            {
                string says = quick[i].Says;
                V down = s.Var($"{id}_{++number}", Object("Quick" + i, "Button").Call("Button.IsPressed")), was = s.State(id + "QuickWas" + i, T.Bool);
                s.If(down & !was, () => line.Set(says));
                was.Set(down);
            }
            s.If(line != "", () => said(line));

            V close = s.Var($"{id}_{++number}", Cross.Call("Button.IsPressed"));
            close.Set(close | Pressed("Escape"));
            // A click next to the input line takes the keyboard away from it
            s.If(Input.Call("Widget.HasKeyboardFocus") | Input.Call("Widget.HasFocusedDescendants"), () => Lost.Set(0f), () =>
            {
                Lost.Set(Lost + s.Parameter("DeltaSeconds"));
                s.If(Lost > 0.25f, Focus);
            });
            s.If(close, () => { Close(); closed(); });
        });
    });
}
