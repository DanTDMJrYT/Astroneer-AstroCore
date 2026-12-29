using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace AstroCore;

/// <summary>One cooked Blueprint class of a mod.</summary>
public sealed class ModAsset
{
    /// <summary>A small Blueprint of the game. Only its file format is used: everything in it is replaced.</summary>
    public const string Template = "Astro/Content/Exploration/ThrusterComponent";

    public string Path { get; }          // /Game/Mods/Author/Mod/Name
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    public string ClassName => Name + "_C";
    public string Parent { get; }        // the game class it is built on
    internal UAsset Asset { get; }
    readonly ClassExport cls;
    readonly int clsIndex;
    readonly NormalExport defaults;
    readonly Dictionary<string, T> state = new();

    internal ModAsset(string templateFile, string path, string parent, string[] events, float tickInterval)
    {
        Path = path; Parent = parent;
        Asset = new UAsset(templateFile, EngineVersion.VER_UE4_27);

        // GetSize decides where jumps land, so prove it on the real functions of the game before relying on it
        foreach (FunctionExport f in Asset.Exports.OfType<FunctionExport>())
        {
            long size = f.ScriptBytecode.Sum(e => (long)e.GetSize(Asset));
            if (size != f.ScriptBytecodeSize) throw new ModException($"Code sizes do not add up ({f.ObjectName}: {size}, should be {f.ScriptBytecodeSize}). Wrong UAssetAPI version?");
        }

        cls = Asset.Exports.OfType<ClassExport>().Single();
        defaults = (NormalExport)Asset.Exports.Single(e => e.ObjectName.ToString().StartsWith("Default__"));
        var pattern = Asset.Exports.OfType<FunctionExport>().Where(f => f.SuperIndex.Index != 0).ToDictionary(f => f.ObjectName.ToString());
        // Names point into the name list, so read them before it is cleared
        var parameters = pattern.ToDictionary(f => f.Key, f => f.Value.LoadedProperties.Where(p => p.PropertyFlags.HasFlag(EPropertyFlags.CPF_Parm))
            .Select(p => (Property: p, Name: p.Name.ToString(), Type: p.SerializedType.ToString())).ToArray());
        Asset.Imports.Clear();
        Asset.ClearNameIndexList();
        Asset.Exports.Clear();
        foreach (string n in new[] { "None", "StructProperty", "BoolProperty", "FloatProperty" }) Name_(n); // used by the file format itself

        var functions = events.Select(e => pattern[e]).ToList();
        Asset.Exports.AddRange(functions);
        Asset.Exports.Add(cls);
        Asset.Exports.Add(defaults);
        clsIndex = functions.Count + 1;
        Asset.DependsMap = Asset.Exports.Select(_ => Array.Empty<int>()).ToList();
        Asset.PackageGuid = Guid.NewGuid();

        FPackageIndex Index(int i) => new(i);
        FPackageIndex parentClass = Native("CoreUObject", "Class", parent), blueprint = Native("CoreUObject", "Class", "BlueprintGeneratedClass", "Engine");
        FPackageIndex parentDefaults = Import("/Script/" + PackageOf(parent), parent, Package("/Script/" + PackageOf(parent)), "Default__" + parent);

        foreach (string name in events)
        {
            FunctionExport f = pattern[name];
            f.ObjectName = Name_(name);
            FPackageIndex super = Import("/Script/CoreUObject", "Function", parentClass, name);
            f.OuterIndex = Index(clsIndex);
            f.ClassIndex = Native("CoreUObject", "Class", "Function");
            f.TemplateIndex = Import("/Script/CoreUObject", "Function", Package("/Script/CoreUObject"), "Default__Function");
            f.SuperIndex = super; f.SuperStruct = super;
            f.LoadedProperties = parameters[name].Select(p => Rename(p.Property, p.Name, p.Type)).ToArray();
            f.FunctionFlags |= EFunctionFlags.FUNC_HasDefaults; // without it, text and struct variables would start as raw zeros
            f.ScriptBytecode = [];
            Depends(f, [super], [], [], [Index(clsIndex), super]);
        }

        cls.ObjectName = Name_(ClassName);
        cls.ClassIndex = blueprint;
        cls.SuperIndex = parentClass; cls.SuperStruct = parentClass;
        cls.TemplateIndex = Import("/Script/Engine", "BlueprintGeneratedClass", Package("/Script/Engine"), "Default__BlueprintGeneratedClass");
        cls.ClassWithin = Native("CoreUObject", "Class", "Object");
        cls.ClassConfigName = Name_("Engine");
        cls.ClassDefaultObject = Index(clsIndex + 1);
        if (!GameApi.IsA(parent, "ActorComponent"))
            cls.ClassFlags &= ~(EClassFlags.CLASS_Config | EClassFlags.CLASS_DefaultToInstanced | EClassFlags.CLASS_HasInstancedReference);
        cls.Data.Clear();
        cls.LoadedProperties = [];
        cls.FuncMap.Clear();
        for (int i = 0; i < functions.Count; i++) cls.FuncMap.Add(functions[i].ObjectName, Index(i + 1));
        cls.Children = functions.Select((_, i) => Index(i + 1)).Reverse().ToArray();
        Depends(cls, [parentClass, parentDefaults], functions.Select((_, i) => Index(i + 1)).ToArray(), [blueprint, cls.TemplateIndex], [parentClass]);

        defaults.ObjectName = Name_("Default__" + ClassName);
        defaults.ClassIndex = Index(clsIndex);
        defaults.TemplateIndex = parentDefaults;
        defaults.Data.Clear();
        Depends(defaults, [], [], [Index(clsIndex), parentDefaults], []);
        if (events.Contains("ReceiveTick"))
        {
            defaults.Data.Add(new StructPropertyData(Name_("PrimaryComponentTick"), Name_("ActorComponentTickFunction"))
            {
                Value = [new BoolPropertyData(Name_("bCanEverTick")) { Value = true }, new BoolPropertyData(Name_("bStartWithTickEnabled")) { Value = true },
                         new FloatPropertyData(Name_("TickInterval")) { Value = tickInterval }],
            });
            defaults.Data.Add(new BoolPropertyData(Name_("bAutoActivate")) { Value = true });
        }
    }

    static void Depends(Export e, FPackageIndex[] serializedFirst, FPackageIndex[] createdFirst, FPackageIndex[] serializedBeforeCreate, FPackageIndex[] createdBeforeCreate)
    {
        e.SerializationBeforeSerializationDependencies = serializedFirst.ToList();
        e.CreateBeforeSerializationDependencies = createdFirst.ToList();
        e.SerializationBeforeCreateDependencies = serializedBeforeCreate.ToList();
        e.CreateBeforeCreateDependencies = createdBeforeCreate.ToList();
    }

    FProperty Rename(FProperty p, string name, string type)
    {
        p.Name = Name_(name); p.SerializedType = Name_(type); p.RepNotifyFunc = Name_("None");
        return p;
    }

    // ---- References to the game ----

    internal FName Name_(string s) => FName.FromString(Asset, s);

    static string PackageOf(string type) => GameApi.Type(type).Package["/Script/".Length..];

    FPackageIndex Import(string classPackage, string className, FPackageIndex outer, string name)
    {
        int i = Asset.Imports.FindIndex(m => m.ObjectName.ToString() == name && m.ClassName.ToString() == className && m.OuterIndex.Index == outer.Index);
        if (i < 0)
        {
            Asset.Imports.Add(new Import(Name_(classPackage), Name_(className), outer, Name_(name), false));
            i = Asset.Imports.Count - 1;
        }
        return new FPackageIndex(-(i + 1));
    }
    FPackageIndex Package(string path) => Import("/Script/CoreUObject", "Package", new FPackageIndex(0), path);
    FPackageIndex Native(string metaPackage, string meta, string name, string? package = null) => Import("/Script/" + metaPackage, meta, Package("/Script/" + (package ?? PackageOf(name))), name);

    // Objects a function uses have to be loaded before it
    static FPackageIndex Used(Export by, FPackageIndex i)
    {
        if (by.CreateBeforeSerializationDependencies.All(d => d.Index != i.Index)) by.CreateBeforeSerializationDependencies.Add(i);
        return i;
    }

    internal FPackageIndex ClassIndex(string name, Export by)
    {
        if (!name.StartsWith('/')) return Used(by, Native("CoreUObject", GameApi.Type(name).IsStruct ? "ScriptStruct" : "Class", name));
        return Used(by, Import("/Script/Engine", "BlueprintGeneratedClass", Package(name), name[(name.LastIndexOf('/') + 1)..] + "_C"));
    }
    internal FPackageIndex AssetIndex(string path, string cls, Export by) => Used(by, Import("/Script/" + PackageOf(cls), cls, Package(path), path[(path.LastIndexOf('/') + 1)..]));
    internal FPackageIndex DefaultsIndex(string path, Export by) { string n = path[(path.LastIndexOf('/') + 1)..]; return Used(by, Import(path, n + "_C", Package(path), $"Default__{n}_C")); }
    internal FPackageIndex StructIndex(string name, Export by) => Used(by, Native("CoreUObject", "ScriptStruct", name));
    internal FPackageIndex FunctionIndex(GameFunction f, Export by) => Used(by, Import("/Script/CoreUObject", "Function", ClassIndex(f.Class, by), f.Name));
    internal FPackageIndex DefaultObject(string name, Export by) => Used(by, Import("/Script/" + PackageOf(name), name, Package("/Script/" + PackageOf(name)), "Default__" + name));
    internal KismetPropertyPointer Pointer(string name, int owner) => new(new FFieldPath([Name_(name)], new FPackageIndex(owner)));

    // ---- Variables ----

    internal FProperty Property(string name, T type, EPropertyFlags flags, Export by)
    {
        FProperty Init(FProperty p, string serialized, int size)
        {
            p.ArrayDim = EArrayDim.TArray; p.ElementSize = size; p.PropertyFlags = flags; p.RepNotifyFunc = Name_("None");
            p.SerializedType = Name_(serialized); p.Name = Name_(name); p.Flags = EObjectFlags.RF_Public;
            return p;
        }
        return type.Kind switch
        {
            "bool" => Init(new FBoolProperty { FieldSize = 1, ByteOffset = 0, ByteMask = 1, FieldMask = 255, NativeBool = true, Value = true }, "BoolProperty", 1),
            "int" => Init(new FGenericProperty(), "IntProperty", 4),
            "float" => Init(new FGenericProperty(), "FloatProperty", 4),
            "name" => Init(new FGenericProperty(), "NameProperty", 8),
            "str" => Init(new FGenericProperty(), "StrProperty", 16),
            "text" => Init(new FGenericProperty(), "TextProperty", 24),
            "byte" or "enum" => Init(new FByteProperty { Enum = new FPackageIndex(0) }, "ByteProperty", 1),
            "obj" => Init(new FObjectProperty { PropertyClass = ClassIndex(type.Of, by) }, "ObjectProperty", 8),
            "class" => Init(new FClassProperty { PropertyClass = ClassIndex("Class", by), MetaClass = ClassIndex(type.Of, by) }, "ClassProperty", 8),
            "struct" => Init(new FStructProperty { Struct = StructIndex(type.Of, by) }, "StructProperty", GameApi.Type(type.Of).Size),
            "array" => Init(new FArrayProperty { Inner = Property(name, type.Element, EPropertyFlags.CPF_None, by) }, "ArrayProperty", 16),
            _ => throw new ModException($"Variables of type {type} are not supported."),
        };
    }

    internal KismetPropertyPointer State(string name, T type, Export by)
    {
        if (!state.TryGetValue(name, out T? known)) AddField(name, type, EPropertyFlags.CPF_Transient | EPropertyFlags.CPF_DuplicateTransient);
        else if (known != type) throw new ModException($"'{name}' is {known}, not {type}.");
        return Pointer(name, clsIndex);
    }

    internal void AddField(string name, T type, EPropertyFlags flags)
    {
        if (GameApi.Type(Parent) is var _ && HasField(name)) throw new ModException($"{Parent} already has a variable '{name}'.");
        state.Add(name, type);
        cls.LoadedProperties = cls.LoadedProperties.Append(Property(name, type, flags, cls)).ToArray();
    }
    bool HasField(string name) { try { GameApi.Field(Parent, name); return true; } catch (ModException) { return false; } }

    public IReadOnlyDictionary<string, T> Fields => state;

    /// <summary>Writes one of its events, for example "ReceiveBeginPlay" or "ReceiveTick".</summary>
    internal void Write(string name, Action<Script> body)
    {
        var s = new Script(this, Asset.Exports.OfType<FunctionExport>().Single(f => f.ObjectName.ToString() == name));
        body(s);
        s.Finish();
    }

    /// <summary>
    /// Adds "OnPreviewKeyDown" to a widget: it sees every key before the parts of the window do. The body gets the key and returns
    /// true if nothing else may see that key.
    /// </summary>
    internal void WriteKeys(Func<Script, V, V> body)
    {
        const string name = "OnPreviewKeyDown";
        GameFunction f = GameApi.Function("UserWidget." + name);
        // Any small function of the game has the right format. Everything in it is replaced.
        var other = new UAsset(Mod.GameFile(Template), EngineVersion.VER_UE4_27).Exports.OfType<FunctionExport>().First(x => x.SuperIndex.Index != 0);
        other.Asset = Asset;
        FPackageIndex parent = Native("CoreUObject", "Class", Parent), super = Import("/Script/CoreUObject", "Function", parent, name);
        other.ObjectName = Name_(name);
        other.OuterIndex = new(clsIndex);
        other.ClassIndex = Native("CoreUObject", "Class", "Function");
        other.TemplateIndex = Import("/Script/CoreUObject", "Function", Package("/Script/CoreUObject"), "Default__Function");
        other.SuperIndex = super; other.SuperStruct = super;
        other.FunctionFlags = EFunctionFlags.FUNC_Event | EFunctionFlags.FUNC_Public | EFunctionFlags.FUNC_BlueprintEvent | EFunctionFlags.FUNC_HasOutParms | EFunctionFlags.FUNC_HasDefaults;
        other.ScriptBytecode = [];
        Depends(other, [super], [], [], [new(clsIndex), super]);
        // The same order as in the game: it hands them over as one block of memory
        other.LoadedProperties = f.Args.Select(p => Property(p.Name, new T(p.Type), EPropertyFlags.CPF_Parm, other))
            .Append(Property("ReturnValue", new T(f.Return!.Type), EPropertyFlags.CPF_Parm | EPropertyFlags.CPF_OutParm | EPropertyFlags.CPF_ReturnParm, other)).ToArray();
        Asset.Exports.Add(other);
        Asset.DependsMap.Add([]);
        FPackageIndex me = new(Asset.Exports.Count);
        cls.FuncMap.Add(other.ObjectName, me);
        cls.Children = [me, .. cls.Children];
        cls.CreateBeforeSerializationDependencies.Add(me);
        Write(name, s =>
        {
            V key = s.Call("KismetInputLibrary.GetKey", s.Parameter("InKeyEvent", new T("struct:KeyEvent")));
            V mine = body(s, key);
            s.If(mine, () => s.ReturnValue(s.Call("WidgetBlueprintLibrary.Handled")));
            s.ReturnValue(s.Call("WidgetBlueprintLibrary.Unhandled"));
        });
    }

    internal string Save(string stage)
    {
        string file = System.IO.Path.Combine(stage, "Astro/Content" + Path["/Game".Length..] + ".uasset");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        Asset.Generations = [new FGenerationInfo(Asset.Exports.Count, Asset.GetNameMapIndexList().Count)];
        Asset.Write(file);
        return file;
    }
}
