using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;

namespace AstroCore;

/// <summary>An object in the simulated game.</summary>
public class SimObject(string cls, string name = "")
{
    public string Class { get; } = cls;
    public string Name { get; } = name == "" ? cls : name;
    public bool Destroyed;
    public readonly Dictionary<string, object?> Fields = new();
    public override string ToString() => Name;
}

/// <summary>
/// Runs the finished code of a mod without the game. You say what the game's functions return: sim.On("Actor.HasAuthority", c => true).
/// Text, maths and list functions are built in. A call you did not describe is an error, so nothing goes unnoticed.
/// </summary>
public sealed class Simulator
{
    public sealed record CallInfo(object? Target, object?[] Args)
    {
        public SimObject? Object => Target as SimObject;
    }

    readonly UAsset asset;
    readonly ClassExport cls;
    readonly Dictionary<string, Func<CallInfo, object?>> functions = new();
    public readonly SimObject Self;
    /// <summary>All calls into the game, in order.</summary>
    public readonly List<string> Calls = new();
    /// <summary>Calls on objects that do not exist. The game skips them, but they are usually a mistake.</summary>
    /// <summary>Files of the game that the script refers to, by name</summary>
    public readonly Dictionary<string, SimObject> Objects = new();
    public readonly List<string> NullCalls = new();
    public int Steps { get; private set; }

    public Simulator(string file)
    {
        asset = new UAsset(file, EngineVersion.VER_UE4_27);
        cls = asset.Exports.OfType<ClassExport>().Single();
        Self = new SimObject(NameOf(cls.SuperIndex), cls.ObjectName.ToString());
        foreach (FProperty p in cls.LoadedProperties) Self.Fields[p.Name.ToString()] = Empty(p);
        BuiltIn();
    }

    public void On(string function, Func<CallInfo, object?> run) { GameFunction f = GameApi.Function(function); functions[f.Class + "." + f.Name] = run; }

    string NameOf(FPackageIndex i) => i.Index == 0 ? "None" : i.Index > 0 ? asset.Exports[i.Index - 1].ObjectName.ToString() : i.ToImport(asset).ObjectName.ToString();
    string Full(FPackageIndex i) { if (!full.TryGetValue(i.Index, out string? n)) full[i.Index] = n = FullName(i); return n; }
    string FullName(FPackageIndex i) => i.Index > 0 ? NameOf(i) : NameOf(i.ToImport(asset).OuterIndex) + "." + NameOf(i);

    object? Empty(FProperty p) => p switch
    {
        FBoolProperty => false,
        FByteProperty => (byte)0,
        FArrayProperty => new List<object?>(),
        FStructProperty s => EmptyStruct(NameOf(s.Struct)),
        FObjectProperty => null,
        _ => p.SerializedType.ToString() switch { "IntProperty" => 0, "FloatProperty" => 0f, _ => "" },
    };
    static object? Empty(T t) => t.Kind switch { "bool" => false, "int" => 0, "float" => 0f, "byte" or "enum" => (byte)0, "array" => new List<object?>(), "struct" => EmptyStruct(t.Of), "obj" or "class" => null, _ => "" };
    public static Dictionary<string, object?> EmptyStruct(string name) => GameApi.Type(name).Fields.ToDictionary(f => f.Key, f => Empty(new T(f.Value)));
    public static Dictionary<string, object?> Vector(float x, float y, float z) => new() { ["X"] = x, ["Y"] = y, ["Z"] = z };

    static object? Copy(object? v) => v switch { List<object?> l => l.Select(Copy).ToList(), Dictionary<string, object?> d => d.ToDictionary(e => e.Key, e => Copy(e.Value)), _ => v };

    // The code cannot change while it runs, so it is measured and checked once
    sealed record Prepared(FunctionExport Function, Dictionary<uint, int> At, Dictionary<string, FProperty> Locals, string[] Parameters);
    readonly Dictionary<string, Prepared> prepared = new();
    readonly HashSet<KismetExpression> measured = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<KismetPropertyPointer, string> fields = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<int, string> full = new();
    readonly Dictionary<string, GameFunction> known = new();

    Prepared Prepare(string name)
    {
        var fn = asset.Exports.OfType<FunctionExport>().Single(f => f.ObjectName.ToString() == name);
        var at = new Dictionary<uint, int>();
        uint size = 0;
        for (int i = 0; i < fn.ScriptBytecode.Length; i++) { at[size] = i; size += fn.ScriptBytecode[i].GetSize(asset); }
        if (size != fn.ScriptBytecodeSize) throw new ModException($"{name}: the code is {size} bytes, but the file says {fn.ScriptBytecodeSize}.");
        return new(fn, at, fn.LoadedProperties.ToDictionary(p => p.Name.ToString()), fn.LoadedProperties.Where(p => p.PropertyFlags.HasFlag(EPropertyFlags.CPF_Parm)).Select(p => p.Name.ToString()).ToArray());
    }

    /// <summary>What the last event returned, if it returns something.</summary>
    public object? Result { get; private set; }

    /// <summary>Runs one event, for example Run("ReceiveTick", 0.02f).</summary>
    public void Run(string name, params object?[] args)
    {
        if (!prepared.TryGetValue(name, out Prepared? code)) prepared[name] = code = Prepare(name);
        FunctionExport fn = code.Function;
        Dictionary<uint, int> at = code.At;
        var locals = new Dictionary<string, object?>();
        foreach (var (p, v) in code.Parameters.Zip(args)) locals[p] = v;
        object? Local(string n) { if (!locals.TryGetValue(n, out object? v)) locals[n] = v = Empty(code.Locals[n]); return v; }

        for (int i = 0, steps = 0; ; i++)
        {
            if (++steps > 1_000_000) throw new ModException($"{name} never ends. The game would stop it.");
            Steps++;
            switch (fn.ScriptBytecode[i])
            {
                case EX_Return r: Result = r.ReturnExpression is EX_LocalOutVariable ? Eval(r.ReturnExpression) : null; return;
                case EX_Jump j: i = at[j.CodeOffset] - 1; break;
                case EX_JumpIfNot j: if (!(bool)Eval(j.BooleanExpression)!) i = at[j.CodeOffset] - 1; break;
                case var e: Eval(e); break;
            }
        }

        object? Eval(KismetExpression e, object? context = null)
        {
            switch (e)
            {
                case EX_LetBool l: return Store(l.VariableExpression, Eval(l.AssignmentExpression));
                case EX_LetObj l: return Store(l.VariableExpression, Eval(l.AssignmentExpression));
                case EX_Let l: return Store(l.Variable, Eval(l.Expression));
                case EX_LocalVariable v: return Local(Field(v.Variable));
                case EX_LocalOutVariable v: return Local(Field(v.Variable));
                case EX_InstanceVariable v: return Fields(context ?? Self, v.Variable).GetValueOrDefault(Field(v.Variable)) ?? null;
                case EX_StructMemberContext m: return ((Dictionary<string, object?>)Eval(m.StructExpression, context)!)[Field(m.StructMemberExpression)];
                case EX_Self: return Self;
                case EX_True: return true;
                case EX_False: return false;
                case EX_NoObject: return null;
                case EX_IntConst c: return c.Value;
                case EX_FloatConst c: return c.Value;
                case EX_ByteConst c: return c.Value;
                case EX_StringConst c: return c.Value ?? "";
                case EX_UnicodeStringConst c: return c.Value;
                case EX_NameConst c: return c.Value.ToString();
                case EX_VectorConst c: return Vector((float)c.Value.X, (float)c.Value.Y, (float)c.Value.Z);
                case EX_StructConst c when NameOf(c.Struct) == "Key": return new Dictionary<string, object?> { ["KeyName"] = Eval(c.Value[0]) };
                case EX_ObjectConst c: return Objects.TryGetValue(NameOf(c.Value), out var known) ? known : new SimObject("Class", NameOf(c.Value));
                case EX_DynamicCast c:
                    return Eval(c.Target) is SimObject { Destroyed: false } o && (o.Class + "_C" == NameOf(c.ClassPtr) || o.Class == NameOf(c.ClassPtr) || GameApi.IsA(o.Class, NameOf(c.ClassPtr))) ? o : null;
                case EX_Context c:
                    object? target = Eval(c.ObjectExpression);
                    if (measured.Add(c) && c.Offset != c.ContextExpression.GetSize(asset)) throw new ModException("Wrong skip size in a call.");
                    if (target != null) return Eval(c.ContextExpression, target);
                    NullCalls.Add(c.ContextExpression switch { EX_FinalFunction f => Full(f.StackNode), EX_InstanceVariable v => Field(v.Variable), _ => "?" });
                    return Skipped;
                case EX_CallMath c: return Call(Full(c.StackNode), null, c.Parameters);
                case EX_FinalFunction c: return Call(Full(c.StackNode), context ?? Self, c.Parameters);
                case EX_VirtualFunction c:
                    string owner = context is SimObject x ? x.Class : Self.Class;
                    return Call(owner + "." + c.VirtualFunctionName, context ?? Self, c.Parameters);
                default: throw new ModException($"The simulator does not know {e.GetType().Name}.");
            }
        }

        object? Store(KismetExpression target, object? value)
        {
            if (value is Missing)
            {
                object? old = Eval(target);
                value = old switch { bool => false, int => 0, float => 0f, byte => (byte)0, string => "", List<object?> => new List<object?>(), Dictionary<string, object?> d => d, _ => null };
            }
            value = Copy(value);
            switch (target)
            {
                case EX_LocalVariable v:
                    object? was = Local(Field(v.Variable));
                    if (was != null && value != null && was.GetType() != value.GetType()) throw new ModException($"{Field(v.Variable)} holds {was.GetType().Name}, but gets {value.GetType().Name}.");
                    return locals[Field(v.Variable)] = value;
                case EX_LocalOutVariable v: return locals[Field(v.Variable)] = value;
                case EX_InstanceVariable v: return Self.Fields[Field(v.Variable)] = value;
                case EX_StructMemberContext m: return ((Dictionary<string, object?>)Eval(m.StructExpression)!)[Field(m.StructMemberExpression)] = value;
                case EX_Context c:
                    if (Eval(c.ObjectExpression) is not SimObject o) { NullCalls.Add("write"); return null; }
                    return o.Fields[Field(((EX_InstanceVariable)c.ContextExpression).Variable)] = value;
                default: throw new ModException("Cannot store there.");
            }
        }

        object? Call(string function, object? target, KismetExpression[] parameters)
        {
            if (!known.TryGetValue(function, out GameFunction? f)) known[function] = f = GameApi.Function(function);
            string key = f.Class + "." + f.Name;
            if (parameters.Length != f.Args.Length) throw new ModException($"{key} got {parameters.Length} values instead of {f.Args.Length}.");
            object?[] args = parameters.Select(p => Eval(p)).ToArray();
            bool list = f.Class == "KismetArrayLibrary";
            if (!list && !f.Class.StartsWith("Kismet")) Calls.Add(key);
            if (!functions.TryGetValue(key, out var run)) throw new ModException($"Tell the simulator what {f} does: sim.On(\"{key}\", c => ...)");
            var before = args.ToArray();
            object? result = run(new CallInfo(target, args));
            for (int i = 0; i < args.Length; i++) if (f.Args[i].Direction == "out" || list && !ReferenceEquals(before[i], args[i])) Store(parameters[i], args[i]);
            if (f.Return != null && result == null && Empty(new T(f.Return.Type)) is { } none) throw new ModException($"{key} has to return a {f.Return.Type}.");
            return result;
        }
    }

    sealed class Missing;
    static readonly Missing Skipped = new();

    string Field(KismetPropertyPointer p) { if (!fields.TryGetValue(p, out string? n)) fields[p] = n = p.New.Path[0].ToString(); return n; }
    Dictionary<string, object?> Fields(object target, KismetPropertyPointer p) =>
        target is SimObject o ? o.Fields.ContainsKey(Field(p)) ? o.Fields : throw new ModException($"{o} has no '{Field(p)}' in the simulator. Add it to its Fields.") : throw new ModException("Not an object.");

    void BuiltIn()
    {
        const string M = "KismetMathLibrary.", S = "KismetStringLibrary.", A = "KismetArrayLibrary.";
        void F(string n, Func<object?[], object?> f) => functions[n] = c => f(c.Args);
        static int I(object? o) => (int)o!; static float R(object? o) => (float)o!; static bool B(object? o) => (bool)o!; static string T(object? o) => (string)o!;
        static List<object?> L(object? o) => (List<object?>)o!;
        static Dictionary<string, object?> Vec(object? o) => (Dictionary<string, object?>)o!;
        static Dictionary<string, object?> Each(object? a, object? b, Func<float, float, float> f) => Vec(a).ToDictionary(e => e.Key, e => (object?)f(R(e.Value), b is float n ? n : R(Vec(b)[e.Key])));
        static bool Same(object? a, object? b) => a is SimObject { Class: "Class" } x && b is SimObject { Class: "Class" } y ? x.Name == y.Name : a is Dictionary<string, object?> d && b is Dictionary<string, object?> g ? d.All(e => Same(e.Value, g[e.Key])) : Equals(a, b);
        string Num(float f) => f.ToString("0.0#####", System.Globalization.CultureInfo.InvariantCulture);

        F(M + "Add_IntInt", a => I(a[0]) + I(a[1])); F(M + "Subtract_IntInt", a => I(a[0]) - I(a[1])); F(M + "Multiply_IntInt", a => I(a[0]) * I(a[1]));
        F(M + "Divide_IntInt", a => I(a[1]) == 0 ? 0 : I(a[0]) / I(a[1])); F(M + "Percent_IntInt", a => I(a[1]) == 0 ? 0 : I(a[0]) % I(a[1]));
        F(M + "Add_FloatFloat", a => R(a[0]) + R(a[1])); F(M + "Subtract_FloatFloat", a => R(a[0]) - R(a[1])); F(M + "Multiply_FloatFloat", a => R(a[0]) * R(a[1])); F(M + "Divide_FloatFloat", a => R(a[1]) == 0 ? 0f : R(a[0]) / R(a[1]));
        F(M + "Add_VectorVector", a => Each(a[0], a[1], (x, y) => x + y)); F(M + "Subtract_VectorVector", a => Each(a[0], a[1], (x, y) => x - y));
        F(M + "Multiply_VectorVector", a => Each(a[0], a[1], (x, y) => x * y)); F(M + "Multiply_VectorFloat", a => Each(a[0], a[1], (x, y) => x * y)); F(M + "Divide_VectorFloat", a => Each(a[0], a[1], (x, y) => x / y));
        foreach (string t in new[] { "IntInt", "FloatFloat" })
        {
            static int C(object? a, object? b) => ((IComparable)a!).CompareTo(b);
            F(M + "Greater_" + t, a => C(a[0], a[1]) > 0); F(M + "Less_" + t, a => C(a[0], a[1]) < 0); F(M + "GreaterEqual_" + t, a => C(a[0], a[1]) >= 0); F(M + "LessEqual_" + t, a => C(a[0], a[1]) <= 0);
        }
        foreach (string t in new[] { "IntInt", "FloatFloat", "BoolBool", "ByteByte", "NameName", "ClassClass", "ObjectObject" }) { F($"{M}EqualEqual_{t}", a => Same(a[0], a[1])); F($"{M}NotEqual_{t}", a => !Same(a[0], a[1])); }
        F(M + "BooleanAND", a => B(a[0]) && B(a[1])); F(M + "BooleanOR", a => B(a[0]) || B(a[1])); F(M + "Not_PreBool", a => !B(a[0]));
        F(M + "Conv_IntToFloat", a => (float)I(a[0])); F(M + "FTrunc", a => (int)R(a[0])); F(M + "MakeVector", a => Vector(R(a[0]), R(a[1]), R(a[2])));
        F(M + "Vector_Distance", a => MathF.Sqrt(Each(a[0], a[1], (x, y) => (x - y) * (x - y)).Values.Sum(R)));
        F(M + "MakeRotFromZX", a => EmptyStruct("Rotator")); F(M + "MakeTransform", a => { var t = EmptyStruct("Transform"); t["Translation"] = a[0]; t["Scale3D"] = a[2]; return t; });

        F(S + "Concat_StrStr", a => T(a[0]) + T(a[1])); F(S + "EqualEqual_StrStr", a => T(a[0]) == T(a[1])); F(S + "EqualEqual_StriStri", a => string.Equals(T(a[0]), T(a[1]), StringComparison.OrdinalIgnoreCase)); F(S + "NotEqual_StrStr", a => T(a[0]) != T(a[1]));
        F(S + "Conv_IntToString", a => I(a[0]).ToString()); F(S + "Conv_FloatToString", a => Num(R(a[0]))); F(S + "Conv_BoolToString", a => B(a[0]) ? "true" : "false"); F(S + "Conv_ByteToString", a => ((byte)a[0]!).ToString());
        F(S + "Conv_NameToString", a => a[0]); F(S + "Conv_StringToName", a => a[0]); F(S + "Conv_StringToInt", a => int.TryParse(T(a[0]), out int n) ? n : 0);
        F(S + "Conv_StringToFloat", a => float.TryParse(T(a[0]), System.Globalization.CultureInfo.InvariantCulture, out float n) ? n : 0f);
        F(S + "Conv_VectorToString", a => string.Join(" ", Vec(a[0]).Select(e => $"{e.Key}={R(e.Value).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}")));
        F(S + "StartsWith", a => T(a[0]).StartsWith(T(a[1]), Equals(a[2], (byte)0) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        F(S + "RightChop", a => T(a[0])[Math.Min(I(a[1]), T(a[0]).Length)..]); F(S + "Len", a => T(a[0]).Length); F(S + "Contains", a => T(a[0]).Contains(T(a[1]), B(a[2]) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        F("KismetTextLibrary.Conv_StringToText", a => a[0]); F("KismetTextLibrary.Conv_TextToString", a => a[0]);
        F("KismetSystemLibrary.IsValid", a => a[0] is SimObject { Destroyed: false }); F("KismetSystemLibrary.GetObjectName", a => (a[0] as SimObject)?.Name ?? "None"); F("KismetSystemLibrary.GetClassDisplayName", a => (a[0] as SimObject)?.Name ?? "None");

        // Lists are changed in place, as in the game
        F(A + "Array_Length", a => L(a[0]).Count); F(A + "Array_Clear", a => { L(a[0]).Clear(); return null; });
        F(A + "Array_Get", a => { int i = I(a[1]); a[2] = i >= 0 && i < L(a[0]).Count ? L(a[0])[i] : throw new ModException($"Position {i} is outside of the list."); return null; });
        F(A + "Array_Set", a => { int i = I(a[1]); if (i < 0 || i >= L(a[0]).Count) throw new ModException($"Position {i} is outside of the list."); L(a[0])[i] = Copy(a[2]); return null; });
        F(A + "Array_Add", a => { L(a[0]).Add(Copy(a[1])); return L(a[0]).Count - 1; }); F(A + "Array_Contains", a => L(a[0]).Any(x => Same(x, a[1])));
        F(A + "Array_Identical", a => L(a[0]).Count == L(a[1]).Count && L(a[0]).Zip(L(a[1])).All(p => Same(p.First, p.Second))); F(A + "Array_Append", a => { L(a[0]).AddRange(L(a[1]).ToList()); return null; });
        F(A + "Array_RemoveItem", a => L(a[0]).RemoveAll(x => Same(x, a[1])) > 0); F(A + "Array_Remove", a => { if (I(a[1]) < L(a[0]).Count) L(a[0]).RemoveAt(I(a[1])); return null; });
    }
}
