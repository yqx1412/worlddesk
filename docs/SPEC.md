# WorldDesk: Playable 3D Wallpaper App (Version 1 Spec)

> "WorldDesk" is a working name. Status: draft v0.1, 2026-12-03.

## 1. Summary

WorldDesk is a Windows app that runs an interactive 3D world as the desktop
wallpaper. The user can watch the world as a live background. With one hotkey they
can switch to **play mode** and move around inside it with the keyboard and mouse.

Worlds are web pages (HTML, JavaScript, WebGL or WebGPU). A user can:

1. pick a world from the built-in **library**, or
2. **import** their own world (an HTML file, a folder or a URL).

Version 1 has **no store**: no accounts, no payments and no uploads by creators.

## 2. Why this app

Today's wallpaper apps (Wallpaper Engine, Lively, Sucrose) can show web pages, but
playable worlds are a side feature for them. Our tests with Lively and the
Abyssal Garden demo showed these problems:

| Problem seen | Cause |
|---|---|
| Keys did not move the player | Lively sent key events with an empty or wrong `code` (for example `D` came as `AudioVolumeMute`, `Q` as `MediaTrackPrevious`) |
| The world stayed paused | The page waited for pointer lock and a "Dive in" click, and neither works on a wallpaper |
| Mouse look did not work | Pointer lock is not available behind desktop icons |
| Focus fights | The page called `focus()` / `blur()` and grabbed clicks |
| Heavy load | Large WebGPU scenes use a lot of memory and GPU |

WorldDesk is built around fixing these, so "playable world as wallpaper" just works.

## 3. Goals and non-goals

### Goals (v1)

- G1. Run any web 3D world behind the desktop icons on Windows 10 and 11.
- G2. Play mode through a global hotkey: hide icons, take keyboard and mouse, move
  in the world. The same hotkey exits.
- G3. Correct input: each key arrives with the right `key`, `code` and `keyCode`, and
  the mouse works as a camera without pointer lock.
- G4. Built-in library of 3 to 5 worlds that work out of the box.
- G5. Import a world from a local HTML file, a folder or a URL.
- G6. Auto-patch common blockers (start menus, pointer lock, focus tricks).
- G7. Save power: pause when a full-screen app or game runs, or on battery
  (user setting).
- G8. Safe by default: imported worlds run in a locked-down web view.

### Non-goals (v1)

- Store, accounts, payments, creator uploads, ratings.
- macOS and Linux.
- Multiple monitors (one world on the main monitor only).
- Gamepad, VR and touch.
- Native game engines (Unity, Godot executables) as worlds.

## 4. Users and user stories

| # | As a... | I want to... | So that... |
|---|---|---|---|
| U1 | Casual user | Pick a world from a list and see it at once | My desktop looks alive |
| U2 | Casual user | Press a hotkey and swim or walk around | I can explore during a break |
| U3 | Casual user | Press the hotkey again and get my desktop back | Typing in other apps is safe |
| U4 | Maker | Import my own HTML world | I can use worlds I made with AI tools such as Fable |
| U5 | Maker | Import a URL | I can try a world without downloading it |
| U6 | Laptop user | Let the world pause on battery and in games | My battery and frame rate stay good |
| U7 | Any user | Pick Low, Medium or High detail | It runs on my PC |

## 5. How it works

```
Library / Import --> World Loader --> Patch Layer --> WebView2 (behind icons)
                                                         ^
Global hotkey --> Play Mode Controller --> Input Bridge -+
Power Watcher --> Pause / Resume ------------------------+
Tray menu / Main window --> Settings Store
```

### 5.1 Components

| Component | Job |
|---|---|
| Wallpaper Host | Creates a window and puts it behind the desktop icons (the `WorkerW` layer, the same trick Lively uses). |
| WebView2 | Microsoft Edge's web engine. Renders the world with WebGL or WebGPU. |
| World Loader | Opens a library world or an imported one, and reads its `world.json` if present. |
| Patch Layer | Injects a small script before the page loads to remove common blockers (section 7). |
| Input Bridge | Reads raw keyboard and mouse input and sends clean events into the page (section 6). |
| Play Mode Controller | Turns play mode on and off. Hides icons, routes input and shows a small on-screen hint. |
| Power Watcher | Pauses the world for a full-screen app, a game, battery or a locked screen. |
| Library | Ships the starter worlds and lists imported ones. |
| Settings Store | Saves user choices to a JSON file in `%LOCALAPPDATA%\WorldDesk`. |
| Tray Menu | Quick actions: change world, play mode, pause, detail, settings, quit. |
| Main Window | Library grid, import button and settings pages. |

## 6. Input design

### 6.1 Two modes

| Mode | Keyboard | Mouse | Desktop icons |
|---|---|---|---|
| Watch (default) | Not sent to the world | Moves and clicks on empty desktop are sent | Shown |
| Play | All keys sent to the world, except the exit hotkey | Moves become camera look, clicks are sent | Hidden |

- Default hotkey: `Ctrl + Alt + P` (user can change it). `Esc` also exits play mode.
- While in play mode, a small hint shows for 3 seconds: "Play mode. Ctrl+Alt+P to exit."
- Play mode exits on its own when another window becomes active (for example on
  `Alt + Tab`), so keys never leak into other apps by surprise.

### 6.2 Keyboard

- Read input with Raw Input (`RegisterRawInputDevices`) only while play mode is on.
- Build each event from the virtual-key code and scan code, and fill all three fields:
  `key` (for example `"d"`), `code` (for example `"KeyD"`) and `keyCode` (for example `68`).
- Never send a media key `code` for a letter key. (This is the Lively bug from our tests.)
- Send `keydown`, `keyup` and the `repeat` flag through WebView2's
  `CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent")`, or by
  posting to the page with `PostWebMessageAsJson` plus the patch script, whichever
  testing shows gives the lowest delay.

### 6.3 Key remapping (user keys)

The user can change which key does what, for each world.

- The Input Bridge holds a **remap table** per world: physical key -> key the world
  expects. Example: the user presses `ArrowUp`, the world receives `KeyW`.
- `world.json` `controls` lists the world's actions and default keys, so the app can
  show names like "Swim forward" instead of raw key codes.
- With no `controls` list, the screen shows a plain list of keys the world listened
  for during the import check (recorded by the patch script).
- One physical key can map to one world key. A world key can have up to 2 physical keys.
- Remaps apply only in play mode. The play mode hotkey and `Esc` cannot be remapped away.
- Built-in templates: "World default", "Arrows", "Left-hand (ESDF)". "Reset" returns to the world's defaults.
- Saved in `%LOCALAPPDATA%\WorldDesk\worlds\<id>\keys.json`.

#### Key templates

So the user does not set keys again for every world:

- The user can save any world's keys as a **template** (for example "My keys").
- One template can be marked **default**. It is applied on its own to every new or
  imported world.
- Templates use **standard actions**, not raw keys, so one template fits many worlds:

| Action id | Meaning |
|---|---|
| `move.forward` / `move.back` | Forward, back |
| `move.left` / `move.right` | Left, right |
| `move.up` / `move.down` | Up, down (swim or fly) |
| `move.fast` | Go faster |
| `jump` | Jump |
| `use` | Use, interact |
| `view.1` ... `view.9` | Jump to a viewpoint |
| `menu` | Open the world's menu |
| `sound` | Sound on or off |

- `world.json` `controls` names which action each world key does, for example
  `{ "move.forward": "KeyW", "move.up": "KeyE" }`.
- When a template is applied, each action in the template is matched to the same
  action in the world. Actions the world lacks are skipped. World actions the
  template lacks keep the world's default key.
- A world with no `controls` list gets a guess from the import check: WASD, QE,
  Space and Shift are matched to the standard actions above. The user sees the guess
  and can fix it.
- A per-world change always wins over the template, and it is kept when the
  template changes. "Use template" on that world clears the change.
- Templates are saved in `%LOCALAPPDATA%\WorldDesk\templates\<name>.json`.

```json
{
  "name": "My keys",
  "default": true,
  "keys": {
    "move.forward": ["ArrowUp", "KeyW"],
    "move.back": ["ArrowDown", "KeyS"],
    "move.left": ["ArrowLeft", "KeyA"],
    "move.right": ["ArrowRight", "KeyD"],
    "move.up": ["Space"],
    "move.down": ["ControlLeft"],
    "move.fast": ["ShiftLeft"]
  },
  "mouse": { "lookSpeed": 1.0, "invertY": false }
}
```

Key setup order for a world: **world default -> default template -> the user's per-world changes**.

```json
{ "map": { "ArrowUp": "KeyW", "ArrowDown": "KeyS", "ArrowLeft": "KeyA", "ArrowRight": "KeyD", "Space": "KeyE", "ControlLeft": "KeyQ" } }
```

Mouse options in the same screen: look speed, invert Y.

### 6.4 Mouse

- Watch mode: forward moves and clicks on empty desktop space only.
- Play mode: hide the cursor, keep it near the centre of the screen, and send the
  movement as `movementX` / `movementY` on `mousemove` events. The patch layer makes
  `document.pointerLockElement` report the canvas, so worlds that need pointer lock work.
- The wheel is forwarded in both modes.

## 7. Patch Layer (auto-fix for worlds)

A small script injected with `AddScriptToExecuteOnDocumentCreatedAsync` before any
page script runs. Each fix can be turned off per world in `world.json` or in settings.

| Fix | What it does |
|---|---|
| Key name fix | If an event's `code` is empty or wrong for its `keyCode`, rebuild it (`KeyA`-`KeyZ`, `Digit0`-`Digit9`, `ShiftLeft`, `Escape`, and so on). This is a backup for the Input Bridge. |
| Fake pointer lock | `requestPointerLock()` succeeds at once, `pointerlockchange` fires, and `document.pointerLockElement` returns the element. |
| Fake fullscreen | `requestFullscreen()` resolves with no change, because the wallpaper is already full screen. |
| Focus guard | `focus()` / `blur()` calls on the page do not take focus from the desktop. `document.hasFocus()` returns true in play mode. |
| Auto start | Optional per world: run a JS snippet or click a CSS selector after load (for example the "Dive in" button). |
| Hide elements | Optional per world: CSS selectors to hide (menus, credit buttons, banners). |
| Device hint | Set `navigator.deviceMemory` and a `worlddesk` object so worlds can pick a detail level. |

## 8. World format

A world is a folder (or a single HTML file treated as a folder with one file).

```
my-world/
  index.html        required: entry page
  world.json        optional: settings below
  thumb.jpg         optional: 16:9 picture for the library
```

`world.json`:

```json
{
  "name": "Abyssal Garden",
  "author": "Maksymilian Dendura",
  "license": "MIT",
  "source": "https://github.com/Noniv/abyssal-garden",
  "entry": "index.html",
  "needs": { "webgpu": true },
  "controls": { "move": "WASD", "up": "E", "down": "Q", "fast": "Shift" },
  "patch": {
    "keyNameFix": true,
    "fakePointerLock": true,
    "fakeFullscreen": true,
    "focusGuard": true,
    "autoStart": { "click": "#d" },
    "hide": ["#f", "#o"]
  },
  "detail": { "low": "?q=low", "medium": "?q=medium", "high": "?q=high" }
}
```

All fields are optional. With no `world.json`, every default patch is on, and the
name comes from the page `<title>`.

## 9. Library and import

### 9.1 Library (v1)

- 3 to 5 worlds shipped inside the installer, each with a `world.json` and a thumbnail.
- Candidate: Abyssal Garden (MIT, keep the credit and license file). Its steered
  manta rays from our test (`abyssal-steer.html`) ship as our own changes and are
  marked as such.
- Every world must have a clear license that allows reuse. No world ships without one.

### 9.2 Import

| Source | Steps |
|---|---|
| HTML file | Pick the file. The app copies its folder into `%LOCALAPPDATA%\WorldDesk\worlds\<id>\`. |
| Folder | Pick the folder. The app copies it in. |
| URL | Paste the link. The app saves it as a link-only world; nothing is downloaded. |

After import, the app runs a **check**:
1. Load the page off screen for up to 20 seconds.
2. Report: page loaded, WebGPU needed and found, errors, frame rate.
3. Show "Works", "Works with warnings" or "Failed" with the reason.

Imported worlds always appear in the library under "My worlds". The user can remove
them. Removal deletes the copied folder only.

## 10. Security

Imported pages can run any JavaScript, so they are treated as untrusted.

| Rule | How |
|---|---|
| No file access | Local worlds are served from a virtual host (`SetVirtualHostNameToFolderMapping`, for example `https://world.worlddesk/`) mapped to that world's folder only. No `file://`. |
| No host bridge | No `AddHostObjectToScript`. Web messages from the page are ignored except the small `worlddesk` API (read-only info). |
| Network | Local worlds: network off by default (block via `WebResourceRequested`), with a per-world "Allow internet" switch. URL worlds: allowed, since they need it. |
| No downloads, pop-ups or new windows | Cancel `DownloadStarting` and `NewWindowRequested`. |
| No permissions | Deny camera, microphone, location, notifications and clipboard read. |
| Separate profile | WebView2 user data folder used only by WorldDesk. |
| Input only in play mode | Keys are never sent to the world outside play mode. |

## 11. Performance and power

- Detail levels: Low, Medium, High. Passed to the world through `world.json` `detail`
  or the `worlddesk.detail` value.
- FPS cap: 30, 60 (default) or no cap.
- Auto pause (each one is a setting):
  - another app is full screen or maximized on the wallpaper's monitor;
  - a game is running (full-screen exclusive or a known game process);
  - on battery power;
  - the screen is locked or the display is off.
- Pause works by suspending WebView2 (`TrySuspendAsync`) and resuming on return.
- Memory guard: if the app's memory goes past a limit (default 1.5 GB), drop one
  detail level and reload.

## 12. User interface

| Screen | Contents |
|---|---|
| Library | Grid of world cards (thumbnail, name, "WebGPU" badge). Click to set. Tabs: "Library", "My worlds". |
| Import | "Add file", "Add folder", "Add link", then the check result. |
| World settings | Detail level, patches on or off, allow internet, auto start. |
| Controls | Each action with its key. Click an action, press a new key. Pick a template, "Save as template", reset, look speed, invert Y. |
| Templates | List of templates. Rename, delete, set as default. |
| Settings | Hotkey, auto pause options, FPS cap, start with Windows, language. |
| Tray | Change world, Play mode, Pause, Detail, Settings, Quit. |

Text must be short and plain. First launch shows a 3-step welcome: pick a world,
try play mode, change the hotkey.

## 13. Tech stack

| Part | Choice |
|---|---|
| Language | C# (.NET 8) |
| UI | WinUI 3 (Windows App SDK) |
| Web engine | WebView2 (Evergreen runtime) |
| Install | MSIX, plus a plain installer for users without the Store |
| Settings | JSON in `%LOCALAPPDATA%\WorldDesk` |
| Tests | xUnit for the app, Playwright for worlds (section 14) |

Lively Wallpaper (open source) uses a similar stack and shows how the `WorkerW`
trick works. Check its license before copying any code.

## 14. Testing

| Test | How | Pass |
|---|---|---|
| Behind icons | Set a world on Windows 10 and 11 | World shows, icons on top, no flicker |
| Key names | Test page logs `key`, `code`, `keyCode` for A-Z, 0-9, Shift, Esc, arrows | All three correct for each key |
| Play mode | Hotkey on, WASD moves, hotkey off | No keys reach the world after exit |
| Key remap | Map `ArrowUp` to `KeyW` in Abyssal Garden | Up arrow swims forward; W still works unless removed |
| Default template | Save "My keys" as default, then import a new world | New world uses "My keys" with no setup |
| Per-world change wins | Change one key in a world, then edit the template | That world keeps its own change |
| Alt+Tab safety | Enter play mode, Alt+Tab to Notepad, type | Text goes to Notepad only |
| Pointer lock worlds | Abyssal Garden original `index.html` | Mouse look works with no changes |
| Import check | 10 sample worlds (good, broken, WebGPU, no WebGPU) | Correct verdict for each |
| Pause | Open a full-screen video, then a game | World pauses and resumes |
| Security | Test page tries `file://`, pop-up, download, fetch | All blocked |
| Speed | Playwright monitor script (like `pw-monitor.mjs`) runs each library world 60 s | 60 fps on the reference PC, no errors |
| Memory | Run 1 hour | No steady memory growth |

Reference PC: 8 GB RAM, a mid-range GPU with WebGPU, Windows 11.

## 15. Milestones

| Week | Deliverable |
|---|---|
| 1 | Wallpaper Host and WebView2 behind the icons on one monitor. Tray with Quit. |
| 2 | Input Bridge, play mode hotkey and Patch Layer. Abyssal Garden playable with no edits. |
| 3 | Library screen, import (file, folder, URL) and the import check. |
| 4 | Power Watcher, detail levels, FPS cap, settings and installer. |
| 5 | Test on 5 to 10 PCs, fix bugs, write the help page. Beta release. |

## 16. Risks

| Risk | Impact | Plan |
|---|---|---|
| Wallpaper Engine adds the same features | High | Focus on "playable worlds" and easy import of AI-made worlds |
| Library looks empty | High | Ship 3 to 5 good worlds; make import easy |
| No WebGPU on some PCs | Medium | Check at start, show a clear message, prefer WebGL worlds in the library |
| Windows updates break the `WorkerW` trick | Medium | Fallback window mode; test on preview builds |
| Untrusted world code | Medium | Section 10 rules |
| World licenses | Medium | Ship only worlds with a license that allows reuse, and keep credits |
| Laptop heat and battery | Medium | Auto pause on battery by default, FPS cap |

## 17. Decisions (2026-12-03)

| Topic | Decision |
|---|---|
| Focus | Build a working app first. Price, sales targets and stop rules come later. |
| Pitch | A beautiful wallpaper first. Play mode is a bonus. Edge: any web world just works, and setup and fixes are easy. |
| Imported worlds | The user fixes their own imports. The app helps with the import check and plain error messages. |
| Library worlds | We fix them. Only worlds whose license allows reuse. |
| Security | Promise "sandboxed" (section 10), not "scanned clean". A scan for known bad patterns is extra, not the main guard. |
| GPU | Show a GPU / WebGPU check on first launch and in each world card. |
| Windows breaks | Keep a plain-window fallback mode. Test on Windows preview builds. |
| Team | Solo build. Plan for 2 to 3 months part time; the 5-week plan assumes full time. |
| Later | Paid AI world generation. Not in v1. |
| Fallback | If it doesn't sell, publish on GitHub under the MIT license. |

## 18. Open questions

1. Final app name.
2. Price model for v1: free beta, one-time price, or free with paid world packs later?
3. Default hotkey: `Ctrl + Alt + P` or something else?
4. Which 3 to 5 worlds go in the starter library?
5. Should URL worlds be allowed in v1, or only local files?
6. Microsoft Store, Steam, or our own site for the first release?

## 19. Done means (v1 acceptance)

- A new user installs the app, picks a library world and sees it within 1 minute.
- Play mode works with WASD and mouse look on every library world.
- Abyssal Garden's original `index.html` imports and is playable with no edits.
- No key reaches a world outside play mode.
- All section 14 tests pass on the reference PC.
