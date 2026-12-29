using AstroCore;

public static class Check
{
    public static Mod Create()
    {
        var mod = new Mod("AstroCoreCheck", "AstroCore Check", "1.0.0", "slimeking29")
        {
            Description = "Shows that AstroCore mods run without UE4SS. Press K in the game.",
            Sync = "client",
        };

        // Kept across worlds, in a file of its own
        Store total = mod.Store("Totals", ("Presses", T.Int));

        mod.Component("AstroCoreCheck", tick: s =>
        {
            V player = s.Player;
            s.If(player.IsValid & s.IsMe(player), () =>
            {
                V character = s.Character(player);
                s.If(character.IsValid & s.IsWorldReady, () =>
                {
                    V hello = s.State("SaidHello", T.Bool);
                    s.If(!hello, () =>
                    {
                        hello.Set(true);
                        s.Notify(character, "AstroCore works without UE4SS. Press K.");
                    });

                    s.If(s.Pressed(player, "K"), () =>
                    {
                        OpenStore file = s.Open(total);
                        file.Set("Presses", file.Get("Presses") + 1);
                        V saved = s.Var("Saved", file.Save());

                        V backpack = s.Backpack(player);
                        V items = s.Var("Items", 0);
                        s.If(backpack.IsValid, () => items.Set(s.Length(s.ItemsOn(backpack))));

                        s.Notify(character, (V)"Planet: " + s.PlanetName(character) + ", bytes: " + s.Bytes(player));
                        s.Notify(character, (V)"Items in the backpack: " + items);
                        s.Notify(character, (V)"K presses in all worlds: " + file.Get("Presses") + s.Select(saved, "", " (could not be saved)"));
                    });
                });
            });
        });
        return mod;
    }
}
