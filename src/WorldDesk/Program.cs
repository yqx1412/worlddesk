using System.Windows.Forms;
using WorldDesk;
using WorldDesk.Library;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Log unhandled exceptions to %TEMP%\worlddesk_crash.txt so silent exits are visible.
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            try { File.WriteAllText(
                Path.Combine(Path.GetTempPath(), "worlddesk_crash.txt"),
                ex.ExceptionObject?.ToString() ?? "unknown"); } catch { }
        };

        bool first;
        try
        {
            var mutex = new Mutex(true, "WorldDesk_SingleInstance", out first);
            // Keep mutex alive for the app lifetime.
            GC.KeepAlive(mutex);
        }
        catch (AbandonedMutexException)
        {
            // Previous instance crashed without releasing: we now own the mutex, proceed.
            first = true;
        }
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

        Application.Run(new WorldDeskContext(library, world, settings));
    }
}
