# Quick_Sab

Quick_Sab is a keyboard-first launcher for Windows (WPF, .NET 6). Press a global hotkey, type a few letters, hit `Enter`: it opens a folder, a URL, runs a command or a multi-line script. On top of the launcher it bundles a few daily developer tools: pinned panels of favourite shortcuts, a git repository picker, `{{variables}}` usable everywhere, an AES encrypt / decrypt window and a package comparison / update tool between two folders.

Everything is stored in a single JSON file, editable from the built-in settings window or by hand.

## Contents

- [Install and run](#install-and-run)
- [The launcher](#the-launcher)
- [Pinned panels](#pinned-panels)
- [Git repository picker](#git-repository-picker)
- [Action types](#action-types)
- [Scripts](#scripts)
- [Variables](#variables)
- [AES encrypt / decrypt](#aes-encrypt--decrypt)
- [Package compare and update](#package-compare-and-update)
- [Settings window](#settings-window)
- [Tray icon](#tray-icon)
- [Configuration file](#configuration-file)
- [Performance notes](#performance-notes)
- [Project structure](#project-structure)

## Install and run

Requirements: Windows 10 / 11 and the .NET 6 Desktop Runtime (or the SDK to build).

```powershell
# Development build
dotnet build
.\bin\Debug\net6.0-windows\Quick_Sab.exe

# Optimised build (ReadyToRun, faster startup)
dotnet publish -c Release -r win-x64 --self-contained false -o publish
.\publish\Quick_Sab.exe
```

Only one instance can run at a time; starting it again shows a message and exits. The app lives in the notification area (see [Tray icon](#tray-icon)). To start it with Windows, put a shortcut to `Quick_Sab.exe` in `shell:startup`.

## The launcher

The main window is a borderless, always-on-top launcher with a large filter box, the list of matching actions below it, and the pinned panels and git repository picker at the bottom.

### Keyboard

| Key                  | Effect                                                                 |
|----------------------|------------------------------------------------------------------------|
| `Ctrl + Alt + Space` | Show / hide the launcher from anywhere (configurable)                  |
| Type text            | Filter the actions                                                     |
| `Enter`              | Run the selected action (the first one if nothing is selected)         |
| `Tab`                | Complete the filter with the selected key                              |
| `Up` / `Down`        | Move in the suggestions (wraps around)                                 |
| `Ctrl + P`           | Pin / unpin the selected suggestion in the first panel                 |
| `Esc`                | Clear the filter; if already empty, hide the launcher                  |

### Filtering and ranking

Matching is case-insensitive. Results are ordered by relevance, keeping the configuration order inside each group:

1. keys that **start with** the text,
2. keys that **contain** the text,
3. actions whose **description or value** contains the text.

Each suggestion row shows the colour of its type, the key, the first line of the value, the description (if any) and a type badge.

### Mouse

- Click a suggestion to run it.
- The 📌 button on a row opens the pin menu (see [Pinned panels](#pinned-panels)).
- Drag the top bar to move the window; the bottom-right grip resizes it.
- Top bar buttons: AES encrypt / decrypt, ⚙ Settings, ✕ Hide.

### Behaviour

- After an action runs, the launcher hides (option *Hide the window automatically after an action runs*).
- The launcher hides when it loses focus, like a classic launcher (option *Hide the window when it loses focus*). Dialogs opened from the launcher do not trigger it.
- If an action fails (path not found, bad URL...), an error message shows the action key and the reason.

## Pinned panels

Panels are named groups of shortcut chips shown at the bottom of the launcher, for one-click access without typing. A chip is coloured by action type, its tooltip shows the value, and clicking it runs the action.

- **Pin:** the 📌 button on a suggestion opens a menu listing every panel (checked = already pinned there). Click a panel to pin / unpin, or choose *Pin to a new panel...*. `Ctrl + P` toggles the selected suggestion in the first panel (created if there is none).
- **Unpin:** the ✕ on a chip.
- **Reorder chips:** drag a chip and drop it on the left or right half of another chip to insert it before or after; a white marker shows the insertion side.
- **Move a chip to another panel:** drop it on that panel's header or empty area (it is appended at the end).
- **Reorder panels:** drag a panel header onto another panel, or right-click the header and use *Move up / Move down*.
- **Create / rename / delete:** *＋ New panel*, then ✎ and ✕ on each panel header (also in the header's right-click menu). Deleting a non-empty panel asks for confirmation.
- Empty panels show a hint; the header shows the number of shortcuts.

Panels can also be managed in *Settings → Panels*. Pinned keys that no longer match an action or script are cleaned up when the settings are saved.

## Git repository picker

The *GIT REPO* combo box at the bottom of the launcher lists the repositories declared in *Settings → Git repositories*.

- The selected repository is available everywhere as `{{CurrentGitRepo}}` (its path), so one action such as `git pull` with working directory `{{CurrentGitRepo}}` works for whichever repository is selected.
- The selection is saved and restored at the next start.
- Double-click the combo box to open the selected repository folder in Explorer.

Repositories are also reachable by position (`{{git_path_1}}`) or by name (`{{git:quick_sab}}`), see [Variables](#variables).

## Action types

Every action has a **Key** (what you type), a **Type**, a **Value** and an optional **Description**. All values, working directories and paths support [variables](#variables).

| Type      | Value                                       | Behaviour |
|-----------|---------------------------------------------|-----------|
| `Share`   | Local folder, UNC share (`\\server\share`) or file | Opens the folder in Explorer. If the value is a file, Explorer opens its folder with the file selected. `%ENV%` variables are expanded. |
| `Web`     | URL                                         | Opens in the default browser. `https://` is added when no scheme is given. |
| `Command` | Command line                                | Runs with `cmd.exe /c`, or `/k` when *Keep cmd open* is checked. Uses the *Working dir* when it exists. |
| `Script`  | Multi-line script (from the *Scripts* tab)  | See [Scripts](#scripts). |

Each type has its own colour, editable in *Settings → Colors*.

## Scripts

Scripts are named multi-line scripts managed in *Settings → Scripts*. They appear in the launcher as `Script` actions under their name, can be filtered, run and pinned like any other action.

| Field                               | Meaning |
|-------------------------------------|---------|
| Name                                | Key typed in the launcher |
| Description                         | Shown in the suggestions |
| Working dir                         | Optional, supports variables (e.g. `{{CurrentGitRepo}}`) |
| Run with                            | `Cmd` (temporary `.bat` run by `cmd.exe`) or `PowerShell` (temporary `.ps1` run with `-ExecutionPolicy Bypass`) |
| Keep window open after execution    | `cmd /k` or PowerShell `-NoExit` |
| Script content                      | The script itself; variables are resolved before it is written |

PowerShell scripts are written in UTF-8 with BOM, so accented characters work.

## Variables

Variables are written `{{name}}` and are resolved in action values, working directories, scripts and package paths. Resolution is recursive (a variable may contain other variables), with a depth guard against loops. Unknown variables are left as is.

| Syntax                         | Replaced by |
|--------------------------------|-------------|
| `{{CurrentGitRepo}}`           | Path of the repository selected in the launcher |
| `{{git_path_1}}`, `{{git_path_2}}`... | Path of the 1st, 2nd... git repository |
| `{{git_name_1}}`...            | Name of the 1st... git repository |
| `{{git:name}}`                 | Path of the git repository named `name` |
| `{{name}}`                     | Path of the git repository named `name`, otherwise the free variable `name` |
| `{{my_variable}}`              | Free variable defined in *Settings → Variables* |
| `{{env:USERPROFILE}}`          | Environment variable |
| `{{PathSource}}` / `{{PathTarget}}` | Source / target folder of the package comparison |

Classic `%ENV%` variables also work in Share paths, working directories and package paths.

## AES encrypt / decrypt

The lock button in the launcher's top bar opens a small AES-256-CBC tool, handy to encrypt or decrypt passwords and connection strings used by your applications.

- Type or paste the input, then **🔒 Encrypt** (plain text → Base64) or **🔓 Decrypt** (Base64 → plain text).
- **⇅ Use result as input** moves the result back to the input, to chain or round-trip.
- **Copy result** copies the output to the clipboard.

The Key (exactly 32 ASCII characters) and IV (exactly 16) are set in *Settings → Crypto (AES)*, with a live character counter and a *Generate random Key + IV* button. The window shows whether a valid pair is configured; the settings refuse to save an invalid pair.

> The Key and IV are stored in clear text in `config.json`. Do not share or commit that file.

## Package compare and update

Compares the packages of a **source** folder with those of a **target** folder and copies the newer ones over. A *package* is any file or folder whose name ends with a version, for example `MyLib_1.2.3`, `tool-2.0.1.zip` or `package_5.2_up`.

Configure it in *Settings → Packages*:

- **Source path** and **Target path**, with *Browse...* and *Open*; both accept variables and `%ENV%`.
- **Package name patterns**: a list of regexes (case-insensitive) that entry names must match. An empty list means all entries. Invalid regexes are reported when saving.
- **Compare...** opens the comparison in its own non-modal window, using the values currently being edited (no need to save first).

### How it compares

- The version is everything after the first separator (`.`, `-`, `_`, space) followed by a digit: `package_5.2_up` → name `package`, version `5.2_up`; `MyLib.1.2.3-beta2` → `MyLib` / `1.2.3-beta2`.
- Entries are matched on base name, extension and kind (file or folder). When a folder holds several versions of the same package, the highest is used.
- Versions compare segment by segment: numerically when both segments are numbers (`1.10` > `1.9`), alphabetically otherwise.

### Comparison window

- Clickable links open the source and target folders.
- One row per source package: name, source version, target version and a coloured status: **Up to date** (green), **Different version** (orange), **Missing in target** (red).
- Rows that are not up to date are pre-checked in the *Update* column.
- **Update selected** asks for confirmation, then for each checked row deletes the old entry in the target and copies the source one (the target folder is created if needed). Updates run in parallel with a progress bar and a live counter; the list refreshes and any errors are listed at the end.
- **Refresh** re-scans both folders.

## Settings window

Open it with the ⚙ button or *Settings...* in the tray menu. Changes apply only on **Save**; **Cancel** discards them. Empty rows are removed on save.

| Tab | Content |
|-----|---------|
| **Actions** | Grid of actions: Key, Type, Value, Description, Working dir, Keep cmd open. *+ Add*, *- Remove*, ▲ / ▼ to reorder (order = display order in the launcher). |
| **Panels** | Panels and their pinned keys; add, remove, rename, reorder. |
| **Git repositories** | Numbered list (Name, Path) used by `{{git_path_N}}`; *+ Browse folder...* adds a repository, ▲ / ▼ reorder. |
| **Variables** | Free `{{name}}` → value pairs. |
| **Hotkey & options** | Global hotkey: Ctrl / Alt / Shift / Win checkboxes plus a key (click the box, then press the key), with a preview; at least one modifier is required. Behaviour options (hide after action, hide on focus lost). Path of `config.json` with *Open folder* and *Open config.json*. |
| **Crypto (AES)** | AES Key and IV with counters and a random generator. |
| **Scripts** | List of scripts and an editor for the selected one. |
| **Packages** | Package compare settings and the *Compare...* button. |
| **Colors** | Colour of each action type (Share, Web, Command, Script) as hex, with a preview and a *Pick...* colour dialog. |

If the hotkey is already used by another application, the launcher shows a ⚠ warning next to it and a tray notification.

## Tray icon

- **Left click:** show / hide the launcher.
- **Right click:** *Show*, *Settings...*, *Open config.json*, *About...*, *Exit*.

Closing the launcher window only hides it; use *Exit* to quit.

## Configuration file

`%AppData%\Quick_Sab\config.json`, created with sample content on first start. It is saved atomically (temporary file then replace), so a crash cannot leave it truncated. If it cannot be read, a warning is shown and defaults are used.

```json
{
  "Hotkey": { "Ctrl": true, "Alt": true, "Shift": false, "Win": false, "Key": "Space" },
  "HideAfterAction": true,
  "HideOnFocusLost": true,
  "Colors": { "Share": "#F59E0B", "Web": "#E41414", "Command": "#3B82F6", "Script": "#A855F7" },
  "GitRepos": [ { "Name": "quick_sab", "Path": "C:\\_Projects\\Quick_Sab" } ],
  "CurrentGitRepo": "C:\\_Projects\\Quick_Sab",
  "Crypto": { "Key": "", "IV": "" },
  "PackageCompare": {
    "SourcePath": "\\\\server\\releases",
    "TargetPath": "{{env:USERPROFILE}}\\packages",
    "Patterns": [ { "Pattern": "^MyLib" } ]
  },
  "Scripts": [
    { "Name": "pull all", "Description": "Fetch and pull", "Shell": "PowerShell",
      "Content": "git fetch --all\ngit pull", "WorkingDirectory": "{{CurrentGitRepo}}", "KeepWindowOpen": true }
  ],
  "Variables": [ { "Name": "branch", "Value": "main" } ],
  "Panels": [
    { "Name": "Favorites", "Keys": [ "google", "projects" ] },
    { "Name": "Git",       "Keys": [ "git status", "pull all" ] }
  ],
  "Items": [
    { "Key": "google",     "Value": "https://www.google.com", "Type": "Web", "Description": "Search engine" },
    { "Key": "projects",   "Value": "C:\\_Projects",           "Type": "Share" },
    { "Key": "git status", "Value": "git status",              "Type": "Command",
      "WorkingDirectory": "{{CurrentGitRepo}}", "KeepWindowOpen": true }
  ]
}
```

Notes:

- Property names are case-insensitive; enums (`Type`, `Shell`) are written as text.
- The hotkey `Key` is a `System.Windows.Input.Key` name: `Space`, `Q`, `F12`, `OemTilde`...
- A script's `Shell` defaults to `Cmd`.
- Older files using a flat `"Pinned": [ ... ]` list are migrated automatically into a panel named *Pinned*.
- Edits made by hand are read at the next start. While the app is running, saving from the settings window overwrites them, so quit Quick_Sab before editing the file by hand.

## Performance notes

Quick_Sab is designed to stay instant with large configuration files: actions and scripts are indexed once per configuration change (dictionary lookup by key), the suggestion list is filtered in a single pass and refreshed with one notification, colour brushes are cached per type, and `config.json` is streamed on read / write. Publishing with `-c Release` enables ReadyToRun and tiered PGO for a faster cold start.

## Project structure

- `App.xaml(.cs)` — startup, single-instance mutex, global error handler, shared styles
- `Models/AppConfig.cs` — configuration model
- `Models/BulkObservableCollection.cs` — collection refilled with a single change notification
- `Services/ConfigService.cs` — JSON load / save, normalisation, legacy migration
- `Services/VariableResolver.cs` — `{{variable}}` substitution
- `Services/ActionExecutor.cs` — Share / Web / Command / Script execution
- `Services/HotkeyManager.cs` — global hotkey (`RegisterHotKey`)
- `Services/CryptoService.cs` — AES-256-CBC
- `Services/PackageCompareService.cs` — package scan, version comparison, parallel update
- `Converters/ActionTypeToBrushConverter.cs` — type → colour (cached)
- `Views/MainWindow.xaml` — launcher (filter, suggestions, panels, drag & drop, git picker, tray)
- `Views/ConfigWindow.xaml` — settings window
- `Views/CryptoWindow.xaml` — AES encrypt / decrypt
- `Views/PackageCompareWindow.xaml` — package comparison
- `Views/AboutWindow.xaml` — about dialog
- `Views/InputDialog.xaml` — small text prompt (panel names)
