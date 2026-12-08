# LiquidNotch

A lightweight, customizable **Dynamic Island–style desktop notch for Windows 10/11**, built with **WPF (.NET 8)** and Win32 interop.

LiquidNotch sits unobtrusively at the top center of your screen—designed to pair cleanly with top status bars (such as **YASB**) and tiling window managers (such as **komorebi**)—without ever stealing keyboard focus from your active window.

---

## Features

- **Never Steals Focus:** Runs with `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` so hovering, scrolling, or clicking controls never interrupts games, editors, or tiling window managers.
- **Media Controls & Audio Visualizer:**
  - Integrates with Windows System Media Transport Controls (SMTC) for Spotify, browsers, and local players.
  - Real-time **WASAPI loopback FFT audio bars** (CAVA-style) powered by `NAudio.Wasapi`.
  - Seekable progress bar, repeat-mode cycling, marquee scrolling for long titles, and optional album-art color tinting.
- **Lists & Project Scanner:**
  - Manage multiple lists (e.g., `Projects`, `Tasks`) with stale/dormant age badges.
  - **Quick-Add Pill** (`Ctrl+Alt+A` or `+` button): type anywhere, press `Tab` to cycle lists, `Enter` to add, `Esc` to cancel, or type `/new <Name>` to create a new list.
  - Automatically scans local development folders and tracks project freshness; click any folder-backed item to open it in **VS Code** or **File Explorer**, or `Shift + Drop` files/folders directly onto the notch.
- **File Shelf:** Drag and drop files onto the notch to stage them temporarily, then drag them out into any other app.
- **System Monitor:** Live CPU and RAM usage sparkline graphs.
- **Homelab / Server Panel:** Lightweight TCP port-22 online check, plus SSH integration (`SSH.NET`) to list and restart Docker containers or trigger two-step confirmed Reboot / Shutdown.
- **Calendar & Events:** Compact monthly calendar with upcoming event lookahead and custom recurring events (`events.json`).
- **Idle Animations & Peek:** Animated expressive eyes (blink, look, squint, smile, slash, glint, burst), rocket/UFO fly-by (supports custom ASCII sprites), stale-project nudges, and an optional character peek-in reaction.
- **Mouse-Wheel Volume & Global Hotkeys:** Scroll over the notch or header to adjust system volume with an inline HUD, and jump straight to tabs or Quick-Add from anywhere.
- **Fullscreen Auto-Hide:** Automatically hides during fullscreen games/videos using both Windows shell notification state and window geometry checks.

---

## Requirements

- **Windows 10 (19041+) or Windows 11** (x64)
- **[.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)** (to run) / **.NET 8 SDK** (to build from source)

---

## Build & Install

Clone the repository and build:

```powershell
git clone https://github.com/Elio-AGR/liquid-notch.git
cd liquid-notch
dotnet build -c Release
```

### Local Deploy (Recommended)

Run the included deployment script to publish to `%LOCALAPPDATA%\LiquidNotch\app`, create a **Start Menu shortcut** (so you can launch it from Windows Search), and start the app:

```powershell
powershell -ExecutionPolicy Bypass -File .\deploy.ps1
```

After deploying, press the **Windows key**, type **LiquidNotch**, and press **Enter** anytime to launch it.

> **Tip (Run at Windows startup):** Press `Win + R`, type `shell:startup`, and copy the `LiquidNotch` shortcut from `%APPDATA%\Microsoft\Windows\Start Menu\Programs\` into that folder.

---

## Configuration Tutorial

All user configuration and data files live in **`%APPDATA%\LiquidNotch\`** (outside the repository, so personal settings and credentials are never committed).

Open the config folder quickly by pressing `Win + R` and entering:

```text
%APPDATA%\LiquidNotch
```

### Files in `%APPDATA%\LiquidNotch\`

| File | Purpose |
| :--- | :--- |
| `settings.json` | Main configuration file (auto-created on first run). Comments (`//`) and trailing commas are allowed. |
| `settings.default.json` | Always-up-to-date reference copy of every setting and its default value. |
| `lists.json` | Stored lists and items (auto-reloads if edited by hand). |
| `events.json` | Custom calendar events and holidays (auto-reloads on save). |
| `server.json` | Optional SSH credentials for the Server tab (create manually). |
| `settings.log` | Activity log (restarts, hotkey conflicts, Quick-Add focus diagnostics). |
| `error.log` | Runtime error log. |

> **Live Reload:** When `general.autoRestartOnChange` is `true` (default), saving `settings.json` automatically restarts the installed app with your new settings. Out-of-range values are clamped automatically, and if there is a JSON syntax error, the previous valid settings remain active. Delete `settings.json` at any time to regenerate a clean default copy.

---

### 1. Position, Size & Appearance (`layout` & `look`)

Match the notch to your monitor and top bar (e.g., YASB):

```jsonc
{
  "layout": {
    "topGap": 5,                  // Distance from top edge in px (0–20)
    "horizontalOffset": 0,        // Shift left (-) or right (+) from center in px
    "idleWidth": 190,             // Collapsed width when idle (100–400)
    "playingWidth": 270,          // Collapsed width while music is playing (100–450)
    "collapsedHeight": 30,        // Collapsed height (20–48)
    "expandedWidth": 520,         // Expanded panel width (320–540)
    "expandedHeight": 250,        // Expanded panel height (180–270)
    "maxCornerRadius": 26,        // Corner roundness when expanded (0–40)
    "expandMs": 420,              // Expand animation duration (ms)
    "collapseMs": 260,            // Collapse animation duration (ms)
    "hoverCollapseDelayMs": 300,  // Delay before collapsing after cursor leaves (ms)
    "bounce": 0.35                // Spring overshoot on expand (0–1)
  },
  "look": {
    "glassAlpha": 238,            // Background opacity (0–255; lower = more transparent)
    "colorStrength": 0.0,         // 0 = pure monochrome, 1 = album-art color tint
    "albumInfluence": 1.0,        // How much album-art brightness affects tint (0–3)
    "tintTopGray": 0.07,          // Top gradient shade (0–0.5)
    "tintBottomGray": 0.035,      // Bottom gradient shade (0–0.5)
    "shadow": true,               // Drop shadow under the notch
    "clockFormat": "HH:mm",       // .NET date/time format (e.g. "h:mm tt" for 12-hour)
    "idleDateFormat": "ddd, MMM d",
    "headerDateFormat": "dddd, MMMM d",
    "firstDayOfWeek": "monday"    // "monday" or "sunday"
  }
}
```

### 2. Tabs & Hotkeys (`tabs` & `hotkeys`)

Hide tabs you don't use and customize global shortcuts (leave `""` to disable a hotkey):

```jsonc
{
  "tabs": {
    "start": "media",             // "media", "lists", "shelf", "system", "server", or "calendar"
    "showMedia": true,
    "showLists": true,
    "showShelf": true,
    "showSystem": true,
    "showServer": true,
    "showCalendar": true
  },
  "hotkeys": {
    "enabled": true,
    "toggle": "Ctrl+Alt+N",       // Expand/collapse the notch from anywhere
    "quickAdd": "Ctrl+Alt+A",     // Open the floating Quick-Add input pill
    "lists": "Ctrl+Alt+L",        // Jump directly to a tab (change if another app uses it)
    "media": "",
    "shelf": "",
    "system": "",
    "server": "",
    "calendar": "",
    "autoCollapseSec": 6          // Auto-collapse after cursor leaves (0 = manual toggle only)
  }
}
```

> If a hotkey is already claimed by another app, LiquidNotch shows a toast and logs it in `settings.log`.

### 3. Lists & Automatic Project Scanner (`lists`)

Track tasks and automatically discover local dev projects:

```jsonc
{
  "lists": {
    "enabled": true,
    "defaultLists": ["Projects", "Tasks"],
    "staleAfterDays": 30,         // Shows outlined "stale" badge
    "dormantAfterDays": 90,       // Shows solid "dormant" badge
    "openWith": "vscode",         // "vscode" or "explorer"
    "nudgeFrom": "Projects",      // List used for the idle "nudge" scene ("" = all lists)
    "scanEveryMin": 30,
    "scan": [
      {
        "list": "Projects",
        "root": "C:\\Archive\\dev",
        "mode": "children",       // "children" = every subfolder; "markers" = search for project markers
        "depth": 4,               // Used in "markers" mode (1–8)
        "markers": [],            // Custom marker filenames (empty = built-in defaults like .git, package.json)
        "ignore": ["node_modules", "temp"]
      }
    ]
  }
}
```

**Quick-Add Pill tips (`Ctrl+Alt+A` or `+`):**
- Press `Tab` to switch the target list.
- Type `/new Ideas` and press `Enter` to create a new list named **Ideas**.
- Paste a file or folder path to add a clickable path-linked item.
- Hold `Shift` while dropping files/folders onto the notch to add them to the current list instead of the Shelf.

### 4. Idle Animations, Custom Sprites & Peek (`idle`, `eyes`, `fly`, `peek`)

```jsonc
{
  "idle": {
    "enabled": true,
    "afterSec": 8,
    "sceneSec": 14,
    "clockSec": 20,
    "scenes": ["eyes", "fly"]     // Add "nudge" to periodically surface stale projects
  },
  "fly": {
    "style": "rocket",            // "rocket" or "ufo"
    "durationMs": 3200,
    "bobPx": 2,
    "showTrack": true,
    "showNodes": true
    // Optional custom 2-frame ASCII sprite (max 24x10; "#" = bright, "+" = dim, "." = empty):
    // "spriteA": ["..##..", "######", "..##.."],
    // "spriteB": ["..##..", "######", ".+##+."]
  },
  "peek": {
    "enabled": true,
    "chance": 0.7,                // Probability per eyes scene (0–1)
    "image": "",                  // Full path, or leave empty to use peek.png / peek.jpg in %APPDATA%\LiquidNotch
    "size": 44
  }
}
```

To use a custom peek image, place `peek.png` or `peek.jpg` inside `%APPDATA%\LiquidNotch\` (or set `"image"` to an absolute file path).

### 5. Media, Visualizer & Volume (`media`, `cava`, `marquee`, `volume`)

```jsonc
{
  "cava": {
    "enabled": true,
    "floorDb": -70,               // More negative = more sensitive to quiet audio
    "rangeDb": 55,                // Smaller = bars reach max height sooner
    "tiltDbPerBar": 1.5,          // High-frequency boost per bar
    "minHz": 60,
    "maxHz": 12000,
    "barMaxHeight": 15            // px (4–15)
  },
  "media": {
    "allowSeek": true,
    "showRepeat": true,
    "repeatModes": ["off", "all", "one"],
    "seekHoldMs": 1500,
    "logCapabilities": true
  },
  "marquee": {
    "enabled": true,
    "speedPxPerSec": 30,
    "pauseMs": 1200,
    "returnMs": 500,
    "fadeEdges": true
  },
  "volume": {
    "enabled": true,
    "step": 0.02,                 // 2% per wheel tick
    "invert": false,
    "scrollOnMediaTab": true,
    "scrollOnHeader": true,
    "scrollOnCollapsed": true,
    "showHud": true
  }
}
```

### 6. Fullscreen Detection & Status Bar Compatibility (`fullscreen`)

```jsonc
{
  "fullscreen": {
    "hide": true,
    "guardMs": 500,
    "debounceChecks": 2,
    "useShellState": true,
    "useGeometry": true,
    "keepOnTop": true,            // Keeps the notch above top status bars like YASB
    "ignoreProcesses": [
      "Lively", "wallpaper", "webwallpaper",
      "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp",
      "ShellExperienceHost", "ShellHost", "TextInputHost"
    ]
  }
}
```

> If a live wallpaper or desktop widget triggers false fullscreen hides, add its process name prefix to `ignoreProcesses`.

### 7. Setting Up the Server Tab (`server.json`)

Create **`%APPDATA%\LiquidNotch\server.json`** manually:

```json
{
  "host": "192.168.1.50",
  "user": "ubuntu",
  "keyPath": "C:\\Users\\YourName\\.ssh\\id_ed25519"
}
```

- Use either `keyPath` (recommended, SSH private key) or `password`.
- For Docker container listing and restarting, ensure your SSH user is in the `docker` group on the server.
- For the Reboot / Shutdown buttons, grant passwordless `sudo` for `systemctl reboot` and `systemctl poweroff` (via `visudo`), as LiquidNotch invokes `sudo -n`.
- Polling intervals and confirm timeout can be tuned under `"server"` in `settings.json` (`pingEverySec`, `refreshEverySec`, `confirmSec`).

### 8. Setting Up Calendar Events (`events.json`)

Edit **`%APPDATA%\LiquidNotch\events.json`** (auto-created with sample entries on first run):

```json
[
  { "date": "2026-01-01", "title": "New Year's Day", "yearly": true },
  { "date": "2026-08-17", "title": "Independence Day", "yearly": true },
  { "date": "2026-10-15", "title": "Project Demo", "yearly": false }
]
```

Set `"yearly": true` for recurring annual dates (birthdays, holidays) or `false` for one-off events. Changes reload automatically.

---

## Architecture & Technical Highlights

| Component | Responsibility |
| :--- | :--- |
| `MainWindow.xaml` / `.cs` | Core notch window, morphing animations, tabs, idle scenes, and fullscreen guard. |
| `MainWindow.Features.cs` | Lists UI, global hotkeys, mouse-wheel volume HUD, project scan orchestration, and nudges. |
| `QuickAddWindow.cs` | Borderless topmost input pill with normal WPF focus and an automatic 500 ms fallback to `KeyCapture`. |
| `Services/KeyCapture.cs` | Scoped `WH_KEYBOARD_LL` + `WH_MOUSE_LL` fallback hook (only active while the pill is open and unfocused; passes through modifiers, key-ups, and system shortcuts; auto-disposes on Enter/Esc/outside click/20 s idle). |
| `Services/Win32.cs` | `WS_EX_NOACTIVATE`/`WS_EX_TOOLWINDOW`, topmost z-order maintenance, dual-method fullscreen detection, `AttachThreadInput` foreground helper, and working-set memory trimming. |
| `Services/CavaService.cs` | WASAPI loopback audio capture (`NAudio.Wasapi`) and frequency-band bar computation. |
| `Services/MediaService.cs` | Windows Runtime SMTC session tracking, artwork extraction, and playback control. |
| `Services/ServerService.cs` | Fast TCP port-22 ping and `SSH.NET` Docker/power management. |
| `Services/AppSettings.cs` | JSONC settings loader, range clamping, template generator, and validation. |

---

## Troubleshooting

- **Notch doesn't appear in fullscreen or hides unexpectedly:** Check `fullscreen.ignoreProcesses` in `settings.json`, or temporarily set `"fullscreen": { "hide": false }`.
- **A global hotkey doesn't work:** Check `%APPDATA%\LiquidNotch\settings.log` for `"hotkeys not registered"` and change the conflicting combo in `settings.json`.
- **Settings aren't applying:** Check `settings.log` and `error.log` in `%APPDATA%\LiquidNotch\` for JSON syntax errors (line numbers are reported).
- **Reset to defaults:** Close LiquidNotch, delete `%APPDATA%\LiquidNotch\settings.json`, and launch the app again.
