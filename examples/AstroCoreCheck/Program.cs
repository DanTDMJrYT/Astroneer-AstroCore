using AstroCore;

// A small mod that shows what AstroCore can do without UE4SS. Press K in the game: it only reads things and shows them.
// Build it with:  dotnet run --project examples/AstroCoreCheck -- release

string output = args.Length > 0 ? args[0] : "release";
Console.WriteLine(Check.Create().Build(output));
