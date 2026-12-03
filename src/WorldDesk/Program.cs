using System.Windows.Forms;
using WorldDesk;

static class Program
{
    // [STAThread] is required: WebView2 uses COM STA.
    // Top-level statements don't get [STAThread] by default, so we use
    // a class-based entry point.
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "WorldDesk_SingleInstance", out bool first);
        if (!first) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string testPath = Path.Combine(
            AppContext.BaseDirectory, "Assets", "TestWorld", "index.html");
        string url = File.Exists(testPath)
            ? new Uri(testPath).AbsoluteUri
            : "https://threejs.org/examples/webgl_animation_keyframes.html";

        Application.Run(new WorldDeskContext(url));
    }
}
