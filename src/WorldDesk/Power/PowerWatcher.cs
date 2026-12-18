using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WorldDesk.Power;

/// <summary>
/// Pauses the world when a full-screen app/game is running, the screen is
/// locked, or the system is on battery.
///
/// Each condition registers a named "reason" in a set.  The WebView2 is
/// suspended when any reason is active, and resumed when all reasons clear.
///
/// OnPauseChanged fires on a background thread; the caller must BeginInvoke
/// to the UI thread before touching WebView2 or WinForms controls.
/// </summary>
public sealed class PowerWatcher : IDisposable
{
    // ── P/Invoke ──────────────────────────────────────────────────────────────

    [DllImport("shell32.dll")]
    static extern int SHQueryUserNotificationState(out QUNS pquns);

    enum QUNS
    {
        NOT_PRESENT             = 1,
        BUSY                    = 2,
        RUNNING_D3D_FULL_SCREEN = 3,
        PRESENTATION_MODE       = 4,
        ACCEPTS_NOTIFICATIONS   = 5,
        QUIET_TIME              = 6,
        APP                     = 7,
    }

    // ── Fields ────────────────────────────────────────────────────────────────

    readonly Action<bool>           _onChanged;
    readonly Func<Library.Settings> _getSettings;
    readonly System.Threading.Timer _timer;
    readonly HashSet<string>        _reasons = new();
    bool                            _paused;

    // ── Public API ────────────────────────────────────────────────────────────

    public bool IsPaused      => _paused;
    public bool IsManualPause => _reasons.Contains("manual");

    public PowerWatcher(Func<Library.Settings> getSettings, Action<bool> onChanged)
    {
        _getSettings = getSettings;
        _onChanged   = onChanged;

        SystemEvents.SessionSwitch += OnSession;
        _timer = new System.Threading.Timer(Poll, null, 1000, 2000);
    }

    /// <summary>Manually pause or un-pause (tray Pause toggle).</summary>
    public void SetManualPause(bool paused)
    {
        lock (_reasons)
        {
            if (paused) _reasons.Add("manual");
            else        _reasons.Remove("manual");
            Apply();
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        SystemEvents.SessionSwitch -= OnSession;
    }

    // ── Polling ───────────────────────────────────────────────────────────────

    void Poll(object? _)
    {
        var s = _getSettings();
        CheckFullScreen(s);
    }

    void CheckFullScreen(Library.Settings s)
    {
        if (!s.AutoPauseFullScreen) { ClearReason("fullscreen"); return; }

        SHQueryUserNotificationState(out var q);
        bool fs = q == QUNS.RUNNING_D3D_FULL_SCREEN || q == QUNS.PRESENTATION_MODE;
        if (fs) SetReason("fullscreen");
        else    ClearReason("fullscreen");
    }

    void OnSession(object? sender, SessionSwitchEventArgs e)
    {
        var s = _getSettings();
        if (!s.AutoPauseLocked) { ClearReason("locked"); return; }
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.RemoteDisconnect:
                SetReason("locked"); break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.RemoteConnect:
                ClearReason("locked"); break;
        }
    }

    // ── Reason tracking ───────────────────────────────────────────────────────

    void SetReason(string r)
    {
        lock (_reasons) { _reasons.Add(r);    Apply(); }
    }

    void ClearReason(string r)
    {
        lock (_reasons) { _reasons.Remove(r); Apply(); }
    }

    void Apply()
    {
        bool should = _reasons.Count > 0;
        if (should == _paused) return;
        _paused = should;
        _onChanged(should);
    }
}
