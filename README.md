<h1>WinSpace <img src="docs/icon-128.png" width="44" align="right" alt="WinSpace logo"></h1>

**A fast launcher and toolbox for Windows.** Double-tap `Ctrl` for a quick bar over any app; open the panel for everything else.

- **Launch**: your code projects (with git branch and pending changes), folders, apps (green dot when running) and web links, one click away.
- **Search the whole PC**: apps, folders and files, ranked by what you pick; wildcards like `*.pdf` or `report*2024`; its own fast index of your other drives.
- **Screenshots around the cursor**: one key, no waiting; a small editor to mark them up.
- **Screen recording**: an area (even across displays, movable while recording), a window, a display or all of them; pause, microphone and PC sound; MP4 with Windows' own encoders.
- **Spelling and grammar anywhere you type**: hover a word for fixes, a badge on text boxes, offline grammar with [Harper](https://github.com/Automattic/harper), and **Improve**: a small model rewrites your text on your own PC. Password fields are never touched.
- **World clocks, CPU / memory / GPU, lock button**, and an Appearance page to size and place it all your way.

Everything runs locally: no account, no cloud, no telemetry.

| Panel | Quick bar search |
|---|---|
| ![The panel: clocks, apps, folders and code projects with git status, recent screenshot, CPU, memory and GPU](docs/panel.png) | ![The quick bar with its search menu](docs/quickbar-search.png) |

| Projects & folders menu | Record menu | Review card |
|---|---|---|
| ![Projects and folders menu with git branches](docs/quickbar-menu.png) | ![Record menu: area, last area, window, full screen, all screens](docs/record-menu.png) | ![Spelling and grammar review card](docs/review-card.png) |

<details>
<summary>Settings</summary>

![Settings: Apps & folders](docs/settings-apps.png)
![Settings: Appearance](docs/settings-appearance.png)

</details>

## Install

Download `WinSpace-Setup-<version>.exe` from Releases and run it: it installs for your account only (no admin) and needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (setup tells you if it's missing). Or build it yourself, below.

## Run from source

```powershell
dotnet run --project src\WinSpace.App
```

Or build a release with an installer: see [Building a release](#building-a-release).

The pictures in `docs/` come from `WinSpace.exe --snapshot docs`, which uses made-up demo data. Add `--real` to render your own setup into another folder (keep those out of git).

## Use

| Action | How |
|---|---|
| Quick bar at the cursor | Double-tap `Ctrl`, or ``Alt + ` `` (key left of 1). Change with `hotkeys.doubleTap`: `Ctrl`, `LeftAlt`, `Shift` or `Off` |
| Expanded panel in front | Do it again while the quick bar is open, click the grid button on the quick bar, or left-click the tray icon |
| Send panel back to the desktop | `Esc`, the ↓ button, or click anywhere else |
| Run a quick bar item | Click, or press `1`–`9` while the bar is open |
| Review card (selections) | Select a sentence or paragraph and press `Ctrl + Shift + Z`. If everything is a sure spelling fix it's applied at once; otherwise a card shows your text with marks: green = spelling fixed, amber = check this word, blue = grammar (from Harper, offline). Click a mark or `Tab` to it, `1`–`5` picks, `K` keeps yours, **Apply all** / `Enter` pastes everything, `Esc` cancels. Grammar off with `"grammar": false` |
| Improve writing | **Improve** (`I`) on the review card rewrites the text with [Qwen2.5 1.5B Instruct](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF), on your CPU: about 1–2 s, words it changed highlighted; **Use this** pastes it, **Back to fixes** returns. The model (1.1 GB, checksum-pinned) downloads the first time, after asking. It loads when you click Improve (about 1.2 GB of memory, no CPU while idle) and stays loaded for the time set in Settings (1 minute to Always; 10 minutes by default). Text never leaves your PC. Turn it off in Settings (`"improve": false`), which also frees the memory; delete the model there too |
| Text-box badge | Click into a text box and a small round badge sits on its corner: ✓ = no mistakes, amber number = spelling to fix, blue number = grammar only. It rechecks about a second after you stop typing. Click it to open the review card for the whole box; **Apply all** replaces the box's text (`Ctrl+Z` undoes). Drag it to another spot; the spot is remembered per app. Off with `"badge": false` |
| Hover spell check | Rest the mouse on a misspelled word in the field you're typing in (~0.7 s): a small card offers fixes. Click one to replace the word, add it to your dictionary, or × to dismiss. It never takes focus. Works where apps expose their text to Windows (Notepad, Word, Outlook, Edge, Chrome, most Windows apps); VS Code, many Electron apps and terminals don't, so use the hotkey there. Off with `"hoverCheck": false`; timing with `"hoverDelayMs"` |
| Screenshot around the cursor | `Ctrl + Alt + Z`: every display freezes, box follows the mouse (onto another display or across two), scroll to resize (`Shift` width, `Ctrl` height), click or `Enter` saves and copies, `Esc` cancels |
| Screen recording | `Ctrl + Alt + X` (or the camcorder button in the panel or quick bar, or the tray menu) opens the record menu: **Area** (drag a box, even across displays; drag the outline's edge to move it, before Start or while recording), **Last area** (the box you drew last time, remembered across restarts), **Window** (click an app window; the video follows it as it moves), **Full screen** (click a display), **All screens** (every display in one video, scaled to fit H.264's 4096 px limit). Then an outline and controls appear, saying what will be recorded (the app's name, the display, or the area), with **Start**: nothing records until you press it or the key again. While recording the controls (left out of the video, and so is the quick bar) have **Pause/Resume**, **Stop**, **Microphone**, **PC sound** (turning either on asks first, in a box that's also left out of the video; off with `"confirmSound": false`) and **Discard**; they sit outside the area and move to whichever side of the outline your mouse touches. Saves an MP4 (H.264 + AAC) to `%USERPROFILE%\.winspace\recordings` and copies the file to the clipboard. Built only on Windows' own capture, audio and video encoders |
| Recent shots and recordings | The panel lists your 5 newest screenshots and recordings, newest first, each with a preview (a frame from the video for recordings) and Edit/Play, Copy, Folder and × buttons. Each hides itself 15 minutes after it was made; × hides only that one and never brings an older file back |
| Edit the last screenshot | The panel shows the newest shot: **Edit** opens crop, pen, box, arrow and highlighter with colours; **Save and copy** writes it back. Shots go to `%USERPROFILE%\.winspace\screenshots` (**Folder** button) and are deleted after 7 days (`screenshot.keepDays`, 0 keeps them) |
| Projects & folders menu | The first quick bar button lists every project and folder, grouped ones kept together with their group name. `↑↓` to move, `Enter` to open. While it's on, projects and folders aren't separate icons on the bar. Turn off in Settings → General |
| PC search | Start typing on the quick bar (or in the menu). Results come in stages: your saved items and Start-menu apps instantly, then files and folders from Windows' search index (your user folders) and WinSpace's own index of your other drives (D:\, E:\…, rebuilt in the background in about a second, saved in `%USERPROFILE%\.winspace\file-index.bin`). Wildcards work: `*.pdf`, `report*2024`, `q?.xlsx`. Shown as Best match, then Apps, Projects, Folders, Files. Picks are remembered with what you typed, so they rise next time; history is kept in `%USERPROFILE%\.winspace\search-history.json` and can be cleared in Settings |
| Terminals | Windows Terminal, PowerShell and Git Bash sit with the other apps as icons in the panel's Apps section. Each click opens a new window in your home folder. Projects and folders with the same `group` form their own row of icons |
| Fix spelling | `Ctrl + Shift + Z` in a text field: fixes the selected text, or the word before the cursor. Anywhere else (desktop, Explorer, a web page, terminals) the same key takes a screenshot; turn that off with `"screenshotWhenNoText": false`, and list editors that don't report their text fields in `"textApps"` (VS Code, Cursor, Obsidian and Notion are already there). Sure fixes are applied at once; when two words are close (e.g. from/form) a pop-up asks: `1`–`5` or `Enter` picks, `A` adds the word to your dictionary (`spelling.neverChange`), `Esc` keeps it. A note shows what changed; `Ctrl+Z` undoes. URLs, paths, code, ACRONYMS and camelCase are never touched. Off in terminals and password managers (`spelling.excludedApps`). Order: your never-change words, your `spelling.typos`, an 82,000-word frequency list, Wikipedia's common misspellings, the Windows spell checker |
| Lock PC | Lock button on the quick bar or the panel's header |
| Panel header | Reload settings, screenshot, screenshots folder, lock, settings, and ↓ to send the panel back. Hover the WinSpace title for the shortcut keys |
| Settings | Gear button on the panel, or **Settings…** in the tray menu: General, Shortcuts (click a box and press the keys), Apps & folders (add, browse, reorder, quick bar, groups), Clocks (any time zone), Screenshots, Spelling & grammar. **Save** applies at once. Advanced: **Open settings file** (`%USERPROFILE%\.winspace\settings.json`) |
| Start with Windows / Exit | Right-click the tray icon. WinSpace has no taskbar button; left-click the tray icon to open the panel |

Apps show a green dot when running. Clicking a running app brings its window forward; clicking a stopped one starts it minimised.

## Settings file

```jsonc
{
  "hotkeys": { "quickBar": "Alt+`", "doubleTap": "Ctrl", "screenshot": "Ctrl+Alt+Z", "record": "Ctrl+Alt+X", "fixSpelling": "Ctrl+Shift+Z" },
  "spelling": { "language": "en-US", "typos": { "teh": "the" }, "neverChange": [ "kubectl" ], "excludedApps": [ "WindowsTerminal", "KeePassXC" ] },
  "screenshot": { "width": 800, "height": 450, "saveFolder": "%USERPROFILE%\\Pictures\\Screenshots\\WinSpace", "copyToClipboard": true },
  "use24HourClock": true,
  "showPanelOnDesktop": true,
  "clocks": [ { "label": "Tokyo", "timeZoneId": "Asia/Tokyo" } ],
  "items": [
    { "name": "my-api", "kind": "Project", "path": "E:\\code\\my-api", "onQuickBar": true },
    { "name": "Downloads", "kind": "Folder", "path": "%USERPROFILE%\\Downloads" },
    { "name": "Docker", "kind": "App", "path": "%ProgramFiles%\\Docker\\Docker\\Docker Desktop.exe", "processName": "Docker Desktop", "startMinimized": true, "onQuickBar": true },
    { "name": "Git Bash", "kind": "App", "path": "%ProgramFiles%\\Git\\git-bash.exe", "arguments": "--cd-to-home", "newWindow": true, "group": "Terminals" }
  ]
}
```

`kind` is `Project` (opens in VS Code), `Folder`, `App` or `Url`. Time zones accept IANA (`Asia/Kolkata`) or Windows names (`India Standard Time`). Errors go to `%USERPROFILE%\.winspace\winspace.log`.

## Develop

```powershell
dotnet test
dotnet run --project src\WinSpace.App -- --snapshot .\snap   # renders the quick bar and panel to PNGs
dotnet run --project src\WinSpace.App -- --fix-text "teh speling" out.txt   # checks the spell checker
```

- `src/WinSpace.Core` – config, hotkey parsing, clocks, capture geometry, launch planning (unit tested)
- `src/WinSpace.App` – WPF windows, tray, hotkeys, screen capture
- `tests/WinSpace.Tests` – xUnit tests for Core

## Appearance

Settings → Appearance: where the quick bar opens (Free near the mouse, Center, Top or Bottom of the display under the mouse), its drag handle on/off, its size and the search menu height; the panel's width and size; background see-through and rounded corners for both.

## CPU | Memory | GPU

The bottom of the panel shows live CPU, memory and GPU use (every 2 seconds while the panel is open), each with a small bar: blue normal, amber from 60%, red from 85%. Hover for details. GPU is the busiest engine, as Task Manager shows it.

## Building a release

```powershell
.\build-release.ps1
```

Runs the tests, publishes a build for the .NET 10 Desktop Runtime (setup checks for it and links to Microsoft's download if it's missing) and makes, in `artifacts\`:

- `WinSpace-Setup-<version>.exe`: installer for the current user (no admin), into `%LOCALAPPDATA%\Programs\WinSpace`, with a Start menu entry, optional desktop shortcut and optional start with Windows. Uninstall from Windows Settings → Apps; settings in `%USERPROFILE%\.winspace` are kept.
- `WinSpace-<version>-portable.zip`: the same files, run `WinSpace.exe` from anywhere.

The installer is about 24 MB. Needs the .NET 10 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php). Grammar checks need Harper: `.\scripts\get-harper.ps1` downloads the official build and checks it. The version comes from the latest release tag, e.g. `v1.2.0` (or pass `-Version 1.2.0`): you never edit it by hand.

### Releases on GitHub

Every push to `main` runs [the release workflow](.github/workflows/release.yml). It reads the commit messages since the last release ([Conventional Commits](https://www.conventionalcommits.org/), with [go-semantic-release](https://github.com/go-semantic-release/semantic-release)) and, if any call for one, builds and tests on Windows and publishes a release with the installer, the zip and release notes:

| Commit | Release |
|---|---|
| `fix:`, `perf:` | patch: 1.1.0 → 1.1.1 |
| `feat:` | minor: 1.1.0 → 1.2.0 |
| `feat!:` or a `BREAKING CHANGE:` footer | major: 1.1.0 → 2.0.0 |
| `docs:`, `test:`, `build:`, `chore:`, `ci:`, `refactor:` alone | none |

Every downloaded tool is pinned by checksum (`scripts/install-semantic-release.sh`, `scripts/get-harper.ps1`).

## License

[MIT](LICENSE). Bundled third-party parts keep their own licences (Harper: Apache 2.0; LLamaSharp and llama.cpp: MIT; word lists: MIT and CC BY-SA 4.0; the downloaded Qwen2.5 model: Apache 2.0); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
