using System.Runtime.InteropServices;
using System.Windows.Forms;
using WorldDesk;
using WorldDesk.Library;
using WorldDesk.Update;

static class Program
{
    // Tells Windows how to restart this app after an installer update.
    // Required for Inno Setup's /RESTARTAPPLICATIONS to work.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterApplicationRestart(string? cmdLine, uint flags);
    [STAThread]
    static void Main()
    {
        // Log unhandled exceptions to %TEMP%\worlddesk_crash.txt so silent exits are visible.
        static void WriteCrash(string text)
        {
            try { File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "worlddesk_crash.txt"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n"); } catch { }
        }

        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            WriteCrash("UnhandledException: " + (ex.ExceptionObject?.ToString() ?? "unknown"));

        // Catch UI-thread exceptions (e.g. async void OnLoad in WinForms WebView2 init).
        Application.ThreadException += (_, ex) =>
            WriteCrash("ThreadException: " + ex.Exception?.ToString() ?? "unknown");

        // Catch unobserved async task exceptions.
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            WriteCrash("UnobservedTask: " + ex.Exception?.ToString() ?? "unknown");
            ex.SetObserved(); // prevent process termination
        };

        bool first;
        string[] args = Environment.GetCommandLineArgs();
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
        if (!first)
        {
            // Signal the running instance to show its main window.
            if (EventWaitHandle.TryOpenExisting("WorldDesk_ShowMain", out var signal))
            {
                signal.Set();
                signal.Dispose();
            }
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Register with Windows Restart Manager so Inno Setup can restart
        // the app after a silent update (/RESTARTAPPLICATIONS).
        // Pass null to restart with the original command line unchanged.
        RegisterApplicationRestart(null, 0);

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

        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "WorldDesk_ShowMain");
        bool silentStart = args.Contains("--startup", StringComparer.OrdinalIgnoreCase);

        // If the app was just updated, open the Library window on launch.
        bool justUpdated = File.Exists(UpdateChecker.JustUpdatedFlagPath);
        if (justUpdated)
            try { File.Delete(UpdateChecker.JustUpdatedFlagPath); } catch { }

        // Startup log -- helps diagnose auto-update restart issues.
        try { File.AppendAllText(
            Path.Combine(Path.GetTempPath(), "worlddesk_startup.log"),
            $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ver={typeof(Program).Assembly.GetName().Version} " +
            $"args={string.Join(" ", args[1..])} silentStart={silentStart} justUpdated={justUpdated}\n");
        } catch { }

        Application.Run(new WorldDeskContext(library, world, settings, showSignal,
            silentStart: silentStart && !justUpdated,
            justUpdated: justUpdated));
    }
}
