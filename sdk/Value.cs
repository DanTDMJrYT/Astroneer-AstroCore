using UAssetAPI.Kismet.Bytecode;

namespace AstroCore;

/// <summary>Type of a value, written like in the API file: bool, int, float, name, str, text, byte, obj:Actor, class:Actor, struct:Vector, enum:EPlanetIdentifier, array:obj:Actor</summary>
public sealed record T(string Code)
{
    public static readonly T Bool = new("bool"), Int = new("int"), Float = new("float"), Name = new("name"), String = new("str"), Text = new("text"), Byte = new("byte");
    public static readonly T Vector = Struct("Vector"), Rotator = Struct("Rotator");
    public static T Object(string cls) => new("obj:" + cls);
    public static T Class(string cls) => new("class:" + cls);
    public static T Struct(string name) => new("struct:" + name);
    public static T Array(T of) => new("array:" + of.Code);

    public string Kind => Code.Split(':')[0];
    public string Of => Code[(Code.IndexOf(':') + 1)..];
    public T Element => Kind == "array" ? new T(Of) : throw new ModException($"{Code} is not an array.");
    public bool Is(string kind) => Kind == kind;
    public override string ToString() => Code;
}

/// <summary>A value in a script. Operators work as in C#; each one becomes code that runs in the game.</summary>
public sealed class V
{
    internal readonly Script? Script;
    internal readonly KismetExpression? Expression;
    internal readonly object? Literal;
    internal readonly bool Writable;
    public T Type { get; }

    internal V(Script script, T type, KismetExpression expression, bool writable = false) { Script = script; Type = type; Expression = expression; Writable = writable; }
    V(T type, object? literal) { Type = type; Literal = literal; }

    /// <summary>No object.</summary>
    public static readonly V Null = new(T.Object("Object"), null);

    public static implicit operator V(bool v) => new(T.Bool, v);
    public static implicit operator V(int v) => new(T.Int, v);
    public static implicit operator V(float v) => new(T.Float, v);
    public static implicit operator V(string v) => new(T.String, v);

    static Script On(V a, V b) => a.Script ?? b.Script ?? throw new ModException("At least one side has to be a value of the script.");
    static bool Has(V a, V b, string kind) => a.Type.Is(kind) || b.Type.Is(kind);

    static V Math(string op, V a, V b)
    {
        Script s = On(a, b);
        if (op == "Add" && Has(a, b, "str")) return s.Call("KismetStringLibrary.Concat_StrStr", s.ToText(a), s.ToText(b));
        if (a.Type == T.Vector && b.Type == T.Vector) return s.Call($"KismetMathLibrary.{op}_VectorVector", a, b);
        if (a.Type == T.Vector) return s.Call($"KismetMathLibrary.{op}_VectorFloat", a, b);
        if (Has(a, b, "float")) return s.Call($"KismetMathLibrary.{op}_FloatFloat", a, b);
        if (a.Type.Is("int") && b.Type.Is("int")) return s.Call($"KismetMathLibrary.{op}_IntInt", a, b);
        throw new ModException($"{op} does not work with {a.Type} and {b.Type}.");
    }

    static V Compare(string op, V a, V b)
    {
        Script s = On(a, b);
        if (Has(a, b, "float")) return s.Call($"KismetMathLibrary.{op}_FloatFloat", a, b);
        if (Has(a, b, "int")) return s.Call($"KismetMathLibrary.{op}_IntInt", a, b);
        if (op is "EqualEqual" or "NotEqual")
        {
            if (Has(a, b, "bool")) return s.Call($"KismetMathLibrary.{op}_BoolBool", a, b);
            if (Has(a, b, "str")) return s.Call($"KismetStringLibrary.{op}_StrStr", s.ToText(a), s.ToText(b));
            if (Has(a, b, "name")) return s.Call($"KismetMathLibrary.{op}_NameName", a, b);
            if (Has(a, b, "class")) return s.Call($"KismetMathLibrary.{op}_ClassClass", a, b);
            if (Has(a, b, "obj")) return s.Call($"KismetMathLibrary.{op}_ObjectObject", a, b);
            if (Has(a, b, "enum") || Has(a, b, "byte")) return s.Call($"KismetMathLibrary.{op}_ByteByte", a, b);
        }
        throw new ModException($"{op} does not work with {a.Type} and {b.Type}.");
    }

    public static V operator +(V a, V b) => Math("Add", a, b);
    public static V operator -(V a, V b) => Math("Subtract", a, b);
    public static V operator *(V a, V b) => Math("Multiply", a, b);
    public static V operator /(V a, V b) => Math("Divide", a, b);
    public static V operator %(V a, V b) => On(a, b).Call("KismetMathLibrary.Percent_IntInt", a, b);
    public static V operator >(V a, V b) => Compare("Greater", a, b);
    public static V operator <(V a, V b) => Compare("Less", a, b);
    public static V operator >=(V a, V b) => Compare("GreaterEqual", a, b);
    public static V operator <=(V a, V b) => Compare("LessEqual", a, b);
    public static V operator ==(V a, V b) => Compare("EqualEqual", a, b);
    public static V operator !=(V a, V b) => Compare("NotEqual", a, b);
    /// <summary>Both sides are always worked out. Use nested Ifs when the right side may only run if the left one is true.</summary>
    public static V operator &(V a, V b) => On(a, b).Call("KismetMathLibrary.BooleanAND", a, b);
    public static V operator |(V a, V b) => On(a, b).Call("KismetMathLibrary.BooleanOR", a, b);
    public static V operator !(V a) => On(a, a).Call("KismetMathLibrary.Not_PreBool", a);
    public override bool Equals(object? o) => ReferenceEquals(this, o);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    Script Own => Script ?? throw new ModException("This is a constant, not a value of the script.");

    /// <summary>Calls a function on this object, for example item.Call("PhysicalItem.GetItemName").</summary>
    public V Call(string function, params V[] args) => Own.CallOn(this, function, args);
    /// <summary>Reads a variable of this object or a field of this struct.</summary>
    public V Get(string field) => Own.GetField(this, field);
    /// <summary>Changes a variable of this object or a field of this struct variable.</summary>
    public void Set(string field, V value) => Own.SetField(this, field, value);
    /// <summary>Gives this variable a new value.</summary>
    public void Set(V value) => Own.Assign(this, value);
    /// <summary>This object as a more specific class, or no object if it is something else.</summary>
    public V As(string cls) => Own.Cast(this, cls);
    /// <summary>True if the object exists and is not being destroyed.</summary>
    public V IsValid => Own.Call("KismetSystemLibrary.IsValid", this);
}
