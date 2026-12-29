# AstroCore 3 API

A script is a C# function that gets `s`. It runs once, while building, and writes down what the game should do. So:

- Use `s.If`, `s.While`, `s.For` and `s.ForEach` for things that are decided **in the game**. A C# `if` or `for` is decided while building.
- Values of the game have the type `V`. Operators work on them: `+ - * / %`, `== != < > <= >=`, `& | !`.
- `a & b` always works out both sides. If `b` needs `a` to be true, use two `If`s.
- `"text" + value` needs one side to be a `V`: `(V)"Bytes: " + s.Bytes(player)`.

## Mod

| | |
|---|---|
| `new Mod(id, name, version, author)` | `{ Description, Sync, Homepage }`. `Sync` says who needs the mod in co-op: `serverclient`, `client`, `server`, `none` |
| `mod.Component(name, tick, begin, every, attachTo)` | Adds code to every player, or to the Blueprint `attachTo`. `every`: seconds between two ticks, 0 = every frame |
| `mod.Store(name, ("Field", T.Int), ...)` | Values kept across worlds |
| `mod.AddRecipe(Printer.Large, "/Game/...")` | Adds an item to a printer |
| `mod.AddToList(asset, "Component.List", entry)` | Adds an entry to a list in a file of the game |
| `mod.Copy(name, "/Game/...")` | Your own version of an item of the game: `Move`, `Turn`, `Resize`, `Remove` its parts, `SetModel`. Spawn it with `s.Class(copy.Path, "PhysicalItem")` |
| `mod.Model(name, shape)` | A 3D model of your own, built with `new Shape()`: `Loft`, `Turned`, `Plate`, in the game's colours (`Paint`). For looks only, it has no collision |
| `mod.AddFile(from, to)` | Adds a finished file, for example a cooked model |
| `mod.Build(folder)` | Writes the `.pak` |

## Script: the language

| | |
|---|---|
| `s.Var("n", 5)`, `s.Var("item", T.Object("PhysicalItem"))` | Variable, new on every run |
| `s.State("n", T.Int)` | Variable that is kept until the player leaves the world |
| `v.Set(value)` | Changes a variable |
| `T.Bool Int Float Name String Text Byte Vector Rotator`, `T.Object(c)`, `T.Class(c)`, `T.Struct(s)`, `T.Array(t)` | Types |
| `s.If(c, then, otherwise)`, `s.While(() => c, body)`, `s.For(n, i => ...)`, `s.ForEach(list, x => ...)`, `s.Break()`, `s.Continue()`, `s.Return()`, `s.Select(c, a, b)` | Flow. `ForEach` works on a copy and skips objects that are gone |
| `s.Length At Add Contains Remove RemoveAt Clear` | Lists |
| `s.Class("PhysicalItem")`, `s.Class("/Game/Items/BackpackRail")` | A class of the game or a Blueprint |
| `s.Asset("/Game/DroneTestModel", "StaticMesh")` | Another file of the game |
| `s.Enum("EPlanetIdentifier", "Arid")`, `s.Vector(x, y, z)`, `s.ToText(v)` | Values |

## Script: calling the game

```csharp
V pawn  = s.Call("GameplayStatics.GetPlayerPawn", 0);         // function without an object; the world is filled in
V name  = item.Call("PhysicalItem.GetItemName");              // function of an object
V item2 = actor.As("PhysicalItem");                           // no object if it is something else
V power = component.Get("NetPowerOutput");                    // variable of an object
component.Set("NetPowerOutput", 12);
s.Call("Actor.GetAttachedActors", true); V actors = s.Outs[0]; // values given back through "out"
```

Search for a function while building: `GameApi.Types["PhysicalItem"].Functions`. A wrong name suggests similar ones.
Calls on an object that does not exist are skipped by the game and give back an empty value.

## Script: Astroneer

| | |
|---|---|
| `s.Player`, `s.Character(player)`, `s.IsMe(player)`, `s.IsHost` | The player this component belongs to. **Only the host may change the world** |
| `s.Pressed(player, "K")`, `"Shift+K"` | Key pressed in this frame. F1, F6 and F7 belong to the game's menus and are refused |
| `s.Notify(character, text)` | Message in the game's style |
| `s.Every("Name", 2f, () => ...)` | Every 2 seconds |
| `s.IsWorldReady` | The world is loaded |
| `s.PlanetOf(actor)`, `s.PlanetName(actor)` | Planet |
| `s.FindAll(cls)`, `s.Nearest(cls, where, range)` | Objects in the world. Slow, so not every frame. 100 = 1 metre |
| `s.InFrontOf(character, 300, 100)`, `s.Spawn(cls, where, character)` | Creates an object. Host only |
| `s.Backpack(player)`, `s.ItemsOn(actor)`, `s.ItemType(item)` | Items, including those in containers |
| `s.PowerOf(actor)` | `PowerComponent` with `NetPowerOutput`, `CurrentCharge`, `StorageCapacity` |
| `s.Bytes(player)`, `s.GiveBytes(n)`, `s.IsUnlocked(player, itemType)` | Research |
| `s.Defaults("/Game/...", "ItemType")` | The standard values of a Blueprint of the game. In tests: `sim.Objects["Default__Name_C"]` |
| `s.SameList(a, b)`, `s.Append(list, more)`, `s.SetAt(list, i, value)` | Compares two lists, adds a whole list, changes one entry |
| `s.Save("Key", value)`, `s.Load("Key")`, `s.LoadInt("Key")` | Values in this world's save. Host only |
| `s.Open(store)` → `.Get("Field")`, `.Set("Field", v)`, `.Save()` | Values across worlds |
| `s.Reread(store)` → `.Exists`, `.Get("Field")` | Reads the file again, also when another program has written it |
| `mod.ChatWindow("Name")`, `s.Window(file, player)` → `.Button(label, says)`, `.Open(title, hint)`, `.Line(text, colour)`, `.Working(text)`, `.Tick(said => ..., closed, "E")`, `.Close()`, `.IsOpen` | A window with text and an input line. |

## Settings menu
One window for the settings of all mods, opened in the game with the `\` key. Every mod carries its own copy, and the first one loaded shows the settings of all.

```csharp
Settings menu = mod.Settings(                                    // before the components that read them
    Setting.Switch("Loud", "Sounds", true),
    Setting.Number("Speed", "How fast it flies", 12, 6, 30, 3, "m/s"),
    Setting.Choice("Way", "Which way", 0, "Left", "Right"));

s.If(s.IsOn(menu, s.Player, "Loud"), () => ...);                 // a switch
V speed = s.Setting(menu, s.Player, "Speed");                    // a whole number, for a choice its position from 0 on
```

Hold a button down to keep a number counting. Values are saved for the player, not for one world. Give a setting a new key if its meaning changes. If you write the metadata of your mod yourself, add the part `<ModId>Menu`.

## Simulator

```csharp
var sim = new Simulator("path/to/HelloPlanet.uasset");     // unpacked from your .pak
sim.On("Controller.IsLocalPlayerController", c => true);   // say what the game answers
sim.Run("ReceiveTick", 0.02f);
```

Afterwards look at `sim.Self.Fields`, `sim.Calls` and `sim.NullCalls`. It proves your logic, not the game: always test the
finished `.pak` in Astroneer as well.
