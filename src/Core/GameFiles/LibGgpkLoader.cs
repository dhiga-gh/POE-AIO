namespace PoE2PriceTool.GameFiles;

/// <summary>
/// LibGGPK3's files (LibBundle3, SystemExtensions) are referenced by Core and copied beside the app, but an app's deps.json can leave them out - a
/// HintPath reference added to Core does not make the app's deps.json be written again (VERIFIED 12-06: round 12's staged build kept a deps.json from
/// 12-05 23:57 without them, and its first picture read threw "Could not load file or assembly 'LibBundle3'"; the Compendium's reads worked only
/// because GameData / GameMods had registered their own resolver first). <see cref="Ensure"/>, called once at the app's start before anything opens
/// the game's files, loads them from the app's folder by name for every reader (pictures, game data, game modifiers).
/// This class names no LibGGPK3 type, so calling it never needs those files itself.
/// </summary>
public static class LibGgpkLoader
{
    static int _on;

    /// <summary>Registers the resolver once per process; later calls do nothing.</summary>
    public static void Ensure()
    {
        if (Interlocked.Exchange(ref _on, 1) == 1) return;
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (ctx, name) =>
            name.Name is "LibBundle3" or "SystemExtensions" && Path.Combine(AppContext.BaseDirectory, name.Name + ".dll") is var f && File.Exists(f)
                ? ctx.LoadFromAssemblyPath(f) : null;
    }
}
