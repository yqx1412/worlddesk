using System.Windows.Forms;
using WorldDesk;
using WorldDesk.Library;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "WorldDesk_SingleInstance", out bool first);
        if (!first) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Load the library from the Assets folder next to the executable.
        string assetsFolder = Path.Combine(AppContext.BaseDirectory, "Assets");
        var library = new WorldLibrary();
        library.Load(assetsFolder);

        // Pick the starting world: restore last active, else first built-in, else live URL.
        var settings = Settings.Load();
        WorldEntry world =
            (settings.ActiveWorldId != null
                ? library.All.FirstOrDefault(e => e.Id == settings.ActiveWorldId)
                : null)
            ?? library.BuiltIn.FirstOrDefault()
            ?? WorldLoader.FromUrl(
                "https://threejs.org/examples/webgl_animation_keyframes.html",
                name: "Three.js Keyframes Demo");

        Application.Run(new WorldDeskContext(library, world));
    }
}
