# mavyex

Native (C# / WPF on .NET 10) dual-pane file manager for Windows — a keyboard-first alternative to Explorer and Total Commander.

    .\dev.ps1            # build + run (needs the .NET 10 SDK)

Versions up to 0.1.x were written in Rust (egui); the .NET port keeps the same features, keys and `state.json`.

## Features
- Two panes, multiple tabs per pane, back/forward history per tab, session restore
- Smart path bar: click/Ctrl+L to edit, paste any path (quotes, `%ENV%`, `~`, `file:///`), Tab-completion with suggestions; all favorites (incl. SFTP / FTP / adb) and recent folders drop down at once
- Command palette like VS Code: **Ctrl+Shift+P** opens it with `>` = commands; delete the `>` (or open it with
  **Ctrl+P** / Ctrl+D) to fuzzy-search favorites, open tabs and frequently used folders, or paste a path
- Copy / move / delete (Recycle Bin) / rename / new folder / new file, progress + cancel (Esc), drag between panes, drop from Explorer
- Search in the folder (Ctrl+F), live while you type, matches are highlighted - see below
- Natural sorting, type-ahead jump, real shell icons

## Keys (Total Commander + Explorer hybrid)
| Key | Action |
|---|---|
| Tab | switch pane |
| F5 / F6 | copy / move to other pane |
| Alt+Shift+F5 | pack the selection into a new archive in this folder (`.zip`, or `.tar.gz`/`.tgz`/`.tar`/`.gz` by the name you type) |
| F7 / Shift+F4 | new folder / new file |
| F8, Del / Shift+Del | delete to Recycle Bin / permanently |
| F2, Shift+F6 | rename |
| Alt+Shift+Enter | Windows Properties dialog of the selection (also in the right-click menus) |
| Ctrl+C / X / V | clipboard (inside mavyex) |
| Ctrl+T / W / Shift+T, Ctrl+Tab | new / close / reopen tab, next tab |
| Ctrl+L, Alt+D | edit path |
| F4 | edit the file under the cursor in the external editor (on a folder: edit path) – see *Editing files* |
| Alt+←/→/↑, Backspace | back / forward / up |
| Space, Ins | toggle selection; Ctrl+A / I select all / invert; Shift+arrows range |
| Ctrl+F3..F6 | sort name / ext / date / size |
| Ctrl+H | hidden files; Ctrl+B favorite; Ctrl+U swap panes; Ctrl+Shift+C copy path |
| Ctrl+Shift+P / Ctrl+P | command palette (`>` commands) / go to folder or path |

**Custom shortcuts:** add a `"keys"` object to `%APPDATA%\mavyex\state.json` (while mavyex is closed): action name in
snake_case → shortcuts separated by commas; `""` removes the action's shortcuts. A key you assign there is taken away from
the default action that had it. Action names are the `Act` values in `src/Mavyex/Core/Actions.cs` (`palette`,
`folder_jump`, `new_tab`, `text_compare`, …). Problems are reported in the status bar at startup.
```json
"keys": { "palette": "Ctrl+Shift+P, F1", "folder_jump": "Ctrl+P", "refresh": "Ctrl+R, F5" }
```

## Search (Ctrl+F)
Type to filter the current folder instantly. Mode chips next to the box (or Alt+1..4), Alt+C = match case:

| Mode | What it does |
|---|---|
| Smart | words are combined: plain text = contains, `*.rs` / `?` = wildcard, `!draft` = exclude, `~rdme` = fuzzy, `re:^img_\d+` = regex |
| Fuzzy | letters must appear in order (`rdme` finds `README.md`); best matches first |
| Wildcard | `*` and `?`, whole name; plain text = contains |
| Regex | .NET regular expression, matched anywhere in the name; an invalid pattern turns the box red and keeps the list |

Up/Down/PageUp/PageDown move through the results while the box has focus, Enter opens the selected result,
Tab hands the keyboard to the list, Esc closes the search. Commands work on the results right from the box: F-keys
(F5 copy, F8 delete…), Insert, Ctrl / Alt shortcuts, Delete with the caret at the end of the query, Ctrl+C / Ctrl+X
(files) when no text is selected in the box. Results you rename, delete or move away (F6, drag, cut & paste)
stay in the list until the query changes: renamed ones in *italics*, deleted / moved ones ~~struck through~~ (they
can't be selected for operations).

### Subfolders (Alt+S)
The **Subfolders** chip searches the whole tree below the current folder, in the background; results stream in and
show the path relative to the folder (`src\ui\README.md`). The query is matched against that relative path.
Enter opens a file, or goes into a folder. The count shows `…` while running and `+ (limit)` after 50 000 results.
**Alt+Enter** (or right-click → *Open containing folder*) jumps to the folder of the selected result with the cursor on that file.
Renaming a result (F2) keeps it in the list even if the new name no longer matches the query.
Reparse points / symlinks are not followed, hidden items follow the "show hidden" setting.

A manual **exclude** box appears next to the chip: names or wildcards separated by commas, e.g.
`node_modules, .git, *.tmp`. Nothing is excluded unless you type it; the list is remembered.

### Filters (`:` prefix)
Tokens that start with a colon filter by metadata and combine with the name query and with each other:

| Filter | Meaning |
|---|---|
| `:size>10mb` `:size<1kb` `:size=0` | file size (`b kb mb gb tb`; items that are folders never match) |
| `:age<7d` / `:modified<7d` | modified less than 7 days ago (`min h d w mo y`); `>` = older |
| `:date>2024-01-01` / `:modified<2023-06-01` | modified after / before a date (`=` = that day) |
| `:type=img` / `:type=video,audio` / `:ext=rs,toml` | kind: `img video audio doc archive code dir file` or plain extensions |

Example: `report :type=doc :age<30d :size>100kb`. A malformed filter turns the box red.

### Content search (Alt+T)
The **Content** chip searches *inside* files in all subfolders (4 threads, binary files and files over 8 MB are skipped).
The query is matched per line using the selected mode (Smart / Fuzzy / Wildcard / Regex); each result shows the first
matching line (`12: text  (+3 more)`). Narrow it with filters, e.g. `TODO :ext=rs :age<7d`, and with the exclude box.

## Views and columns
**Alt+V** (or the ☰ button bottom right of a pane) cycles *Details → Compact → Grid*. Grid shows image thumbnails
(png/jpg/gif/bmp/webp/ico/svg) and large shell icons; arrow keys move in 2D there. Right-click the column header or the
view button to choose the columns (Type / Size / Modified). The choice is remembered.

## SFTP (Pageant)
Browse and transfer files on SSH servers; authentication uses the keys loaded in **Pageant** (no passwords or key files are
handled by mavyex). **Ctrl+Shift+K** (or palette → *Connect to SFTP server*) opens the path bar with `sftp://`; type
`sftp://user@host[:port]/path` (a bare `sftp://user@host` opens the home folder) and press Enter.

- Remote folders behave like local ones: tabs, history, breadcrumbs, favorites (★), recents, filter/search by name,
  Quick Look (text, small images), compare panes. The path bar shows them as `sftp:\\user@host\~\dir` (`~` = remote home).
- **Favorites:** the ☆ chip / `Ctrl+B` favorites the current remote folder; right-click any folder (also a server in the
  `sftp:` list) → *Add / remove favorite ★*.
- **Aliases:** right-click → *SFTP alias…* (or palette → *SFTP: set alias for this connection*) gives a server a short name,
  e.g. `prod`. Then type `sftp://prod/var/www`; the alias is shown in tab titles, the `sftp:` list, favorites and recents
  (and the path-bar suggestions also match it). An empty alias removes it. Stored in `state.json`.
- `sftp:` (palette → *SFTP: known connections*, or `..` from a server root) lists servers from your favorites and recents.
- F5 / F6 / drag / clipboard copy and move between a remote and a local folder (both directions, folders recursively,
  progress in the operations window, mtime preserved). Remote → remote is not supported (copy through a local folder).
- New folder / new file / rename / delete work on the server. Delete is always permanent (there is no recycle bin).
- Enter on a remote file downloads a temporary copy and opens it (changes are **not** uploaded back).
- The first connection to a host saves its key fingerprint in `%APPDATA%\mavyex\known_hosts.json`; a changed key is refused.
- Not available remotely: content search (name search in subfolders works but is slow), thumbnails; remote tabs are not
  restored at startup.

## FTP / FTPS
Palette → **Settings: FTP servers** manages the servers: **name**, **URL** (`ftp://host[:port][/start/folder]`,
`ftps://…` for TLS – explicit, port 990 = implicit), **user** (empty = anonymous) and **password**. Passwords are stored
in the **Windows Credential Manager** (*Windows Credentials* → `mavyex:ftp:<name>`), never in `state.json`; leave the
password box empty to keep the saved one. TLS certificates must be trusted by Windows.

- `ftp:` (palette → *FTP: servers*) lists the servers; each opens at its URL's start folder. Paths look like
  `ftp:\name\dir\file`; in the path bar you can also type `ftp://name/dir` or the server's own URL.
- Works like SFTP: tabs, history, favorites, Quick Look, copy / move / drag between FTP and local folders (folders
  recursively, progress + cancel, mtime kept when the server supports MFMT), new folder / file, rename, permanent delete,
  F4 with upload on save. FTP ↔ SFTP / FTP → FTP copies go through a local folder.
- Compare panes (`Ctrl+M`) can't hash files on an FTP server: same size + different date is decided by the date.

## Copy / move: file already exists
Keep both, overwrite, skip, overwrite if newer, or – for text files up to 4 MB, also on servers, devices and in archives –
**Merge…**: the existing file (left) and the new one (right) side by side; for every difference take the existing version
(`1` or click left), the new one (`2` or click right) or both (`3`), `F7` / `F8` move between them, **Ctrl+S** uses the
result. The merged file replaces the existing one (its encoding and line endings are kept); a move then removes the
source. If one of the files changed in the meantime, nothing is written.

A **folder** that already exists offers **Ask for each file**: the folders are merged, new files are copied and every file
that exists in both (subfolders included) gets the same question. Identical files are not asked about (local: by content, otherwise by size and date).

## Android devices (adb)
A device explorer like Android Studio's, through `adb.exe` from the Android SDK Platform-Tools (found via
`ANDROID_HOME` / `ANDROID_SDK_ROOT`, `%LOCALAPPDATA%\Android\Sdk\platform-tools` or `PATH`). Turn on **USB debugging**
on the device and allow the computer when the device asks.

- `adb:` (palette → *Android: devices*) lists the attached devices (USB, Wi-Fi debugging, emulators); each opens at
  `/sdcard`. Paths look like `adb:\<serial>\sdcard\Download`; in the path bar you can also type `adb://<serial>/sdcard`.
- Works like SFTP / FTP: tabs, history, favorites, Quick Look, copy / move / drag between the device and local folders
  (folders recursively, progress + cancel, mtime kept), new folder / file, rename, permanent delete, F4 with upload on
  save. Compare panes (`Ctrl+M`) hashes device files with `sha256sum` on the device.
- **App data (run-as):** `/data/data` (and `/data/user/<n>`) lists the **debuggable** apps (debug builds you installed,
  like Android Studio); inside `/data/data/<package>` everything works as that app (`run-as`): browse, copy both ways,
  edit with F4, rename, delete. Files go through a temp file in `/data/local/tmp`. Apps from the Play Store are not
  debuggable and can't be opened; the app folder itself can't be deleted (only its contents).
- Needs Android 6+ (toybox `find` / `stat`). Root (`adb root` / `su`) is not supported. Device tabs are not restored at
  startup.

## Quick Look, compare, archives
- **F3 – Quick Look:** side panel that follows the cursor: text (first 64 KB), images (png/jpg/gif/bmp/webp/ico),
  folder summaries, zip contents, hex head for binary files. Close with the ✕ or F3 again.
- **Ctrl+M – compare panes:** marks items by name against the other pane: green = only here, orange = newer here,
  red = older here, purple = different size. **Ctrl+Shift+M** selects what is missing/newer/different here;
  **Alt+Shift+S** does that and opens the copy dialog (one-way sync to the other pane). Folders are compared by existence.
- **Ctrl+Shift+D – text compare:** side-by-side diff of two text files in its own window: select two files in one pane, or put the cursor on a
  file in each pane. Changed lines are paired and the changed characters highlighted; **F7 / F8** jump to the previous / next
  difference, checkboxes ignore whitespace / case, Esc closes. Works on local, SFTP and zip-inner files (text only, up to 4 MB).
- **Archives as folders (zip, jar, war, ear, tar, tar.gz / tgz, gz):** Enter on an archive browses it (path bar, search and subfolder search work inside).
  Copy out (F5, drag, clipboard) extracts. Archives are **editable**: copy / move / paste files in, delete, rename,
  new folder / file and F4 all work. The first change extracts the archive into a working copy; when you leave the
  archive (all tabs out of it) mavyex asks **Update archive / Discard changes / Later**, and also before exiting.
  Updating rewrites the archive in its own format (re-compressed with deflate / gzip; dates are kept).
  A plain `.gz` holds one file (shown under the archive name without `.gz`); it can't take more files or folders.
- **Tabs:** drag a tab left/right inside its strip to reorder (the blue mark shows where it lands).
- Slow or network folders load in the background (spinner in the footer); window position/size is remembered.
- Terminals: Alt+Shift+P PowerShell, Alt+Shift+C cmd, Alt+Shift+E Explorer here, Ctrl+Shift+O Windows Terminal.

## Editing files (F4)
**F4** opens the file under the cursor in an external editor. **Ctrl+Shift+P → Settings: editor for F4**:
- **Text files:** one program (Browse… for the .exe, or a name on PATH such as `code`) + arguments for every text file,
  whatever its extension (default: Notepad). Text = no NUL byte at the start of the file.
- **Overrides per extension:** rows of extensions (`md, txt`, `*` = all) → program + arguments, checked first, top to
  bottom; they also work for non-text files (`svg` → Inkscape, `png` → Paint.NET).
- Other non-text files open with the Windows *Edit* action of their type, if there is one.
- Arguments: placeholders `{file}` `{dir}` `{line}`; the file is appended when `{file}` is missing
  (Notepad++: `-n{line} {file}`). Settings from older versions are converted automatically.

Files inside a zip are edited in the archive's working copy (see above).
**SFTP files:** F4 downloads the file, opens the editor and **uploads it back every time you save**
(the status bar confirms each upload).

## Install / command line
Run `mavyex_<version>_x64_setup.exe` (or `mavyex.exe --install`). It installs per user (no admin):
copies to `%LOCALAPPDATA%\Programs\mavyex`, adds that folder to your user PATH, adds a Start menu shortcut and
an "Apps & features" entry. A running installed mavyex is closed first (after asking). `mavyex --uninstall` (or Apps & features) removes it again.

Then, in any **new** terminal:

    mavyex .            # opens the current folder as a new tab in the running mavyex
    mavyex C:\some\dir  # same; starts mavyex if it is not running yet

mavyex is single-instance: a second `mavyex <path>` hands the path to the running window and exits.
If that folder is already open in a tab, it just switches to it.

State lives in `%APPDATA%\mavyex\state.json`.

## Build
Requires the .NET 10 SDK (the published exe needs the .NET 10 Desktop Runtime unless built with `-SelfContained`).

```powershell
.\dev.ps1                         # build + run (stops a running mavyex first)
.\dev.ps1 -DataDir $env:TEMP\mv   # test instance with its own state, next to the installed one
.\dev.ps1 -Watch                  # rebuild + restart on changes
.\release.ps1                     # tests + single-file exe, setup exe and zip into .\release\
.\release.ps1 -SelfContained      # same, with the .NET runtime inside
.\bump-version.ps1                # 0.2.0 -> 0.2.1
dotnet test mavyex.slnx
```

