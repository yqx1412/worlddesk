using System.Windows.Forms;

namespace WorldDesk.Host;

/// <summary>
/// Lightweight invisible top-level window that receives the TaskbarCreated
/// broadcast Explorer sends whenever the shell (re)starts.  Staying alive
/// for the app lifetime means the wallpaper window can be re-attached
/// automatically after an Explorer crash or restart.
///
/// Must be a true top-level window (desktop parent, NOT HWND_MESSAGE) so
/// that HWND_BROADCAST messages reach it.
/// </summary>
internal sealed class ShellEventSink : NativeWindow, IDisposable
{
    // RegisterWindowMessage guarantees the same ID across all processes in
    // the session; 0 means registration failed (gracefully degrades to no-op).
    static readonly uint _wmTaskbarCreated =
        NativeMethods.RegisterWindowMessage("TaskbarCreated");

    readonly Action _onTaskbarCreated;

    public ShellEventSink(Action onTaskbarCreated)
    {
        _onTaskbarCreated = onTaskbarCreated;

        // WS_POPUP (0x80000000) with no parent = invisible top-level window.
        // We never show or size it; it exists only to pump window messages.
        CreateHandle(new CreateParams
        {
            Caption = "WorldDesk.ShellSink",
            Style   = unchecked((int)0x80000000), // WS_POPUP
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (_wmTaskbarCreated != 0 && (uint)m.Msg == _wmTaskbarCreated)
        {
            _onTaskbarCreated();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
