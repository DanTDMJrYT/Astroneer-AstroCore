namespace AstroCore;

/// <summary>What the windows of AstroCore are made of: the game's basic UI parts, put together while the game runs.</summary>
public abstract class WindowParts
{
    const string Font = "/Game/UI/fonts/NDAstroneer-Regular_Font";
    private protected readonly Script s; private protected readonly string id;
    private protected int number;

    private protected WindowParts(Script s, string id) { this.s = s; this.id = id; }

    private protected abstract V Window { get; }
    private protected V Object(string name, string cls) => s.State(id + name, T.Object(cls));
    private protected V Fresh(string cls) => s.Var($"{id}_{++number}", T.Struct(cls));

    private protected V Colour(float r, float g, float b, float a = 1) => s.Call("KismetMathLibrary.MakeColor", r, g, b, a);
    private protected V Space(float left, float top, float right, float bottom)
    {
        V m = Fresh("Margin");
        m.Set("Left", left); m.Set("Top", top); m.Set("Right", right); m.Set("Bottom", bottom);
        return m;
    }
    private protected V Letters(int size)
    {
        V f = Fresh("SlateFontInfo");
        f.Set("FontObject", s.Asset(Font, "Font")); f.Set("Size", size);
        return f;
    }
    private protected V New(string cls) => s.Call("GameplayStatics.SpawnObject", s.Class(cls, "Object"), Window.Get("WidgetTree")).As(cls);
    private protected V Text(V text, int size, V colour)
    {
        V t = New("TextBlock"), paint = Fresh("SlateColor");
        paint.Set("SpecifiedColor", colour); paint.Set("ColorUseRule", s.Enum("ESlateColorStylingMode", "UseColor_Specified"));
        t.Call("TextBlock.SetFont", Letters(size));
        t.Call("TextBlock.SetColorAndOpacity", paint);
        t.Call("TextBlock.SetText", text);
        return t;
    }
    private protected V Box(V colour, V space, V content)
    {
        V b = New("Border");
        b.Call("Border.SetBrushColor", colour); b.Call("Border.SetPadding", space); b.Call("ContentWidget.SetContent", content);
        return b;
    }
    private protected void Fill(V size) { size.Set("SizeRule", s.Enum("ESlateSizeRule", "Fill")); size.Set("Value", 1f); }
}
