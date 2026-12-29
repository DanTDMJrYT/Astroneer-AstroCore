namespace AstroCore;

/// <summary>Things mods do all the time. All of it is built from Call, Get and Set, so you can write your own the same way.</summary>
public sealed partial class Script
{
    // ---- Players ----

    /// <summary>The player whose component this is. Works in components attached to Mod.PlayerController.</summary>
    public V Player => Call("ActorComponent.GetOwner").As("AstroPlayerController");
    /// <summary>The player's character. There is none while it is dead or loading, so check IsValid.</summary>
    public V Character(V player) => player.Call("Controller.K2_GetPawn").As("AstroCharacter");
    /// <summary>Is this player sitting at this computer? In co-op the host also runs the components of the others.</summary>
    public V IsMe(V player) => player.Call("Controller.IsLocalPlayerController");
    /// <summary>Only the host (or a single player) may change the world.</summary>
    public V IsHost => Player.Call("Actor.HasAuthority");

    /// <summary>Was this key pressed in this frame? Needs a component that ticks every frame. "K", or "Shift+K".</summary>
    /// <remarks>Astroneer uses these itself: F1, F6 and F7 (they open menus, which swallow the key), and C D E F G L Q R S T V W X Y Z A.</remarks>
    public V Pressed(V player, string key)
    {
        string[] parts = key.Split('+');
        if (parts[^1] is "F1" or "F6" or "F7") throw new ModException($"{parts[^1]} opens a menu of Astroneer, which swallows the key. Take another one.");
        V hit = player.Call("PlayerController.WasInputKeyJustPressed", parts[^1]);
        foreach (string m in new[] { "Shift", "Control", "Alt" })
        {
            V down = player.Call("PlayerController.IsInputKeyDown", "Left" + m) | player.Call("PlayerController.IsInputKeyDown", "Right" + m);
            hit = hit & (parts[..^1].Contains(m) ? down : !down);
        }
        if (parts[..^1].Except(["Shift", "Control", "Alt"]).FirstOrDefault() is string wrong) throw new ModException($"'{wrong}' is not Shift, Control or Alt.");
        return hit;
    }

    /// <summary>Shows a message in the game's own style next to the player.</summary>
    public void Notify(V character, V text)
    {
        V texts = Call("AstroNotificationStatics.GetAstroNotificationDatabase");
        If(texts.IsValid & character.IsValid, () =>
        {
            V note = Temp(T.Struct("AstroNotificationTagAuthoringData"));
            Assign(note, texts.Get("NotificationAstroBackpackFull")); // for its look
            note.Set("SoundEvent", "");
            note.Set("TagText", Call("KismetTextLibrary.Conv_StringToText", ToText(text)));
            Call("AstroNotificationStatics.EnqueueNotificationWidget", character, note, V.Null, true);
        });
    }

    // ---- Time ----

    /// <summary>Runs this every so many seconds. For components that tick every frame.</summary>
    public void Every(string name, float seconds, Action body)
    {
        V left = State("Timer" + name, T.Float);
        left.Set(left - Parameter("DeltaSeconds"));
        If(left <= 0f, () => { left.Set(seconds); body(); });
    }

    // ---- World ----

    /// <summary>All objects of a class. Slow in big worlds: do not call it every frame.</summary>
    public V FindAll(V cls)
    {
        V found = Temp(T.Array(T.Object(cls.Type.Of)));
        Call("GameplayStatics.GetAllActorsOfClass", cls, found);
        return found;
    }

    /// <summary>The nearest object of a class within range (in centimetres), or no object.</summary>
    public V Nearest(V cls, V to, float range)
    {
        V best = Temp(T.Object(cls.Type.Of)), distance = Temp(T.Float);
        Assign(best, V.Null); Assign(distance, range);
        ForEach(FindAll(cls), a =>
        {
            V d = Call("KismetMathLibrary.Vector_Distance", a.Call("Actor.K2_GetActorLocation"), to);
            If(d < distance, () => { Assign(best, a); Assign(distance, d); });
        });
        return best;
    }

    /// <summary>A place in front of the character, at this height above its feet. Works anywhere on a planet.</summary>
    public V InFrontOf(V character, float distance, float height) =>
        character.Call("Actor.K2_GetActorLocation") + character.Call("Actor.GetActorForwardVector") * distance + character.Call("Actor.GetActorUpVector") * height;

    /// <summary>Creates an object upright on the planet. Host only.</summary>
    public V Spawn(V cls, V where, V character)
    {
        V turn = Call("KismetMathLibrary.MakeRotFromZX", character.Call("Actor.GetActorUpVector"), character.Call("Actor.GetActorForwardVector"));
        V place = Call("KismetMathLibrary.MakeTransform", where, turn, Vector(1, 1, 1));
        V made = Call("GameplayStatics.BeginDeferredActorSpawnFromClass", cls, place, "AdjustIfPossibleButAlwaysSpawn", V.Null);
        V done = Call("GameplayStatics.FinishSpawningActor", made, place);
        return cls.Type.Of == "Actor" ? done : done.As(cls.Type.Of);
    }

    /// <summary>Which planet something is on, as enum:EPlanetIdentifier (Terran is Sylva, TerranMoon Desolo, Exotic Vesania, ExoticMoon Novus, Arid Calidor, Tundra Glacio, Radiated Atrox).</summary>
    public V PlanetOf(V actor) => Call("PlanetStatics.GetPlanetIdentifier", actor);
    /// <summary>The planet's name in the player's language.</summary>
    public V PlanetName(V actor)
    {
        V name = Temp(T.String);
        Assign(name, "");
        V planet = Call("PlanetStatics.GetPlanet", actor, false);
        If(planet.IsValid, () => Assign(name, planet.Get("Name")));
        return name;
    }

    // ---- Items ----

    /// <summary>The backpack of this player.</summary>
    public V Backpack(V player)
    {
        V mine = Temp(T.Object("Actor"));
        Assign(mine, V.Null);
        ForEach(FindAll(Class("/Game/Items/BackpackRail")), b => If(b.Call("Actor.GetOwner") == player, () => Assign(mine, b)));
        return mine;
    }

    /// <summary>Every item attached to an object, at any depth: on a platform, in a backpack, in the containers there.</summary>
    public V ItemsOn(V actor)
    {
        V items = Temp(T.Array(T.Object("PhysicalItem")));
        Clear(items);
        Call("AstroStatics.GetChildrenRecursive", actor, false);
        ForEach(Outs[0], a => { V item = a.As("PhysicalItem"); If(item.IsValid, () => Add(items, item)); });
        return items;
    }

    /// <summary>What an item is, as a class: a full canister is what is in it.</summary>
    public V ItemType(V item) => item.Call("PhysicalItem.GetFunctionalItemTypeClass");

    // ---- Power ----

    /// <summary>The power part of a machine, generator or battery, or no object. Its values are variables such as NetPowerOutput, CurrentCharge and StorageCapacity.</summary>
    public V PowerOf(V actor) => Call("PowerComponent.ActorPowerComponent", actor);

    // ---- Research ----

    public V Bytes(V player) => Call("KismetMathLibrary.FTrunc", Call("ResearchSystem.GetCurrentResearchPointBalance", player));
    /// <summary>Host only.</summary>
    public V GiveBytes(V amount, bool silent = false) => Call("ResearchSystem.AuthorityGrantResearchPoints", amount, silent);
    public V IsUnlocked(V player, V itemType) => Call("ResearchSystem.IsItemTypeUnlocked", player, itemType);

    // ---- Saving ----

    /// <summary>The missions of this world. What Save writes is kept there, because the game saves it with the world.</summary>
    public V Missions => Call("AstroStatics.GetAstroMissionsManager");
    /// <summary>Is the world loaded? Values from Load are only right from then on. The main menu is a world of its own, too.</summary>
    public V IsWorldReady
    {
        get
        {
            V ready = Temp(T.Bool);
            Assign(ready, false);
            V missions = Missions;
            If(missions.IsValid, () => Assign(ready, missions.Call("MissionsAreInitialized") & !Call("AstroStatics.IsSaveRestoreInProgress")));
            return ready;
        }
    }

    /// <summary>Reads a text saved in this world, or "" if there is none. Host only: other players do not have it.</summary>
    public V Load(string key)
    {
        string start = SaveKey(key);
        V value = Temp(T.String);
        Assign(value, "");
        V missions = Missions;
        If(missions.IsValid, () => ForEach(ListOf(missions, "CompletedCustomTags"), tag =>
            If(Call("KismetStringLibrary.StartsWith", tag, start, "CaseSensitive"), () => Assign(value, Call("KismetStringLibrary.RightChop", tag, start.Length)))));
        return value;
    }
    public V LoadInt(string key) => Call("KismetStringLibrary.Conv_StringToInt", Load(key));

    /// <summary>Saves a text in this world, under this key. It is written with the next save of the game. Host only.</summary>
    public void Save(string key, V value)
    {
        string start = SaveKey(key);
        V missions = Missions;
        If(missions.IsValid, () =>
        {
            V tags = ListOf(missions, "CompletedCustomTags");
            ForEach(tags, tag => If(Call("KismetStringLibrary.StartsWith", tag, start, "CaseSensitive"), () => Remove(tags, tag)));
            Add(tags, (V)start + this.ToTextOf(value));
        });
    }
    string SaveKey(string key) => $"{file.Name}.{key}=";
    internal V ToTextOf(V v) { V t = Temp(T.String); Assign(t, ToText(v)); return t; }

    /// <summary>Opens values that belong to the player and not to one world. The file is read once and then kept.</summary>
    public OpenStore Open(Store store)
    {
        V kept = State("Store" + store.Asset.Name, T.Object("SaveGame"));
        If(!kept.IsValid, () =>
        {
            V cls = Class(store.Asset.Path, "SaveGame");
            If(Call("GameplayStatics.DoesSaveGameExist", store.FileName, "Configuration", 0), () =>
                Assign(kept, CastTo(Call("GameplayStatics.LoadGameFromSlot", store.FileName, "Configuration", 0), store.Asset.Path, "SaveGame")));
            If(!kept.IsValid, () => Assign(kept, Call("GameplayStatics.CreateSaveGameObject", cls)));
        });
        return new OpenStore(this, store, kept);
    }
}

public sealed class OpenStore
{
    readonly Script s; readonly Store store; readonly V file;
    internal OpenStore(Script s, Store store, V file) { this.s = s; this.store = store; this.file = file; }

    T TypeOf(string field) => store.Asset.Fields.TryGetValue(field, out T? t) ? t : throw new ModException($"{store.Asset.Name} has no '{field}'.");
    /// <summary>False if there is no such file. Only for s.Reread.</summary>
    public V Exists => file.IsValid;
    public V Get(string field) => s.BlueprintField(file, store.Asset.Path, field, TypeOf(field));
    public void Set(string field, V value) => s.SetBlueprintField(file, store.Asset.Path, field, TypeOf(field), value);
    /// <summary>Writes the file. Returns false if that did not work.</summary>
    public V Save() => s.Call("GameplayStatics.SaveGameToSlot", file, store.FileName, "Configuration", 0) == s.Enum("ESaveGameOperationResult", "Success");
}
