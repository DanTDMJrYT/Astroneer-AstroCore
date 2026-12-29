using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;

namespace AstroCore;

/// <summary>
/// Writes one function as Blueprint bytecode. Every call is checked against the functions of the game, and its result
/// is stored in a variable of its own right away, so values never change behind your back.
/// </summary>
public sealed partial class Script
{
    readonly ModAsset file;
    readonly UAsset asset;
    readonly FunctionExport fn;
    readonly int fnIndex;
    readonly List<KismetExpression> code = new();
    readonly List<(KismetExpression Jump, Label To)> jumps = new();
    readonly List<FProperty> locals;
    readonly HashSet<string> names;
    readonly Stack<(Label Continue, Label Break)> loops = new();
    int temps;

    sealed class Label { public int At = -1; }

    internal Script(ModAsset file, FunctionExport fn)
    {
        this.file = file;
        this.fn = fn;
        asset = file.Asset;
        fnIndex = asset.Exports.IndexOf(fn) + 1;
        locals = fn.LoadedProperties.ToList();
        names = locals.Select(p => p.Name.ToString()).ToHashSet();
        Self = new V(this, T.Object(file.Parent), new EX_Self());
    }

    /// <summary>The mod itself: the component this script belongs to.</summary>
    public V Self { get; }
    public ModAsset File => file;
    /// <summary>The out values of the last call, in order, when they were not passed in.</summary>
    public V[] Outs { get; private set; } = [];

    // ---- Variables ----

    /// <summary>A variable that starts empty every time the function runs.</summary>
    public V Var(string name, T type)
    {
        if (!names.Add(name)) throw new ModException($"There already is a variable '{name}'.");
        locals.Add(file.Property(name, type, EPropertyFlags.CPF_None, fn));
        return new V(this, type, new EX_LocalVariable { Variable = file.Pointer(name, fnIndex) }, true);
    }
    public V Var(string name, V start) { V v = Var(name, start.Type); Assign(v, start); return v; }
    int own;
    /// <summary>The same for the parts of AstroCore: the name may be used again, and never gets in the way of yours.</summary>
    internal V Own(string name, T type) => Var($"{name}__{++own}", type);
    internal V Own(string name, V start) => Var($"{name}__{++own}", start);
    V Temp(T type) => Var($"_{++temps}", type);

    /// <summary>A variable that keeps its value until the player leaves the world. It is never saved.</summary>
    public V State(string name, T type) => new(this, type, new EX_InstanceVariable { Variable = file.State(name, type, fn) }, true);

    /// <summary>A function parameter, for example DeltaSeconds.</summary>
    public V Parameter(string name)
    {
        FProperty p = fn.LoadedProperties.FirstOrDefault(p => p.Name.ToString() == name && p.PropertyFlags.HasFlag(EPropertyFlags.CPF_Parm)) ?? throw new ModException($"{fn.ObjectName} has no parameter '{name}'.");
        if (p.SerializedType.ToString() != "FloatProperty") throw new ModException("Only float parameters are supported.");
        return new V(this, T.Float, new EX_LocalVariable { Variable = file.Pointer(name, fnIndex) });
    }

    internal V Parameter(string name, T type) => new(this, type, new EX_LocalVariable { Variable = file.Pointer(name, fnIndex) });

    /// <summary>Leaves the function with a result.</summary>
    internal void ReturnValue(V value)
    {
        KismetPropertyPointer p = file.Pointer("ReturnValue", fnIndex);
        code.Add(new EX_Let { Value = p, Variable = new EX_LocalOutVariable { Variable = p }, Expression = value.Expression! });
        code.Add(new EX_Return { ReturnExpression = new EX_LocalOutVariable { Variable = p } });
    }

    public void Assign(V target, V value)
    {
        if (!target.Writable) throw new ModException("Only variables can be changed.");
        KismetExpression v = Convert(value, target.Type, "the variable");
        code.Add(Let(target.Type, target.Expression!, PointerOf(target.Expression!), v));
    }

    static KismetPropertyPointer PointerOf(KismetExpression e) => e switch
    {
        EX_LocalVariable l => l.Variable,
        EX_InstanceVariable i => i.Variable,
        EX_StructMemberContext s => s.StructMemberExpression,
        EX_Context c => PointerOf(c.ContextExpression),
        _ => throw new ModException("This cannot be changed."),
    };

    static KismetExpression Let(T type, KismetExpression target, KismetPropertyPointer pointer, KismetExpression v) => type.Kind switch
    {
        "bool" => new EX_LetBool { VariableExpression = target, AssignmentExpression = v },
        "obj" or "class" => new EX_LetObj { VariableExpression = target, AssignmentExpression = v },
        _ => new EX_Let { Value = pointer, Variable = target, Expression = v },
    };

    V Store(T type, Func<V, KismetExpression> make)
    {
        V t = Temp(type);
        code.Add(Let(type, t.Expression!, PointerOf(t.Expression!), make(t)));
        return t;
    }

    // ---- Constants and conversions ----

    /// <summary>A class of the game ("PhysicalItem") or of a Blueprint ("/Game/Components_Small/Tether_BP"). For Blueprints, parent is the game class it is built on.</summary>
    public V Class(string name, string parent = "Actor") => new(this, T.Class(name.StartsWith('/') ? parent : name), new EX_ObjectConst { Value = file.ClassIndex(name, fn) });
    /// <summary>A file of the game that is no Blueprint, for example Asset("/Game/DroneTestModel", "StaticMesh").</summary>
    public V Asset(string path, string cls) => new(this, T.Object(cls), new EX_ObjectConst { Value = file.AssetIndex(path, cls, fn) });
    /// <summary>The object with the standard values of a Blueprint of the game, such as an item type. Changes count until the game is closed.</summary>
    public V Defaults(string path, string cls) => new(this, T.Object(cls), new EX_ObjectConst { Value = file.DefaultsIndex(path, fn) });
    public V Vector(float x, float y, float z) => new(this, T.Vector, new EX_VectorConst { Value = new FVector(x, y, z) });
    public V Vector(V x, V y, V z) => Call("KismetMathLibrary.MakeVector", x, y, z);
    public V Enum(string name, string value) => new(this, new T("enum:" + name), new EX_ByteConst { Value = checked((byte)GameApi.Enum(name, value)) });
    /// <summary>A key such as "K", "F10" or "LeftShift".</summary>
    public V Key(string name) => new(this, T.Struct("Key"), new EX_StructConst
    { Struct = file.StructIndex("Key", fn), StructSize = GameApi.Type("Key").Size, Value = new KismetExpression[] { new EX_NameConst { Value = file.Name_(name) } } });

    /// <summary>Any simple value as text, for messages.</summary>
    public V ToText(V v) => v.Type.Kind switch
    {
        "str" => v,
        "int" when v.Literal is int i => i.ToString(),
        "int" => Call("KismetStringLibrary.Conv_IntToString", v),
        "bool" => Call("KismetStringLibrary.Conv_BoolToString", v),
        "float" => Call("KismetStringLibrary.Conv_FloatToString", v),
        "byte" or "enum" => Call("KismetStringLibrary.Conv_ByteToString", v),
        "name" => Call("KismetStringLibrary.Conv_NameToString", v),
        "text" => Call("KismetTextLibrary.Conv_TextToString", v),
        "obj" => Call("KismetSystemLibrary.GetObjectName", v),
        "class" => Call("KismetSystemLibrary.GetClassDisplayName", v),
        _ when v.Type == T.Vector => Call("KismetStringLibrary.Conv_VectorToString", v),
        _ => throw new ModException($"{v.Type} cannot be shown as text."),
    };

    KismetExpression Convert(V v, T to, string where)
    {
        if (v.Script != null && v.Script != this) throw new ModException($"A value of another function was used for {where}.");
        string from = v.Type.Kind;
        if (v.Expression == null) // a constant
            switch (to.Kind)
            {
                case "bool" when v.Literal is bool b: return b ? new EX_True() : new EX_False();
                case "int" when v.Literal is int i: return new EX_IntConst { Value = i };
                case "float" when v.Literal is int or float: return new EX_FloatConst { Value = System.Convert.ToSingle(v.Literal) };
                case "byte" or "enum" when v.Literal is int n: return new EX_ByteConst { Value = checked((byte)n) };
                case "enum" when v.Literal is string e: return new EX_ByteConst { Value = checked((byte)GameApi.Enum(to.Of, e)) };
                case "name" when v.Literal is string s: return new EX_NameConst { Value = file.Name_(s) };
                case "str" when v.Literal is string s: return s.All(c => c < 128) ? new EX_StringConst { Value = s } : new EX_UnicodeStringConst { Value = s };
                case "text" when v.Literal is string: return Call("KismetTextLibrary.Conv_StringToText", v).Expression!;
                case "obj" or "class" when v.Literal == null: return new EX_NoObject();
                case "struct" when to.Of == "Key" && v.Literal is string k: return Key(k).Expression!;
            }
        else if (v.Type == to) return v.Expression;
        else if (from == "int" && to.Is("float")) return Call("KismetMathLibrary.Conv_IntToFloat", v).Expression!;
        else if (from == "str" && to.Is("text")) return Call("KismetTextLibrary.Conv_StringToText", v).Expression!;
        else if (from == "text" && to.Is("str")) return ToText(v).Expression!;
        else if (from == "str" && to.Is("name")) return Call("KismetStringLibrary.Conv_StringToName", v).Expression!;
        else if (from == "name" && to.Is("str")) return ToText(v).Expression!;
        else if (from is "byte" or "enum" && to.Kind is "byte" || from == "byte" && to.Is("enum")) return v.Expression;
        else if (from == "obj" && to.Is("obj") && GameApi.IsA(v.Type.Of, to.Of)) return v.Expression;
        else if (from == "class" && (to.Is("class") && GameApi.IsA(v.Type.Of, to.Of) || to.Is("obj") && to.Of is "Object" or "Class")) return v.Expression;
        else if (from == "array" && to.Is("array") && v.Type.Element.Is("obj") && to.Element.Is("obj") && GameApi.IsA(v.Type.Element.Of, to.Element.Of)) return v.Expression;
        if (from == "obj" && to.Is("obj")) throw new ModException($"{where} needs {to.Of}, but this is {v.Type.Of}. Use .As(\"{to.Of}\") first.");
        throw new ModException($"{where} needs {to}, but this is {v.Type}.");
    }

    public V Cast(V v, string cls) => Store(T.Object(cls), _ => new EX_DynamicCast { ClassPtr = file.ClassIndex(cls, fn), Target = v.Expression! });

    /// <summary>An object of a Blueprint class ("/Game/...") as that class, or no object. Its type stays the game class it is built on.</summary>
    public V CastTo(V v, string blueprint, string parent) => Store(T.Object(parent), _ => new EX_DynamicCast { ClassPtr = file.ClassIndex(blueprint, fn), Target = v.Expression! });

    // ---- Calls ----

    /// <summary>
    /// Calls a function of the game, for example Call("GameplayStatics.GetPlayerController", 0). WorldContextObject is filled in.
    /// Out values can be left out; they are in Outs afterwards. Returns the result, or no object if the function has none.
    /// </summary>
    public V Call(string function, params V[] args)
    {
        GameFunction f = GameApi.Function(function);
        if (!f.Has(FunctionFlag.Static)) return CallOn(Self, function, args);
        return Emit(f, null, args);
    }

    internal V CallOn(V target, string function, V[] args)
    {
        if (!function.Contains('.')) function = target.Type.Of + "." + function;
        GameFunction f = GameApi.Function(function);
        if (f.Has(FunctionFlag.Static)) throw new ModException($"{f.Class}.{f.Name} does not belong to an object. Use s.Call(\"{function}\", ...).");
        return Emit(f, Convert(target, T.Object(f.Class), $"{f.Class}.{f.Name}"), args);
    }

    V Emit(GameFunction f, KismetExpression? target, V[] args)
    {
        if (f.Class == "KismetArrayLibrary") throw new ModException("Use Length, At, Add, Contains, Remove and Clear for arrays.");
        if (!f.Has(FunctionFlag.Native) && !f.Has(FunctionFlag.BlueprintEvent)) throw new ModException($"{f.Class}.{f.Name} cannot be called from a mod.");
        Param[] all = f.Args;
        bool World(Param p) => p.Name is "WorldContextObject" or "WorldContext" && p.Direction == "in";
        Param[]? given = new[] { all, all.Where(p => !World(p)).ToArray(), all.Where(p => p.Direction == "in").ToArray(), all.Where(p => p.Direction == "in" && !World(p)).ToArray() }.FirstOrDefault(l => l.Length == args.Length);
        if (given == null) throw new ModException($"{args.Length} values given, but it is {f}.");

        var values = new KismetExpression[all.Length];
        var outs = new List<V>();
        for (int i = 0; i < all.Length; i++)
        {
            Param p = all[i];
            int k = Array.IndexOf(given, p);
            string where = $"'{p.Name}' of {f.Class}.{f.Name}";
            if (p.Direction == "out")
            {
                V v = k >= 0 ? args[k] : Temp(new T(p.Type));
                if (!v.Writable || v.Type.Code != p.Type && !(v.Type.Is("array") && p.Type.StartsWith("array:obj:"))) throw new ModException($"{where} needs a variable of type {p.Type}.");
                if (v.Type.Is("array")) Clear(v); // some functions add to the list they get
                outs.Add(v);
                values[i] = v.Expression!;
            }
            else values[i] = k >= 0 ? Convert(args[k], new T(p.Type), where) : new EX_Self();
        }

        KismetExpression Make(V? result)
        {
            KismetExpression call = f.Has(FunctionFlag.Static) ? new EX_CallMath { StackNode = file.FunctionIndex(f, fn), Parameters = values }
                : f.Has(FunctionFlag.BlueprintEvent) ? new EX_VirtualFunction { VirtualFunctionName = file.Name_(f.Name), Parameters = values }
                : new EX_FinalFunction { StackNode = file.FunctionIndex(f, fn), Parameters = values };
            return target == null ? call : InContext(target, call, result is null ? null : PointerOf(result.Expression!));
        }
        V back;
        if (f.Return == null) { code.Add(Make(null)); back = V.Null; }
        else back = Store(new T(f.Return.Type), Make);
        Outs = outs.ToArray();
        return back;
    }

    KismetExpression InContext(KismetExpression target, KismetExpression inner, KismetPropertyPointer? result) => new EX_Context
    {
        ObjectExpression = target,
        Offset = inner.GetSize(asset), // how far to skip if there is no object
        RValuePointer = result ?? new KismetPropertyPointer(new FFieldPath(Array.Empty<FName>(), new FPackageIndex(0))),
        ContextExpression = inner,
    };

    // ---- Fields ----

    KismetExpression FieldOf(V target, string field, out T type)
    {
        if (target.Expression == null) throw new ModException("A constant has no fields.");
        if (target.Type.Kind is not ("obj" or "struct")) throw new ModException($"{target.Type} has no fields.");
        var (owner, code) = GameApi.Field(target.Type.Of, field);
        type = new T(code);
        if (code[0] == '?') throw new ModException($"{target.Type.Of}.{field} has a type that is not supported ({code[1..]}).");
        if (target.Type.Is("struct")) return new EX_StructMemberContext { StructMemberExpression = file.Pointer(field, file.StructIndex(owner, fn).Index), StructExpression = target.Expression };
        var pointer = file.Pointer(field, file.ClassIndex(owner, fn).Index);
        return InContext(target.Expression, new EX_InstanceVariable { Variable = pointer }, pointer);
    }

    internal V GetField(V target, string field)
    {
        KismetExpression e = FieldOf(target, field, out T type);
        return Store(type, _ => e);
    }

    internal void SetField(V target, string field, V value)
    {
        if (target.Type.Is("struct") && !target.Writable) throw new ModException("Only struct variables can be changed.");
        KismetExpression e = FieldOf(target, field, out T type);
        KismetExpression v = Convert(value, type, $"{target.Type.Of}.{field}");
        code.Add(Let(type, e, PointerOf(e), v));
    }

    /// <summary>A list inside an object, to read or change it in place.</summary>
    public V ListOf(V target, string field)
    {
        KismetExpression e = FieldOf(target, field, out T type);
        return type.Is("array") ? new V(this, type, e, true) : throw new ModException($"{target.Type.Of}.{field} is not a list.");
    }

    /// <summary>A variable that a Blueprint adds to its game class. The game has no list of these, so the name and type are not checked.</summary>
    public V BlueprintField(V target, string blueprint, string field, T type)
    {
        var pointer = file.Pointer(field, file.ClassIndex(blueprint, fn).Index);
        return Store(type, _ => InContext(target.Expression!, new EX_InstanceVariable { Variable = pointer }, pointer));
    }

    public void SetBlueprintField(V target, string blueprint, string field, T type, V value)
    {
        var pointer = file.Pointer(field, file.ClassIndex(blueprint, fn).Index);
        KismetExpression v = Convert(value, type, field);
        code.Add(Let(type, InContext(target.Expression!, new EX_InstanceVariable { Variable = pointer }, pointer), pointer, v));
    }

    // ---- Lists ----

    KismetExpression ArrayCall(string function, KismetPropertyPointer? result, params KismetExpression[] args) =>
        InContext(new EX_ObjectConst { Value = file.DefaultObject("KismetArrayLibrary", fn) }, new EX_FinalFunction { StackNode = file.FunctionIndex(GameApi.Function("KismetArrayLibrary." + function), fn), Parameters = args }, result);
    V ArrayResult(T type, string function, params KismetExpression[] args) => Store(type, t => ArrayCall(function, PointerOf(t.Expression!), args));

    // The game's list functions work with variables only, not with constants
    KismetExpression Element(V list, V value)
    {
        V t = Temp(list.Type.Element);
        Assign(t, value);
        return t.Expression!;
    }

    public V Length(V list) { _ = list.Type.Element; return ArrayResult(T.Int, "Array_Length", list.Expression!); }
    public V At(V list, V index)
    {
        V item = Temp(list.Type.Element);
        code.Add(ArrayCall("Array_Get", null, list.Expression!, Convert(index, T.Int, "the position"), item.Expression!));
        return item;
    }
    public void Add(V list, V value) => ArrayResult(T.Int, "Array_Add", list.Expression!, Element(list, value));
    /// <summary>Gives a place in the list a new value.</summary>
    public void SetAt(V list, V index, V value) => code.Add(ArrayCall("Array_Set", null, list.Expression!, Convert(index, T.Int, "the position"), Element(list, value), Convert(false, T.Bool, "the size")));
    public V Contains(V list, V value) => ArrayResult(T.Bool, "Array_Contains", list.Expression!, Element(list, value));
    public V Remove(V list, V value) => ArrayResult(T.Bool, "Array_RemoveItem", list.Expression!, Element(list, value));
    public void RemoveAt(V list, V index) => code.Add(ArrayCall("Array_Remove", null, list.Expression!, Convert(index, T.Int, "the position")));
    /// <summary>True if both lists have the same things in the same order. One single step, also for thousands of things.</summary>
    public V SameList(V a, V b) { _ = a.Type.Element; _ = b.Type.Element; return ArrayResult(T.Bool, "Array_Identical", a.Expression!, b.Expression!); }
    /// <summary>Puts everything from another list at the end of this one. One single step.</summary>
    public void Append(V list, V more) { _ = list.Type.Element; _ = more.Type.Element; code.Add(ArrayCall("Array_Append", null, list.Expression!, more.Expression!)); }
    public void Clear(V list) { _ = list.Type.Element; code.Add(ArrayCall("Array_Clear", null, list.Expression!)); }

    // ---- Flow ----

    void Mark(Label l) => l.At = code.Count;
    void Jump(Label to) { var j = new EX_Jump(); jumps.Add((j, to)); code.Add(j); }
    void JumpIfNot(V condition, Label to) { var j = new EX_JumpIfNot { BooleanExpression = Convert(condition, T.Bool, "the condition") }; jumps.Add((j, to)); code.Add(j); }

    public void If(V condition, Action then, Action? otherwise = null)
    {
        Label no = new(), end = new();
        JumpIfNot(condition, no);
        then();
        if (otherwise != null) Jump(end);
        Mark(no);
        otherwise?.Invoke();
        Mark(end);
    }

    /// <summary>The condition is worked out again before every round, so it is a function: While(() => n &lt; 5, ...)</summary>
    public void While(Func<V> condition, Action body) => Loop(condition, body, null);

    void Loop(Func<V> condition, Action body, Action? step)
    {
        Label start = new(), next = new(), end = new();
        Mark(start);
        JumpIfNot(condition(), end);
        loops.Push((next, end));
        body();
        loops.Pop();
        Mark(next);
        step?.Invoke();
        Jump(start);
        Mark(end);
    }

    public void For(V count, Action<V> body)
    {
        V i = Temp(T.Int), n = Temp(T.Int);
        Assign(i, 0); Assign(n, count);
        Loop(() => i < n, () => body(i), () => Assign(i, i + 1));
    }

    /// <summary>Works through a copy of the list, so the original may change meanwhile. Objects that are gone are skipped.</summary>
    public void ForEach(V list, Action<V> body)
    {
        V copy = Temp(list.Type);
        Assign(copy, list);
        For(Length(copy), i =>
        {
            V item = At(copy, i);
            if (item.Type.Is("obj")) If(item.IsValid, () => body(item)); else body(item);
        });
    }

    public void Continue() => Jump(loops.TryPeek(out var l) ? l.Continue : throw new ModException("Continue outside of a loop."));
    public void Break() => Jump(loops.TryPeek(out var l) ? l.Break : throw new ModException("Break outside of a loop."));
    /// <summary>Leaves the function.</summary>
    public void Return() => code.Add(new EX_Return { ReturnExpression = new EX_Nothing() });

    public V Select(V condition, V yes, V no)
    {
        V r = Temp(yes.Literal is int && no.Type.Is("float") ? T.Float : yes.Type);
        If(condition, () => Assign(r, yes), () => Assign(r, no));
        return r;
    }

    internal void Finish()
    {
        Return();
        code.Add(new EX_EndOfScript());
        var offsets = new List<uint> { 0 };
        foreach (KismetExpression e in code) offsets.Add(offsets[^1] + e.GetSize(asset));
        foreach (var (jump, to) in jumps)
        {
            uint target = offsets[to.At];
            if (jump is EX_Jump j) j.CodeOffset = target; else ((EX_JumpIfNot)jump).CodeOffset = target;
        }
        fn.ScriptBytecode = code.ToArray();
        fn.ScriptBytecodeSize = (int)offsets[^1];
        fn.LoadedProperties = locals.ToArray();
    }
}
