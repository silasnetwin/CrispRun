<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispRun logo">
</p>

<h1 align="center">CrispRun</h1>

<p align="center">
  <strong>Ultra-fast, lightweight Windows 11 command launcher, calculator &amp; unit converter.</strong>
</p>

<p align="center">
  <a href="https://github.com/syphon161/CrispRun/releases/latest"><img src="https://img.shields.io/github/v/release/syphon161/CrispRun?style=flat-square&color=4DD6E8&label=release" alt="Release"></a>
  <a href="https://github.com/syphon161/CrispRun/blob/main/LICENSE"><img src="https://img.shields.io/github/license/syphon161/CrispRun?style=flat-square&color=4DD6E8" alt="License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011-4DD6E8?style=flat-square" alt="Platform">
  <img src="https://img.shields.io/badge/.NET-10.0-4DD6E8?style=flat-square" alt=".NET 10">
  <img src="https://img.shields.io/badge/RAM-~25%20MB%20idle-4DD6E8?style=flat-square" alt="RAM footprint">
</p>

<p align="center">
  A Spotlight / Raycast-inspired launcher for Windows 11 — built native in C# and WinForms for instant startup, zero flicker, and a tiny memory footprint.

> Fork of [silasnetwin/CrispRun](https://github.com/silasnetwin/CrispRun).
</p>

---

## Features

- **Instant launcher bar** — Opens in under 20 ms with a global hotkey, centered at the top third of your active monitor.
- **App & Start Menu search** — Indexes `.lnk`, `.exe`, and UWP / Start Menu apps in the background (Start Menu folders, `shell:AppsFolder`, and Registry App Paths) with real icons, fuzzy matching, and frequency ranking.
- **Live calculator** — Type math directly and get the answer as the top result. Supports `+ - * / ^ %`, parentheses, and functions like `sqrt`, `sin`, `cos`, `tan`, `log`, `ln`.
- **Unit & currency converter** — Convert units offline and currencies with a daily cached rate feed.
- **System commands** — Lock, sleep, restart, shut down, empty the recycle bin, show/copy your local IP, reload the index, or open settings.
- **Web quick search** — Jump to Google, YouTube, or GitHub with short prefixes, or fall back to a web search.
- **Tray-first** — Runs quietly in the system tray with a context menu.
- **Modern dark Fluent look** — Borderless, rounded corners, dark `#141820` UI with a subtle `#2A3447` border, tuned for Windows 11.
- **No bloat** — Native WinForms, no Electron, no WebView2, no background services.

## Plugin Examples

| Type | Example | Result |
|---|---|---|
| Calculator | `145 * 19 + 42` | `2797` |
| Calculator | `(120 / 4)^2` | `900` |
| Calculator | `sqrt(144)` | `12` |
| Units | `10 km in miles` | `6.213712 mi` |
| Units | `75 kg in lbs` | `165.346697 lb` |
| Units | `32 c in f` | `89.6 f` |
| Units | `500 mb in gb` | `0.488281 gb` |
| Units | `2 h in min` | `120 min` |
| Currency | `150 usd in eur` | converted with cached daily rates |
| Currency | `50 eur in chf` | converted with cached daily rates |
| System | `lock` / `sleep` / `shutdown` / `restart` | run the matching system action |
| System | `ip` | shows and copies your local IP |
| Web | `g crisp launcher` | Google search |
| Web | `yt lofi` | YouTube search |
| Web | `gh dotnet/winforms` | GitHub search |

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + Space` | Open / close CrispRun (default, configurable) |
| `↑` / `↓` | Move through results |
| `Enter` | Run the selected result |
| `Tab` | Autocomplete selected result into the search bar |
| `Ctrl + C` | Copy selected/calculated result |
| `Esc` | Close the launcher |

## System Commands

| Command | Action |
|---|---|
| `lock` | Lock the PC |
| `sleep` | Put the PC to sleep |
| `restart` | Restart Windows |
| `shutdown` | Shut down Windows |
| `recycle` / `empty trash` | Empty the Recycle Bin |
| `ip` | Show and copy local IP address |
| `settings` | Open CrispRun settings |
| `reload index` | Rebuild the app index |
| `> ...` | Filter system commands by prefix |

## Settings

CrispRun stores its settings in `%AppData%\CrispRun\settings.json` and currency rates in `%AppData%\CrispRun\rates.json`.

Configurable options:
- Global hotkey (default: `Ctrl + Space`)
- Web search prefixes (`g`, `yt`, `gh`)
- Start with Windows (autostart)

## Performance

CrispRun is designed to stay out of your way:

- **Native WinForms** on .NET 10 — no browser runtime
- **Background app indexing** at startup
- **Debounced search** to keep typing smooth
- **Local-first** calculator and unit conversion
- **Daily cached exchange rates** from `open.er-api.com` (works offline after the first fetch)
- **Low idle footprint** (typically around ~25 MB on a clean idle)

## Build

Requirements:
- Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/syphon161/CrispRun.git
cd CrispRun
dotnet build -c Release
```

Publish a single-file EXE:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

The executable will be at `publish\CrispRun.exe`.

## Project Structure

```text
CrispRun/
├── assets/icon/          # SVG source and logo
├── src/
│   ├── Plugins/          # Calculator, converter, system commands, web search
│   ├── AppIndex.cs       # Start menu / AppsFolder / App Paths indexing
│   ├── LauncherForm.cs   # Spotlight-style launcher UI
│   ├── SettingsForm.cs   # Settings window
│   ├── SearchEngine.cs   # Result ranking and orchestration
│   └── Program.cs        # Single-instance entry point
├── app.ico
├── CrispRun.csproj
└── README.md
```

## License

[MIT](LICENSE)
