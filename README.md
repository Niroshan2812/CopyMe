# ClipVault

A fast, native Windows (.NET 9 WPF) unlimited clipboard manager with system tray integration, global hotkey popup, smart auto-detection, reusable snippets, and offline screenshot OCR.

## Build from Source (After Cloning)

### Prerequisites
- **Windows 10 or 11** (needed for WPF, Win32 clipboard hooks, and built-in offline OCR)
- **.NET 9 SDK** ([verify with `dotnet --version`](https://dotnet.microsoft.com/download/dotnet/9.0))
- *No external NuGet packages required.*

### Steps

```powershell
# 1. Clone the repository and enter the project folder
git clone <your-repo-url>
cd <repo-folder>

# 2. Build the Release executable
dotnet build ClipVault.csproj -c Release

# 3. (Optional) Run the automated self-test
.\bin\Release\net9.0-windows\ClipVault.exe --self-test
```

The compiled executable will be at:
`bin\Release\net9.0-windows\ClipVault.exe`

> Tip: If you are rebuilding over an already-running instance, stop it first with `Stop ClipVault.bat` (or right-click the tray icon → **Exit ClipVault**).

## Quick Start

1. Double-click **`Start ClipVault.bat`** (or run `bin\Release\net9.0-windows\ClipVault.exe`).
2. ClipVault runs quietly in your **system tray** and automatically saves everything you copy.
3. Press **`Ctrl + Shift + V`** anytime to open the floating popup *(if another app already uses that shortcut, ClipVault automatically falls back to `Ctrl + Alt + V`, `Alt + V`, or `Ctrl + Shift + B` — customizable in Settings)*.

> Optional: Add `--tray` as an argument (or enable **Start with Windows** in Settings) to start silently in the system tray.

## Features

- **Unlimited Persistent Folder Storage** — no 25-item limit and nothing is cleared on restart. Everything is saved as real files in `bin\Release\net9.0-windows\Vault\` (changeable in Settings):
  - `text\yyyy-MM\` — copied text, links, emails, code, colors (`.txt`)
  - `rich\yyyy-MM\` — preserved RTF formatting when available (for **Copy Original Format** vs **Plain Text**)
  - `images\yyyy-MM\` — copied images & screenshots (`.png`)
  - `files\yyyy-MM\` — copied file paths list (`.txt`)
  - `archive\` — timestamped backups when you click **Archive Unpinned**
  - `index.json` (+ `index.json.bak` automatic backup)
- **Smart Auto-Detection** — automatically categorizes **Links**, **Code/JSON**, **Colors** (with live swatch + HEX/RGB copy), **Emails**, **Images**, and **Files**.
- **Deduplication** — copying the same item twice bumps it to the top and increments its copy counter (`×2`, `×3`, …) instead of wasting disk space.
- **Pins, Tags & Reusable Snippets** — pin favorites, tag items for instant filtering, or create reusable templates with **`+ Snippet`**.
- **Offline Screenshot OCR** — automatically extracts searchable text from copied images using Windows 10/11 built-in offline OCR (`Windows.Media.Ocr`).
- **Quick Text Transforms** — one-click copy as **Plain Text**, **Trim**, **UPPER**, **lower**, **Title**, **1-Line**, **Pretty JSON**, **Dedupe Lines**, or **Sort Lines**.
- **Privacy Controls** — one-click **Pause** button and automatic skipping of passwords/items flagged private by Windows or password managers.

## Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + Shift + V` | Toggle ClipVault popup (global) |
| `↑` / `↓` | Move selection |
| `Enter` | Copy & auto-paste into previous window |
| `Shift + Enter` | Copy as plain text (no auto-paste) |
| `Ctrl + Enter` | Copy original rich format (if captured) |
| `Ctrl + P` | Pin / Unpin selected item |
| `Delete` | Delete selected item (when not typing in a text box) |
| `Esc` | Hide popup to system tray |

## Install, Stop & Uninstall

No admin rights are required—everything installs per-user into `%LocalAppData%\ClipVault`.

| Action | How |
|---|---|
| **Run (portable)** | Double-click **`Start ClipVault.bat`** |
| **Install** | Double-click **`Install ClipVault.bat`** — copies the app to `%LocalAppData%\ClipVault`, adds Start Menu shortcuts (`ClipVault`, `Stop ClipVault`, `Uninstall ClipVault`), optional Desktop shortcut & auto-start, and registers **ClipVault** in **Windows Settings → Apps → Installed apps** |
| **Stop background app** | Double-click **`Stop ClipVault.bat`**, click **Stop & Exit App** inside **Settings**, right-click the tray icon → **Exit ClipVault**, or run `ClipVault.exe --stop` |
| **Uninstall** | Double-click **`Uninstall ClipVault.bat`**, use the Start Menu **Uninstall ClipVault** shortcut, or uninstall from **Windows Settings → Apps → Installed apps**. Stops any running instance, removes auto-start, shortcuts, and app files, and **asks before deleting** your saved `Vault\` clipboard history |

## Self-Test & Troubleshooting

To re-run the built-in smoke test (verifies smart detection, transforms, storage persistence, deduplication, snippets/tags, archiving, and offline Windows OCR):

```powershell
.\bin\Release\net9.0-windows\ClipVault.exe --self-test
Get-Content .\bin\Release\net9.0-windows\selftest_result.txt
```

- Output should show `SELF-TEST PASSED`.
- If `dotnet build` reports that `ClipVault.exe` is locked by another process, run `Stop ClipVault.bat` first and build again.
