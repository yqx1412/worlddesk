# WorldDesk — Pitfalls & Workarounds

Bugs we hit during Weeks 1-2, confirmed by research.
Check this before writing any wallpaper/WebView2/input code.

---

## 1  WinUI 3 + SetParent breaks rendering

**What happened:** Set a WinUI 3 `Window` as a child of WorkerW via `SetParent`.
World was invisible — the original wallpaper showed through.

**Why:** WinUI 3 uses DirectComposition for rendering.
`SetParent` changes the HWND's parent but DirectComposition's visual tree stays
anchored to the top-level window; the swap chain stops presenting.

**Fix:** Use a plain WinForms `Form` for the wallpaper host.
WinForms uses GDI, not DComp — `SetParent` works fine.
WinUI 3 is only for the settings/library window (Week 3+).

---

## 2  WebView2 async init deadlocks before the message loop

**What happened:** Called `InitWebView2Async().GetAwaiter().GetResult()` before
`Application.Run`. The app hung forever.

**Why:** `CoreWebView2Environment.CreateAsync` and `CreateCoreWebView2ControllerAsync`
complete their `await` by posting continuations back to the calling thread.
`.GetResult()` blocks that thread, so the continuation can never run → deadlock.

**Fix:** Override `async void OnLoad(EventArgs e)` on the WinForms Form.
`Application.Run` has already installed `WindowsFormsSynchronizationContext`,
so `await` continuations post back to the message loop correctly.

---

## 3  Missing `[STAThread]` on top-level statement entry points

**What happened:** Used C# top-level statements without `[STAThread]`.
WebView2 threw `RPC_E_CHANGED_MODE (0x80010106)` — COM initialized as MTA.

**Why:** Top-level statements do NOT inherit `[STAThread]`; .NET defaults to MTA.
WebView2 requires the host thread to be STA.

**Fix:** Use a class-based `static void Main` with `[STAThread]` explicitly.

```csharp
static class Program {
    [STAThread]
    static void Main() { Application.Run(...); }
}
```

---

## 4  `SetWindowPos` takes physical pixels; `Form.Bounds` takes logical pixels

**What happened:** World covered only 80 % of the screen on a 125 % DPI display.

**Why:** `Screen.PrimaryScreen.Bounds` returns logical pixels (e.g. 1536×864).
`SetWindowPos` after `SetParent` expects **physical** pixels (e.g. 1920×1080).
Passing 1536 physical = 80 % of 1920.

**Fix:** Call `GetMonitorInfo(MonitorFromWindow(hwnd))` to get `rcMonitor` in
physical pixels. Never pass `GetSystemMetrics(SM_CXSCREEN)` to `SetWindowPos`
directly — on a DPI-aware process SM_CXSCREEN returns logical, not physical.

```csharp
var mi = new MONITORINFO { cbSize = ... };
GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref mi);
int physW = mi.rcMonitor.Right  - mi.rcMonitor.Left;
int physH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
SetWindowPos(hwnd, 0, 0, 0, physW, physH, ...);
```

---

## 5  `RIDEV_INPUTSINK` does not deliver `WM_INPUT` to a WorkerW child window

**What happened:** Registered raw input with `RIDEV_INPUTSINK` and
`hwndTarget = wallpaperHwnd`.  `WM_INPUT` was never received.

**Why:** `RIDEV_INPUTSINK` requires the target HWND to be in the normal
top-level window hierarchy for the input system to route messages to it.
After `SetParent(hwnd, workerW)` the window is a child of a shell window
(WorkerW), which is a different process/thread context.
Raw input routing breaks silently.

**Research confirmed:** [StackOverflow — WM_INPUT not received with RIDEV_INPUTSINK](https://stackoverflow.com/questions/38291983)

**Fix:** Use `WH_MOUSE_LL` / `WH_KEYBOARD_LL` (low-level hooks) instead.
Hooks are process-global callbacks; they require no HWND and always fire.

```csharp
_mouseHook = SetWindowsHookEx(WH_MOUSE_LL, MouseHookCallback, GetModuleHandle(null), 0);
```

---

## 6  `ClipCursor` to a 1×1 pixel box causes zero deltas in `RAWMOUSE`

**What happened:** Clipped cursor to `{cx, cy, cx+1, cy+1}` to prevent drift.
`RAWMOUSE.lLastX` and `lLastY` reported 0 for all movement.

**Why:** When `ClipCursor` confines the cursor to a rect it cannot leave,
some Windows driver implementations report the **clipped** (zero) delta
rather than the hardware delta.

**Research confirmed:** [StackOverflow — Getting mouse delta while locking cursor with Win32](https://stackoverflow.com/questions/76913600/getting-mouse-movement-delta-while-locking-the-cursor-with-win32)
> "I tried ClipCursor and SetCursorPos but my mouse delta was always zero."

**Fix (Option A — if using raw input):** Use `SetCursorPos` to re-centre after
each move, with a **skip-next-event flag** to discard the re-centering delta.

**Fix (Option B — preferred):** Use `WH_MOUSE_LL`.
The hook callback receives absolute `pt.x/y`; compute delta from last position,
re-centre, skip next. No `ClipCursor` needed.

---

## 7  `EVENT_SYSTEM_FOREGROUND` hook exits play mode on every CDP mouse event

**What happened:** Installed `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` to exit
play mode on Alt+Tab. Play mode exited on the **first mouse move**.

**Why:** WebView2 (Chromium) calls `SetForegroundWindow` on its own HWND every
time it receives a CDP `Input.dispatchMouseEvent`.
That fires `EVENT_SYSTEM_FOREGROUND` with the WebView2 process window —
not our wallpaper HWND — so the hook always saw "different window → exit".

**Fix:** Remove `SetWinEventHook` entirely for play mode exit.
Handle Alt+Tab detection inside `WH_KEYBOARD_LL` instead (see §8).

---

## 8  CDP `Input.dispatchMouseEvent` ignores `movementX`/`movementY`

**What happened:** Sent CDP `mouseMoved` events with `movementX` and `movementY`
fields. JavaScript `e.movementX` was always 0 — cube never rotated.

**Why:** The Chrome DevTools Protocol spec for `Input.dispatchMouseEvent` does
**not** include `movementX`/`movementY` as recognised parameters.
The browser ignores unknown fields; `e.movementX` defaults to 0 for
synthetic events that don't go through the pointer-lock pipeline.

**Fix:** Use `ExecuteScriptAsync` to dispatch a real `MouseEvent`:

```javascript
document.dispatchEvent(new MouseEvent('mousemove', {
    movementX: dx, movementY: dy, bubbles: true, cancelable: true
}));
```

This creates the event at the JS level where `movementX`/`movementY` are
constructor parameters and are set correctly.

---

## 10  `GetKeyState` returns 0 for modifier keys consumed by your own hook

**What happened:** Keyboard hook checked `GetKeyState(VK_CONTROL)` to detect
Ctrl+Alt+P. It always returned 0 — Ctrl was never detected as held.

**Why:** `GetKeyState` returns the logical key state built from `WM_KEYDOWN`
messages posted to windows. When our hook consumes a Ctrl keydown (returns 1),
no `WM_KEYDOWN` is posted, so the logical state is never updated.
When P fires, `GetKeyState(Ctrl) = 0` even though Ctrl is physically held.

**Fix:** Use `GetAsyncKeyState` for modifier checks inside a keyboard hook.
It reads the physical hardware state directly, independent of message posting.

```csharp
bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0; // physical, not logical
```

---


**What happened:** Registered Ctrl+Alt+P as a global hotkey.
Inside play mode (keyboard hook active), pressing Ctrl+Alt+P did nothing.
`WM_HOTKEY` was never delivered.

**Why:** `WH_KEYBOARD_LL` runs **before** `RegisterHotKey` delivers `WM_HOTKEY`.
When the hook returns non-zero (consuming the key), the hotkey system
never sees the combination and `WM_HOTKEY` is never posted.

**Fix:** Detect the hotkey combination inside the keyboard hook and call the
exit handler directly (do not rely on `WM_HOTKEY` for exit):

```csharp
bool ctrlDown = (GetKeyState(0x11) & 0x8000) != 0;
bool altDown  = (flags & LLKHF_ALTDOWN) != 0;
if (vkCode == 0x50 && ctrlDown && altDown) { OnExitRequested?.Invoke(); return 1; }
```

---

## Summary table

| # | Trap | Root cause | Fix |
|---|---|---|---|
| 1 | WinUI 3 invisible behind icons | DirectComposition breaks on SetParent | WinForms Form for wallpaper host |
| 2 | WebView2 hangs on init | GetResult() blocks before message loop | async OnLoad |
| 3 | COM RPC_E_CHANGED_MODE | No [STAThread] on top-level statements | class-based Main with [STAThread] |
| 4 | World covers only 80 % screen | SetWindowPos needs physical px, Form.Bounds is logical | GetMonitorInfo for physical rect |
| 5 | WM_INPUT never arrives | RIDEV_INPUTSINK broken for WorkerW child | WH_MOUSE_LL / WH_KEYBOARD_LL |
| 6 | Mouse delta always zero | ClipCursor(1×1) suppresses RAWMOUSE delta | Skip-next flag + SetCursorPos, or use WH_MOUSE_LL |
| 7 | Play mode exits on first mouse move | WebView2 calls SetForegroundWindow on CDP input | Remove WinEventHook; use WH_KEYBOARD_LL for Alt+Tab |
| 8 | Cube doesn't rotate from CDP events | CDP dispatchMouseEvent ignores movementX/Y | ExecuteScriptAsync with new MouseEvent |
| 9 | Ctrl+Alt+P can't exit play mode | WH_KEYBOARD_LL consumes key before RegisterHotKey | Handle hotkey combo inside the hook callback |

| 10 | Ctrl+Alt+P modifier miss | GetKeyState returns 0 for hook-consumed modifier | GetAsyncKeyState reads physical hardware state |
| 11 | Keyboard dead after Esc + cursor hidden | BeginInvoke on WorkerW-parented form doesn't fire; hooks + cursor never restored | Unhook immediately inside LL callback; call ExitPlayMode sync; restore foreground with SetForegroundWindow |

---

## 11. Esc keyboard-restore: three root causes (definitive fix)

**Trap:** After Esc exits play mode the keyboard appears stuck � W fires app shortcuts instead of typing, or keys do nothing at all.

**Root cause A � GetAsyncKeyState unreliable inside WH_KEYBOARD_LL callbacks.**
MSDN: *"The callback is called before the asynchronous state of the key is updated. Consequently, the asynchronous state of the key cannot be determined by calling GetAsyncKeyState from within the callback."*
Fix: track Ctrl state manually by watching keydown/keyup for VK codes 0xA2/0xA3/0x11 in the hook. LLKHF_ALTDOWN in the struct flags IS reliable.

**Root cause B � WH_KEYBOARD_LL delivers via SendMessage, blocking the UI thread.**
The hook fires by Windows sending a message to the installing thread. The UI thread is blocked inside SendMessage for the entire callback. Any BeginInvoke/SynchronizationContext.Post/PostMessage queued during this time sits in the queue unprocessed until the callback returns � making every deferred-exit attempt silently a no-op.
Fix: **install hooks on a dedicated background thread** with its own GetMessage/DispatchMessage loop (Microsoft's recommended pattern per LowLevelKeyboardProc remarks). TriggerExit() posts to the captured UI-thread SynchronizationContext, which is free and processes it immediately.

**Root cause C � SetForegroundWindow on exit reset element focus in the previously-active window.**
Calling SetForegroundWindow(prevWindow) even when that window is already foreground sends WM_SETFOCUS/WM_ACTIVATE, resetting its internal element focus (Kiro chat composer loses focus ? W fires a shortcut instead of typing).
Fix: **remove SetForegroundWindow from ExitPlayMode entirely.** The wallpaper window never steals OS focus during play mode, so focus is undisturbed and nothing needs to be restored.
