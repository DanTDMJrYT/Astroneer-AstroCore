using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace AstroCore;

/// <summary>A mod's own version of a Blueprint of the game. It works like the original until you change something, and the original stays as it is.</summary>
public sealed class ItemCopy
{
    public string Path { get; }
    /// <summary>The whole file, for changes that have no method here.</summary>
    public UAsset Asset { get; }

    internal ItemCopy(string file, string original, string path)
    {
        Path = path;
        Asset = new UAsset(file, EngineVersion.VER_UE4_27);
        string old = original[(original.LastIndexOf('/') + 1)..], name = path[(path.LastIndexOf('/') + 1)..];
        var renamed = new Dictionary<string, string> { [original] = path, [old + "_C"] = name + "_C", [$"Default__{old}_C"] = $"Default__{name}_C", ["ExecuteUbergraph_" + old] = "ExecuteUbergraph_" + name };
        var names = Asset.GetNameMapIndexList();
        for (int i = 0; i < names.Count; i++)
            if (names[i].Value is string s && renamed.TryGetValue(s, out string? to)) Asset.SetNameReference(i, FString.FromString(to));
        // UAssetAPI still finds the new names under the old ones. Without this, a copy could not use the original: it would get itself.
        FString[] all = [.. Asset.GetNameMapIndexList()];
        Asset.ClearNameIndexList();
        foreach (FString n in all) Asset.AddNameReference(n, true);
        if (Asset.Exports.OfType<ClassExport>().Single().ObjectName.ToString() != name + "_C") throw new ModException($"{original} could not be renamed.");
        Asset.PackageGuid = Guid.NewGuid();
    }

    static string? NameOf(PropertyData p) => p.Name.ToString();
    FName Name(string s) => FName.FromString(Asset, s);

    /// <summary>A part of the item, for example "ChildSlot1" or "Root".</summary>
    public NormalExport Part(string name) => Asset.Exports.OfType<NormalExport>().FirstOrDefault(e => e.ObjectName.ToString() == name + "_GEN_VARIABLE")
        ?? Asset.Exports.OfType<NormalExport>().FirstOrDefault(e => e.ObjectName.ToString() == name) ?? throw new ModException($"{Path} has no part '{name}'.");

    void Put(NormalExport part, string field, string type, PropertyData value)
    {
        part.Data.RemoveAll(p => NameOf(p) == field);
        part.Data.Add(new StructPropertyData(Name(field), Name(type)) { Value = [value] });
        Name("StructProperty");
    }
    /// <summary>Where a part sits on the item, in centimetres: forward, right, up.</summary>
    public void Move(string part, float x, float y, float z) => Put(Part(part), "RelativeLocation", "Vector", new VectorPropertyData(Name("RelativeLocation")) { Value = new FVector(x, y, z) });
    /// <summary>How a part is turned, in degrees.</summary>
    public void Turn(string part, float pitch, float yaw, float roll) => Put(Part(part), "RelativeRotation", "Rotator", new RotatorPropertyData(Name("RelativeRotation")) { Value = new FRotator(pitch, yaw, roll) });
    /// <summary>How big a part is. Items in a slot get the size of the slot.</summary>
    public void Resize(string part, float size) => Put(Part(part), "RelativeScale3D", "Vector", new VectorPropertyData(Name("RelativeScale3D")) { Value = new FVector(size, size, size) });

    FPackageIndex Import(string path, string cls, string module)
    {
        FPackageIndex Add(string package, string type, FPackageIndex outer, string name)
        {
            Asset.Imports.Add(new Import(Name(package), Name(type), outer, Name(name), false));
            return new FPackageIndex(-Asset.Imports.Count);
        }
        return Add(module, cls, Add("/Script/CoreUObject", "Package", new FPackageIndex(0), path), path[(path.LastIndexOf('/') + 1)..]);
    }

    /// <summary>Gives a copied item type its own row in the research catalog, instead of being a variant in the row of another item.
    /// The tab is one of the game's files in /Game/Items/ItemTypes/CatalogCategories. Take a row number that no other item of the tab has.</summary>
    public void SetCatalogRow(string tab, int row)
    {
        NormalExport e = Asset.Exports.OfType<NormalExport>().Single(x => x.GetExportClassType().ToString() == "ItemCatalogData");
        e.Data.RemoveAll(p => NameOf(p) is "BaseItemType" or "bIsBaseItem" or "Category" or "CategorySequenceNumber" or "VariationSequenceNumber");
        FPackageIndex category = Import("/Game/Items/ItemTypes/CatalogCategories/" + tab, "ItemCatalogCategoryDefinition", "/Script/Astro");
        e.Data.Add(new ObjectPropertyData(Name("Category")) { Value = category });
        e.Data.Add(new IntPropertyData(Name("CategorySequenceNumber")) { Value = row });
        e.Data.Add(new IntPropertyData(Name("VariationSequenceNumber")) { Value = 1 });
        e.CreateBeforeSerializationDependencies.Add(category);
        Name("ObjectProperty"); Name("IntProperty");
    }

    /// <summary>Another model, for example SetModel("Root", "/Game/DroneTestModel").</summary>
    public void SetModel(string part, string mesh)
    {
        FPackageIndex model = Import(mesh, "StaticMesh", "/Script/Engine");
        NormalExport e = Part(part);
        var p = e.Data.OfType<ObjectPropertyData>().FirstOrDefault(p => NameOf(p) == "StaticMesh") ?? throw new ModException($"'{part}' has no model.");
        p.Value = model;
        e.CreateBeforeSerializationDependencies.Add(model);
    }

    /// <summary>Lets everything that points to one file of the game point to another one, for example to your own item type or another resource.</summary>
    public void Replace(string package, string with)
    {
        string name = with[(with.LastIndexOf('/') + 1)..];
        int at = Asset.Imports.FindIndex(i => i.ClassName.ToString() == "Package" && i.ObjectName.ToString() == package);
        if (at < 0) throw new ModException($"{Path} does not use {package}.");
        Asset.Imports[at].ObjectName = Name(with);
        foreach (Import i in Asset.Imports)
        {
            if (i.OuterIndex.Index == -at - 1) i.ObjectName = Name(i.ObjectName.ToString().StartsWith("Default__") ? $"Default__{name}_C" : i.ObjectName.ToString().EndsWith("_C") ? name + "_C" : name);
            if (i.ClassPackage.ToString() == package) { i.ClassPackage = Name(with); i.ClassName = Name(name + "_C"); }
        }
    }

    /// <summary>A setting of the item itself: text, number or yes/no. Give the part to change a setting of a part.</summary>
    public void Set(string field, object value, string? part = null)
    {
        NormalExport e = part is null ? Asset.Exports.OfType<NormalExport>().Single(x => x.ObjectName.ToString().StartsWith("Default__")) : Part(part);
        e.Data.RemoveAll(p => NameOf(p) == field);
        Name(value switch { string => "TextProperty", bool => "BoolProperty", int => "IntProperty", _ => "FloatProperty" });
        e.Data.Add(value switch
        {
            string s => new TextPropertyData(Name(field)) { HistoryType = TextHistoryType.None, CultureInvariantString = FString.FromString(s) },
            bool b => new BoolPropertyData(Name(field)) { Value = b },
            int i => new IntPropertyData(Name(field)) { Value = i },
            float f => new FloatPropertyData(Name(field)) { Value = f },
            _ => throw new ModException($"'{field}': only text, whole numbers, floats and yes/no can be set."),
        });
    }

    /// <summary>Takes parts out. Parts attached to them must be taken out as well.</summary>
    public void Remove(params string[] parts)
    {
        var nodes = Asset.Exports.OfType<NormalExport>().Where(e => e.ObjectName.ToString().StartsWith("SCS_Node")).ToList();
        foreach (string name in parts)
        {
            NormalExport node = nodes.FirstOrDefault(n => n.Data.OfType<NamePropertyData>().Any(p => NameOf(p) == "InternalVariableName" && p.Value.ToString() == name)) ?? throw new ModException($"{Path} has no removable part '{name}'.");
            if (node.Data.OfType<ArrayPropertyData>().Any(p => NameOf(p) == "ChildNodes" && p.Value.Length > 0)) throw new ModException($"'{name}' has other parts attached to it.");
            int index = Asset.Exports.IndexOf(node) + 1, found = 0;
            foreach (var list in Asset.Exports.OfType<NormalExport>().SelectMany(e => e.Data.OfType<ArrayPropertyData>()).Where(p => NameOf(p) is "ChildNodes" or "RootNodes" or "AllNodes"))
            {
                int before = list.Value.Length;
                list.Value = list.Value.Where(v => ((ObjectPropertyData)v).Value.Index != index).ToArray();
                found += before - list.Value.Length;
            }
            if (found != 2) throw new ModException($"'{name}' was found in {found} lists instead of 2.");
        }
    }

    internal void Save(string stage)
    {
        string file = System.IO.Path.Combine(stage, "Astro/Content" + Path["/Game".Length..] + ".uasset");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        Asset.Write(file);
    }
}
