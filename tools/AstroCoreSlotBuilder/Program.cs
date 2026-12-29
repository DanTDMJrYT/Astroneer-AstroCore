using System.Security.Cryptography;
using System.Text;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

// Builds AstroCore's cooked slot assets from the vanilla XL slot.
if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: AstroCoreSlotBuilder <vanilla XLChassisSlot_Extended.uasset> <vanilla Socket_T4.uasset> <out AstroCoreXXLSlot.uasset>");
    return 1;
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
BuildXXLSlot(args[0], args[2]);
SocketMesh.Write(args[1], Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, SocketMesh.Name + ".uasset"));
return VerifyXXLSlot(args[2]) ? 0 : 1;

// XXL slot (SlotTier 5): twice the size of an XL slot. Astroneer slots are binary trees where every tier holds two of the tier
// below. This takes the XL slot's tree, copies it (suffix "B") and puts both under two new XL-sized halves. So the slot takes
// one XXL item, two XL items, or anything smaller. The first half (used first) is at local +Y.
static void BuildXXLSlot(string inPath, string outPath)
{
    UAsset asset = new UAsset(inPath, EngineVersion.VER_UE4_27);
    RenameSlotClass(asset, "AstroCoreXXLSlot");

    // Half the height of an XL slot, in slot units (world size = this * the slot component's scale)
    const float HalfY = 192f;

    ClassExport classExport = asset.Exports.OfType<ClassExport>().Single();
    int classIdx = FindExportIndex(asset, classExport);
    NormalExport cdo = FindExportByName(asset, "Default__AstroCoreXXLSlot_C");
    cdo.Data.OfType<IntPropertyData>().Single(p => p.Name.ToString() == "SlotTier").Value = 5;

    VectorPropertyData Vec(NormalExport e, string prop) => e.Data.OfType<StructPropertyData>()
        .Single(p => p.Name.ToString() == prop).Value.OfType<VectorPropertyData>().Single();
    void Shift(NormalExport e, float dy)
    {
        VectorPropertyData v = Vec(e, "RelativeLocation");
        v.Value = new FVector(v.Value.X, v.Value.Y + dy, v.Value.Z);
    }

    // Click/hover box: as tall as both halves together
    VectorPropertyData box = Vec(FindExportByName(asset, "Collision_GEN_VARIABLE"), "RelativeScale3D");
    box.Value = new FVector(box.Value.X, box.Value.Y + HalfY / 32f, box.Value.Z); // a BoxComponent is 32 units per side

    // Our own socket mesh (SocketMesh.cs), with its back where the vanilla XL socket's back is
    RenameImport("/Game/Models/Sockets/Socket_T4", "/Game/AstroCore/Slots/" + SocketMesh.Name);
    RenameImport("Socket_T4", SocketMesh.Name);
    NormalExport mesh = FindExportByName(asset, "Visible Mesh_GEN_VARIABLE");
    Vec(mesh, "RelativeLocation").Value = new FVector(0f, 0f, -19.3f);
    mesh.Data.RemoveAll(p => p.Name.ToString() == "RelativeRotation");

    void RenameImport(string from, string to)
    {
        var hits = asset.Imports.Where(i => i.ObjectName.ToString() == from).ToList();
        if (hits.Count != 1) throw new Exception($"Expected one import named {from}, found {hits.Count}");
        hits[0].ObjectName = FName.FromString(asset, to);
    }

    NormalExport scsRoot = asset.Exports.OfType<NormalExport>().Single(e => e.ObjectName.ToString().StartsWith("SimpleConstructionScript"));
    var classProps = classExport.LoadedProperties.ToList();
    FObjectProperty subslotVar = classProps.OfType<FObjectProperty>().Single(p => p.Name.ToString() == "Subslot 1");
    string CopyName(string var) => "SubslotB" + var["Subslot".Length..];

    var oldScs = asset.Exports.OfType<NormalExport>()
        .Where(e => e.ObjectName.ToString().StartsWith("SCS_Node_"))
        .Select(e => (Node: e, Var: e.Data.OfType<NamePropertyData>().Single(p => p.Name.ToString() == "InternalVariableName").Value.ToString()))
        .Where(x => x.Var.StartsWith("Subslot ")).ToList();
    if (oldScs.Count != 14) throw new Exception($"Expected 14 subslots in the XL slot, found {oldScs.Count}");
    var remap = new Dictionary<int, int>(); // export index of an original component or node -> its copy

    NormalExport AddComponent(NormalExport srcNode, string newVar, string nodeName)
    {
        ObjectPropertyData tpl = srcNode.Data.OfType<ObjectPropertyData>().Single(p => p.Name.ToString() == "ComponentTemplate");
        int oldTpl = tpl.Value.Index;
        NormalExport comp = CloneNormalExport(asset, (NormalExport)asset.Exports[oldTpl - 1], newVar + "_GEN_VARIABLE");
        asset.Exports.Add(comp);
        int compIdx = asset.Exports.Count;
        NormalExport node = CloneNormalExport(asset, srcNode, nodeName);
        asset.Exports.Add(node);
        int nodeIdx = asset.Exports.Count;
        remap[oldTpl] = compIdx;
        remap[FindExportIndex(asset, srcNode)] = nodeIdx;
        node.Data.OfType<ObjectPropertyData>().Single(p => p.Name.ToString() == "ComponentTemplate").Value = new FPackageIndex(compIdx);
        node.Data.OfType<NamePropertyData>().Single(p => p.Name.ToString() == "InternalVariableName").Value = FName.FromString(asset, newVar);
        node.Data.OfType<StructPropertyData>().Single(p => p.Name.ToString() == "VariableGuid").Value.OfType<GuidPropertyData>().Single().Value
            = DeterministicGuid("AstroCoreXXLSlot:" + newVar);
        AppendObjectToArrayProp(scsRoot, "AllNodes", nodeIdx);
        if (node.Data.Any(p => p.Name.ToString() == "bIsParentComponentNative")) AppendObjectToArrayProp(scsRoot, "RootNodes", nodeIdx);
        cdo.SerializationBeforeSerializationDependencies.Add(new FPackageIndex(nodeIdx));
        cdo.SerializationBeforeSerializationDependencies.Add(new FPackageIndex(compIdx));
        classProps.Add(CloneObjectProperty(asset, subslotVar, newVar));
        return comp;
    }

    // 1. The two halves themselves (XL-sized subslots)
    NormalExport half1Node = oldScs.Single(x => x.Var == "Subslot 1").Node;
    foreach (var (name, dy) in new[] { ("Subslot Half 1", HalfY), ("Subslot Half 2", -HalfY) })
    {
        NormalExport comp = AddComponent(half1Node, name, "SCS_Node_AstroCore_" + name.Replace(" ", "_"));
        Vec(comp, "RelativeLocation").Value = new FVector(0f, dy, 0f);
        comp.Data.RemoveAll(p => p.Name.ToString() == "RelativeRotation");
        var node = (NormalExport)asset.Exports[^1];
        foreach (int child in node.Data.OfType<ArrayPropertyData>().Single(p => p.Name.ToString() == "ChildNodes").Value
                     .Cast<ObjectPropertyData>().Select(c => c.Value.Index).ToList())
            node.CreateBeforeSerializationDependencies.RemoveAll(d => d.Index == child);
        node.Data.RemoveAll(p => p.Name.ToString() == "ChildNodes");
    }
    FixNodeDependencies(asset.Exports.Count - 3, 2);

    // 2. A copy of the XL tree
    remap.Clear();
    int firstCopy = asset.Exports.Count;
    foreach (var (node, var) in oldScs) AddComponent(node, CopyName(var), "SCS_Node_AstroCore_" + CopyName(var).Replace(" ", "_"));
    FixNodeDependencies(firstCopy + 1, 14);
    foreach (int i in Enumerable.Range(0, 14).Select(k => firstCopy + 2 * k + 1))
    {
        ArrayPropertyData? kids = ((NormalExport)asset.Exports[i]).Data.OfType<ArrayPropertyData>().FirstOrDefault(p => p.Name.ToString() == "ChildNodes");
        foreach (ObjectPropertyData kid in kids?.Value.Cast<ObjectPropertyData>() ?? []) kid.Value = new FPackageIndex(remap[kid.Value.Index]);
    }

    // Copied nodes still depend on the originals' components and children: point them at the copies
    void FixNodeDependencies(int firstNode, int count)
    {
        for (int k = 0; k < count; k++)
        {
            var node = (NormalExport)asset.Exports[firstNode + 2 * k];
            int ownComp = firstNode + 2 * k; // 1-based index of the component exported right before the node
            for (int d = 0; d < node.CreateBeforeSerializationDependencies.Count; d++)
            {
                int dep = node.CreateBeforeSerializationDependencies[d].Index;
                if (!remap.ContainsKey(dep)) continue;
                bool isComp = !asset.Exports[dep - 1].ObjectName.ToString().StartsWith("SCS_Node_");
                node.CreateBeforeSerializationDependencies[d] = new FPackageIndex(isComp ? ownComp : remap[dep]);
            }
        }
    }

    // 3. Attach each XL tree to its half. The game builds its subslot table from the ATTACHED components, not from the
    //    MakeSubslot calls: it walks down from the slot's root and only counts components with "Subslot" in their name.
    //    The number of levels is log2(entries + 1), so a tier 5 slot must have exactly 31 entries (1 + 2 + 4 + 8 + 16).
    foreach (var (half, prefix) in new[] { ("Subslot Half 1", "Subslot "), ("Subslot Half 2", "SubslotB ") })
    {
        NormalExport halfNode = FindScsNode(half);
        foreach (string n in new[] { "1", "2" })
        {
            NormalExport child = FindScsNode(prefix + n);
            int childIdx = FindExportIndex(asset, child);
            RemoveObjectFromArrayProp(scsRoot, "RootNodes", childIdx);
            child.Data.RemoveAll(p => p.Name.ToString() is "bIsParentComponentNative" or "ParentComponentOrVariableName" or "ParentComponentOwnerClassName");
            AppendChildNode(halfNode, childIdx);
        }
    }

    NormalExport FindScsNode(string var) => asset.Exports.OfType<NormalExport>().Single(e => e.ObjectName.ToString().StartsWith("SCS_Node_")
        && e.Data.OfType<NamePropertyData>().Any(p => p.Name.ToString() == "InternalVariableName" && p.Value.ToString() == var));
    void RemoveObjectFromArrayProp(NormalExport e, string prop, int idx)
    {
        ArrayPropertyData arr = e.Data.OfType<ArrayPropertyData>().Single(p => p.Name.ToString() == prop);
        int before = arr.Value.Length;
        arr.Value = arr.Value.Where(v => ((ObjectPropertyData)v).Value.Index != idx).ToArray();
        if (arr.Value.Length != before - 1) throw new Exception($"{prop}: expected to remove export {idx} once");
    }
    void AppendChildNode(NormalExport parent, int childIdx)
    {
        ArrayPropertyData? kids = parent.Data.OfType<ArrayPropertyData>().FirstOrDefault(p => p.Name.ToString() == "ChildNodes");
        if (kids == null)
        {
            kids = new ArrayPropertyData(FName.FromString(asset, "ChildNodes")) { ArrayType = FName.FromString(asset, "ObjectProperty"), Value = [] };
            int at = parent.Data.FindIndex(p => p.Name.ToString() == "InternalVariableName");
            parent.Data.Insert(at < 0 ? parent.Data.Count : at, kids);
        }
        kids.Value = kids.Value.Append(new ObjectPropertyData(FName.FromString(asset, kids.Value.Length.ToString())) { Value = new FPackageIndex(childIdx) }).ToArray();
        parent.CreateBeforeSerializationDependencies.Add(new FPackageIndex(childIdx));
    }

    // 4. Construction script: build the tree twice, then join the halves
    FunctionExport ucs = asset.Exports.OfType<FunctionExport>().Single(e => e.ObjectName.ToString() == "UserConstructionScript");
    int ucsIdx = FindExportIndex(asset, ucs);
    KismetPropertyPointer Ptr(string name, int owner) => new(new FFieldPath(new[] { FName.FromString(asset, name) }, new FPackageIndex(owner)));
    EX_LocalVariable Local(string name) => new() { Variable = Ptr(name, ucsIdx) };
    EX_InstanceVariable Member(string name) => new() { Variable = Ptr(name, classIdx) };
    string NameOf(KismetPropertyPointer v) => v.New.Path[0].ToString();

    KismetExpression Copy(KismetExpression e) => e switch
    {
        EX_LocalVariable v => Local(NameOf(v.Variable) + "_B"),
        EX_InstanceVariable v => Member(CopyName(NameOf(v.Variable))),
        EX_Self => new EX_Self(),
        EX_SetArray a => new EX_SetArray { AssigningProperty = Copy(a.AssigningProperty), Elements = a.Elements.Select(Copy).ToArray() },
        EX_LetObj l => new EX_LetObj { VariableExpression = Copy(l.VariableExpression), AssignmentExpression = Copy(l.AssignmentExpression) },
        EX_CallMath c => new EX_CallMath { StackNode = new FPackageIndex(c.StackNode.Index), Parameters = c.Parameters.Select(Copy).ToArray() },
        _ => throw new Exception("Unexpected expression in the XL slot's construction script: " + e.GetType().Name)
    };

    var code = ucs.ScriptBytecode.ToList();
    int assign = code.FindIndex(e => e is EX_LetObj { VariableExpression: EX_InstanceVariable });
    var assignRoot = (EX_LetObj)code[assign];                                            // SubSlot = <root of the XL tree>
    string rootVar = NameOf(((EX_LocalVariable)assignRoot.AssignmentExpression).Variable);
    var body = code.Take(assign).ToList();
    var makeRoot = (EX_LetObj)body.Last();                                               // <root> = MakeSubslot(self, comps, children)
    var makeCall = (EX_CallMath)makeRoot.AssignmentExpression;
    string compsVar = NameOf(((EX_LocalVariable)makeCall.Parameters[1]).Variable);
    string kidsVar = NameOf(((EX_LocalVariable)makeCall.Parameters[2]).Variable);

    var join = new KismetExpression[]
    {
        new EX_SetArray { AssigningProperty = Local(compsVar + "_J"), Elements = new KismetExpression[] { Member("Subslot Half 1"), Member("Subslot Half 2") } },
        new EX_SetArray { AssigningProperty = Local(kidsVar + "_J"), Elements = new KismetExpression[] { Local(rootVar), Local(rootVar + "_B") } },
        new EX_LetObj
        {
            VariableExpression = Local(rootVar + "_J"),
            AssignmentExpression = new EX_CallMath
            {
                StackNode = new FPackageIndex(makeCall.StackNode.Index),
                Parameters = new KismetExpression[] { new EX_Self(), Local(compsVar + "_J"), Local(kidsVar + "_J") }
            }
        },
        new EX_LetObj { VariableExpression = assignRoot.VariableExpression, AssignmentExpression = Local(rootVar + "_J") }
    };
    ucs.ScriptBytecode = body.Concat(body.Select(Copy)).Concat(join).Concat(code.Skip(assign + 1)).ToArray();

    FProperty CloneLocal(FProperty src, string name)
    {
        if (src is FObjectProperty o) return CloneObjectProperty(asset, o, name);
        var a = (FArrayProperty)src;
        return new FArrayProperty
        {
            Inner = CloneLocal(a.Inner, name),
            ArrayDim = a.ArrayDim, ElementSize = a.ElementSize, PropertyFlags = a.PropertyFlags, RepIndex = a.RepIndex,
            RepNotifyFunc = a.RepNotifyFunc, BlueprintReplicationCondition = a.BlueprintReplicationCondition, RawValue = a.RawValue,
            SerializedType = a.SerializedType, Name = FName.FromString(asset, name), Flags = a.Flags
        };
    }
    var locals = ucs.LoadedProperties.ToList();
    locals.AddRange(ucs.LoadedProperties.Select(p => CloneLocal(p, p.Name + "_B")));
    locals.AddRange(ucs.LoadedProperties.Where(p => new[] { compsVar, kidsVar, rootVar }.Contains(p.Name.ToString())).Select(p => CloneLocal(p, p.Name + "_J")));
    ucs.LoadedProperties = locals.ToArray();
    classExport.LoadedProperties = classProps.ToArray();

    asset.Write(outPath);
    Console.WriteLine($"Wrote {outPath} (Exports: {asset.Exports.Count}, SlotTier=5)");
}

// Counts the subslots the way the game does (see step 3 above), on the file that was just written
static bool VerifyXXLSlot(string path)
{
    UAsset asset = new UAsset(path, EngineVersion.VER_UE4_27);
    NormalExport scsRoot = asset.Exports.OfType<NormalExport>().Single(e => e.ObjectName.ToString().StartsWith("SimpleConstructionScript"));
    var perLevel = new int[6];
    perLevel[0] = 1; // the slot's own root
    void Walk(NormalExport node, int level)
    {
        string name = node.Data.OfType<NamePropertyData>().Single(p => p.Name.ToString() == "InternalVariableName").Value.ToString();
        if (!name.Contains("Subslot")) return;
        perLevel[level]++;
        foreach (NormalExport kid in Nodes(node, "ChildNodes")) Walk(kid, level + 1);
    }
    IEnumerable<NormalExport> Nodes(NormalExport e, string prop) => (e.Data.OfType<ArrayPropertyData>().FirstOrDefault(p => p.Name.ToString() == prop)?.Value ?? [])
        .Cast<ObjectPropertyData>().Select(o => (NormalExport)asset.Exports[o.Value.Index - 1]);
    foreach (NormalExport n in Nodes(scsRoot, "RootNodes")) Walk(n, 1);
    bool ok = perLevel.SequenceEqual(new[] { 1, 2, 4, 8, 16, 0 });
    Console.WriteLine($"XXL slot subslots per level: {string.Join(" + ", perLevel.Take(5))} = {perLevel.Sum()} (expected 31): {(ok ? "OK" : "WRONG")}");
    return ok;
}

static void RenameSlotClass(UAsset asset, string newName)
{
    asset.FolderName = FString.FromString("/Game/AstroCore/Slots/" + newName);
    var nameMap = asset.GetNameMapIndexList();
    for (int i = 0; i < nameMap.Count; i++)
    {
        string s = nameMap[i].Value;
        if (s == "/Game/Slots/ChassisSlots/XLChassisSlot_Extended")
            asset.SetNameReference(i, FString.FromString("/Game/AstroCore/Slots/" + newName));
        else if (s == "XLChassisSlot_Extended_C")
            asset.SetNameReference(i, FString.FromString(newName + "_C"));
        else if (s == "Default__XLChassisSlot_Extended_C")
            asset.SetNameReference(i, FString.FromString("Default__" + newName + "_C"));
    }
}

static Guid DeterministicGuid(string seed)
{
    byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(seed));
    return new Guid(hash);
}

static PropertyData DeepCloneProperty(UAsset asset, PropertyData prop)
{
    if (prop is StructPropertyData sp)
    {
        return new StructPropertyData(sp.Name, sp.StructType)
        {
            SerializeNone = sp.SerializeNone,
            StructGUID = sp.StructGUID,
            ArrayIndex = sp.ArrayIndex,
            PropertyGuid = sp.PropertyGuid,
            IsZero = sp.IsZero,
            Value = sp.Value.Select(v => DeepCloneProperty(asset, v)).ToList()
        };
    }
    if (prop is VectorPropertyData vp)
    {
        return new VectorPropertyData(vp.Name)
        {
            ArrayIndex = vp.ArrayIndex,
            PropertyGuid = vp.PropertyGuid,
            IsZero = vp.IsZero,
            Value = new FVector(vp.Value.X, vp.Value.Y, vp.Value.Z)
        };
    }
    if (prop is RotatorPropertyData rp)
    {
        return new RotatorPropertyData(rp.Name)
        {
            ArrayIndex = rp.ArrayIndex,
            PropertyGuid = rp.PropertyGuid,
            IsZero = rp.IsZero,
            Value = new FRotator(rp.Value.Pitch, rp.Value.Yaw, rp.Value.Roll)
        };
    }
    if (prop is GuidPropertyData gp)
    {
        return new GuidPropertyData(gp.Name)
        {
            ArrayIndex = gp.ArrayIndex,
            PropertyGuid = gp.PropertyGuid,
            IsZero = gp.IsZero,
            Value = gp.Value
        };
    }
    if (prop is ObjectPropertyData op)
    {
        return new ObjectPropertyData(op.Name)
        {
            ArrayIndex = op.ArrayIndex,
            PropertyGuid = op.PropertyGuid,
            IsZero = op.IsZero,
            Value = new FPackageIndex(op.Value.Index)
        };
    }
    if (prop is BoolPropertyData bp)
    {
        return new BoolPropertyData(bp.Name)
        {
            ArrayIndex = bp.ArrayIndex,
            PropertyGuid = bp.PropertyGuid,
            IsZero = bp.IsZero,
            Value = bp.Value
        };
    }
    if (prop is EnumPropertyData ep)
    {
        return new EnumPropertyData(ep.Name)
        {
            EnumType = ep.EnumType,
            InnerType = ep.InnerType,
            ArrayIndex = ep.ArrayIndex,
            PropertyGuid = ep.PropertyGuid,
            IsZero = ep.IsZero,
            Value = ep.Value
        };
    }
    if (prop is NamePropertyData np)
    {
        return new NamePropertyData(np.Name)
        {
            ArrayIndex = np.ArrayIndex,
            PropertyGuid = np.PropertyGuid,
            IsZero = np.IsZero,
            Value = np.Value
        };
    }
    if (prop is FloatPropertyData fp)
    {
        return new FloatPropertyData(fp.Name)
        {
            ArrayIndex = fp.ArrayIndex,
            PropertyGuid = fp.PropertyGuid,
            IsZero = fp.IsZero,
            Value = fp.Value
        };
    }
    if (prop is ArrayPropertyData ap)
    {
        return new ArrayPropertyData(ap.Name)
        {
            ArrayType = ap.ArrayType,
            DummyStruct = ap.DummyStruct != null ? (StructPropertyData)DeepCloneProperty(asset, ap.DummyStruct) : null,
            ArrayIndex = ap.ArrayIndex,
            PropertyGuid = ap.PropertyGuid,
            IsZero = ap.IsZero,
            Value = ap.Value.Select(v => DeepCloneProperty(asset, v)).ToArray()
        };
    }
    if (prop is RichCurveKeyPropertyData rk)
    {
        return new RichCurveKeyPropertyData(rk.Name)
        {
            ArrayIndex = rk.ArrayIndex,
            PropertyGuid = rk.PropertyGuid,
            IsZero = rk.IsZero,
            Value = new FRichCurveKey
            {
                InterpMode = rk.Value.InterpMode,
                TangentMode = rk.Value.TangentMode,
                TangentWeightMode = rk.Value.TangentWeightMode,
                Time = rk.Value.Time,
                Value = rk.Value.Value,
                ArriveTangent = rk.Value.ArriveTangent,
                ArriveTangentWeight = rk.Value.ArriveTangentWeight,
                LeaveTangent = rk.Value.LeaveTangent,
                LeaveTangentWeight = rk.Value.LeaveTangentWeight,
            }
        };
    }
    return (PropertyData)prop.Clone();
}

static NormalExport CloneNormalExport(UAsset asset, NormalExport src, string newObjectName)
{
    return new NormalExport(asset, src.Extras != null ? (byte[])src.Extras.Clone() : Array.Empty<byte>())
    {
        ObjectName = FName.FromString(asset, newObjectName),
        OuterIndex = new FPackageIndex(src.OuterIndex.Index),
        ClassIndex = new FPackageIndex(src.ClassIndex.Index),
        SuperIndex = new FPackageIndex(src.SuperIndex.Index),
        TemplateIndex = new FPackageIndex(src.TemplateIndex.Index),
        ObjectFlags = src.ObjectFlags,
        bForcedExport = src.bForcedExport,
        bNotForClient = src.bNotForClient,
        bNotForServer = src.bNotForServer,
        PackageGuid = src.PackageGuid,
        IsInheritedInstance = src.IsInheritedInstance,
        PackageFlags = src.PackageFlags,
        bNotAlwaysLoadedForEditorGame = src.bNotAlwaysLoadedForEditorGame,
        bIsAsset = src.bIsAsset,
        GeneratePublicHash = src.GeneratePublicHash,
        SerializationBeforeSerializationDependencies = src.SerializationBeforeSerializationDependencies.Select(x => new FPackageIndex(x.Index)).ToList(),
        CreateBeforeSerializationDependencies = src.CreateBeforeSerializationDependencies.Select(x => new FPackageIndex(x.Index)).ToList(),
        SerializationBeforeCreateDependencies = src.SerializationBeforeCreateDependencies.Select(x => new FPackageIndex(x.Index)).ToList(),
        CreateBeforeCreateDependencies = src.CreateBeforeCreateDependencies.Select(x => new FPackageIndex(x.Index)).ToList(),
        Data = src.Data.Select(p => DeepCloneProperty(asset, p)).ToList()
    };
}

static NormalExport FindExportByName(UAsset asset, string name)
{
    return asset.Exports.OfType<NormalExport>().FirstOrDefault(e => e.ObjectName.ToString() == name)
        ?? throw new Exception($"NormalExport '{name}' not found");
}

static int FindExportIndex(UAsset asset, Export target)
{
    int idx = asset.Exports.IndexOf(target);
    if (idx < 0) throw new Exception($"Export '{target.ObjectName}' not in Exports list");
    return idx + 1;
}

static void AppendObjectToArrayProp(NormalExport export, string arrayPropName, int exportIndex1Based)
{
    ArrayPropertyData arr = export.Data.OfType<ArrayPropertyData>()
        .FirstOrDefault(p => p.Name.ToString() == arrayPropName)
        ?? throw new Exception($"ArrayPropertyData '{arrayPropName}' not found on {export.ObjectName}");

    var list = arr.Value.ToList();
    list.Add(new ObjectPropertyData(FName.FromString(export.Asset, list.Count.ToString()))
    {
        Value = new FPackageIndex(exportIndex1Based)
    });
    arr.Value = list.ToArray();

    if (!export.CreateBeforeSerializationDependencies.Any(d => d.Index == exportIndex1Based))
        export.CreateBeforeSerializationDependencies.Add(new FPackageIndex(exportIndex1Based));
}

static FObjectProperty CloneObjectProperty(UAsset asset, FObjectProperty src, string newName, int? overridePropertyClass = null)
{
    return new FObjectProperty
    {
        PropertyClass = new FPackageIndex(overridePropertyClass ?? src.PropertyClass.Index),
        ArrayDim = src.ArrayDim,
        ElementSize = src.ElementSize,
        PropertyFlags = src.PropertyFlags,
        RepIndex = src.RepIndex,
        RepNotifyFunc = src.RepNotifyFunc,
        BlueprintReplicationCondition = src.BlueprintReplicationCondition,
        RawValue = src.RawValue,
        SerializedType = src.SerializedType,
        Name = FName.FromString(asset, newName),
        Flags = src.Flags
    };
}
