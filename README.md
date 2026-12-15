# WorldDesk

[![GitHub Stars](https://img.shields.io/github/stars/yqx1412/worlddesk?style=flat&logo=github&label=Stars&color=6366f1)](https://github.com/yqx1412/worlddesk/stargazers)
[![GitHub Release](https://img.shields.io/github/v/release/yqx1412/worlddesk?style=flat&label=Download&color=4f46e5&cacheSeconds=60)](https://github.com/yqx1412/worlddesk/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-818cf8.svg?style=flat)](LICENSE)

Live 3D worlds running behind your desktop icons — like a living wallpaper you can walk into.

![WorldDesk screenshot](assets/screenshot.png)

---

## Download

**[→ Download latest release](https://github.com/yqx1412/worlddesk/releases/latest)**

Requirements: Windows 10 1903 or later · x64 or ARM64 · [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) (pre-installed on Windows 11)

> **SmartScreen note:** Windows may show "unrecognized app" on first run. Click **More info → Run anyway**. This happens because the installer is not yet code-signed.

---

## Features

| Feature | Detail |
|---|---|
| Live worlds | Any HTML/JS scene runs as your wallpaper via WebView2 |
| Library | Browse, import and switch worlds from a sidebar UI |
| Play mode | Press **Ctrl+Alt+P** — WASD + mouse look, icons and taskbar hidden |
| Key bindings | Each world stores its own key map; a global template applies to new imports |
| Mouse sensitivity | Per-world value (1–10 scale) saved with the world |
| Auto-start | Launches at login, waits for the Windows shell before attaching |
| Auto-update | Checks for updates on startup and installs in one click |
| Settings | Detail level, FPS cap, startup toggle, taskbar hide in play mode |

---

## Included worlds

| World | Type |
|---|---|
| **Abyssal Garden** | WebGPU ocean scene (requires a dedicated GPU) |

Import any HTML file or folder as a custom world via **Library → + Import**.

---

## Controls (defaults — all remappable)

| Key | Action |
|---|---|
| W / S / A / D | Move forward / back / left / right |
| E / Q | Move up / down |
| Shift | Move fast |
| Mouse | Look around |
| Ctrl+Alt+P | Toggle play mode |
| Esc | Exit play mode |

---

## Building from source

```
# Prerequisites: .NET 8 SDK, Windows SDK 10.0.19041+
git clone https://github.com/yqx1412/worlddesk.git
cd worlddesk/src/WorldDesk
dotnet build
dotnet run
```

---

## Project layout

```
src/
  WorldDesk/        # Main app (WinForms + WebView2)
    Assets/         # Bundled worlds + AppIcon generator
    Host/           # WallpaperWindow, shell attachment
    Library/        # Sidebar UI (LibraryHtml.cs, MainWindow.cs)
    PlayMode/       # Ctrl+Alt+P controller, input bridge
    Update/         # GitHub release checker + installer launcher
  Installer/        # Inno Setup script + assets
  Branding/         # Source SVG logo files
tests/
  pw-monitor.mjs    # Playwright FPS monitor
```

---

## License

MIT
