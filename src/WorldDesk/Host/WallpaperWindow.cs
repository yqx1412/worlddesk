using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WorldDesk.Patch;
using WorldDesk.PlayMode;

namespace WorldDesk.Host;

/// <summary>
/// A borderless WinForms Form that sits behind the desktop icons and hosts
/// WebView2.  Using a real Form means:
/// - The HWND belongs to the WinForms message loop thread.
/// - WebView2 async continuations stay on that thread automatically.
/// - SetParent into WorkerW works (plain GDI window, not DComp like WinUI 3).
/// </summary>
public sealed class WallpaperWindow : Form
{
    private readonly string _url;
    private CoreWebView2Controller? _controller;
    private PlayModeController?     _playMode;
    private InputBridge?            _input;

    public WallpaperWindow(string url)
    {
        _url = url;

        // Borderless, full-screen, hidden from taskbar/Alt+Tab
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar   = false;
        BackColor       = System.Drawing.Color.Black;

        // Screen.PrimaryScreen.Bounds returns logical pixels (DPI-independent),
        // which is what WinForms Form.Bounds expects.
        // (GetSystemMetrics returns physical pixels for a DPI-aware process, which
        //  would make the Form larger than the screen at >100% DPI.)
        Bounds = Screen.PrimaryScreen.Bounds;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        // Attach AFTER the handle exists (OnLoad guarantees Handle is valid)
        WallpaperHost.Attach(Handle);

        // Input bridge + play mode controller
        _input    = new InputBridge(Handle);
        _playMode = new PlayModeController(Handle, OnPlayModeChanged);
        _input.OnExitRequested = () => _playMode?.ExitPlayMode();

        try
        {
            string udFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorldDesk", "WebView2");
            Directory.CreateDirectory(udFolder);

            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: udFolder);

            // Pass the Form's HWND — it's on this thread, same as the caller
            _controller = await env.CreateCoreWebView2ControllerAsync(Handle);
            _controller.Bounds     = ClientRectangle;  // logical px — matches WebView2's DIP coordinate system
            _controller.IsVisible  = true;

            var wv = _controller.CoreWebView2;
            wv.Settings.IsStatusBarEnabled            = false;
            wv.Settings.AreDefaultContextMenusEnabled = false;
            wv.Settings.AreDevToolsEnabled            = true; // Week 1: keep on

            // Auto-start: click the world's entry button after load.
            // Abyssal Garden uses #d ("Dive in"). Week 3 will read this from world.json.
            wv.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess)
                    await wv.ExecuteScriptAsync(
                        "setTimeout(()=>{var e=document.querySelector('#d');if(e)e.click();},800);");
            };

            await PatchLayer.ApplyAsync(wv);

            wv.Navigate(_url);
            _input?.SetWebView(wv);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"WebView2 init failed:\n{ex.Message}",
                "WorldDesk",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_controller != null)
            _controller.Bounds = ClientRectangle;
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_HOTKEY       = 0x0312;
        const int WM_DPICHANGED   = 0x02E0;

        if (m.Msg == WM_HOTKEY)
        {
            _playMode?.OnHotKey((int)m.WParam);
            return;
        }
        if (m.Msg == WM_DPICHANGED)
        {
            // Windows gives us the suggested new rect in lParam; use it directly.
            var rect = (NativeMethods.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(
                m.LParam, typeof(NativeMethods.RECT))!;
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero,
                rect.Left, rect.Top,
                rect.Right - rect.Left, rect.Bottom - rect.Top,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            if (_controller != null)
                _controller.Bounds = ClientRectangle;
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _playMode?.Dispose();
            _input?.Dispose();
            _controller?.Close();
        }
        base.Dispose(disposing);
    }

    // ── Play mode callbacks ───────────────────────────────────────────────────

    void OnPlayModeChanged(bool entered)
    {
        // Always enable/disable the input bridge regardless of WebView2 state,
        // so the keyboard hook is never left dangling after exit.
        if (entered)
            _input?.Enable();
        else
            _input?.Disable();

        if (_controller?.CoreWebView2 is not { } wv) return;

        if (entered)
        {
            // Inject a canvas click + requestPointerLock when entering play mode.
            _ = wv.ExecuteScriptAsync("""
                (function() {
                  var c = document.querySelector('canvas');
                  if (c) {
                    c.click();
                    if (c.requestPointerLock) c.requestPointerLock();
                  }
                })();
                """);
            // Show 3-second hint overlay via JS
            _ = wv.ExecuteScriptAsync("""
                (function() {
                  var d = document.createElement('div');
                  d.id = '__wd_hint';
                  d.style.cssText = 'position:fixed;top:16px;left:50%;transform:translateX(-50%);' +
                    'background:rgba(0,0,0,.55);color:#fff;font:14px/1 system-ui;' +
                    'padding:8px 18px;border-radius:20px;z-index:999999;pointer-events:none;' +
                    'transition:opacity .4s';
                  d.textContent = 'Play mode  •  Ctrl+Alt+P or Esc to exit';
                  document.body.appendChild(d);
                  setTimeout(function(){d.style.opacity='0';setTimeout(function(){d.remove();},500);},3000);
                })();
                """);
        }
        else
        {
            _ = wv.ExecuteScriptAsync("var h=document.getElementById('__wd_hint');if(h)h.remove();");
        }
    }
}
