# Lemnis

A fast, light Windows browser modelled on [Search](https://searchbrowser.app/) (macOS),
built with C#, WPF and Microsoft WebView2.

- Low RAM: shared profile, memory-saving engine switches, aggressive tab sleeping and unloading
- DRM (PlayReady / Widevine via WebView2), passkeys (Windows Hello, phone, security keys)
- Chrome Web Store and Edge Add-ons extensions: open an extension page and press **Add**, or `Ctrl+Shift+E`
- Spaces, pins, Peek, split view, reader, element hider, per-site CSS, themes
- Infinite Folder: a pin folder that follows an RSS/Atom feed and keeps filling itself (`>infinite`)

- Works as a main browser: one window, links from other apps open as tabs, registers for Settings > Default apps (`>default`), F11 full screen

Type `>diag` in the address bar to check DRM, passkeys and real memory use.

## Build

Needs Windows 10/11, the .NET 8 SDK and the WebView2 Runtime.

```
dotnet build
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

**Just want to double-click and go?** Run `make-exe.bat` once (needs the .NET 8 SDK on that PC). It makes a single
`Lemnis.exe` that carries its own .NET: copy it anywhere and double-click, no install and no `dotnet` command.

Double-click `build.bat` (needs the .NET 8 SDK) to build and start it; errors go to `build-errors.txt`.

**Continuing development?** Read [docs/PROJECT_CONTEXT.md](docs/PROJECT_CONTEXT.md) first.

## Project layout

`MainWindow` is one big `partial class` split by feature, so every file is still named `MainWindow.<Feature>.cs`
(the folder only groups them; nothing in the code depends on it). New code: pick the closest folder.

```
App.xaml(.cs), MainWindow.xaml(.cs)   entry point, window layout, startup and theme wiring
Core/                  settings model (Models.cs), startup log + run flags, link hand-off + default-browser registration, extension records
Browser/Shell/         window-level things: extra windows, kiosk, guest, profiles, sessions, crash recovery, updates, speed, tab sleeping, start/home page, panels
Browser/Tabs/          tab menu, groups, archive, drag/reorder, pin drop, split view, tab bounce physics, swipe/gestures
Browser/Navigation/    address bar commands, page and link menus, find, suggestions, shortcuts, error page, protocols, languages
Browser/PageTools/     per-page tools: translate, read aloud, QR, share, screenshots, zoom, fonts, dark mode, media, side panel, site info/settings
Browser/Privacy/       password manager choice, autofill, cookies, cache and data clearing, HTTPS-only, phishing, popups, proxy, secure DNS, PIN lock, Windows Hello
Browser/Library/       bookmarks, reading list, downloads, imports (Chrome, Firefox), folder sync
Browser/Appearance/    membership card, theme gradient (colour dots), Search-style chrome
Browser/Settings/      the Settings window rows and search-engine / speed settings
Browser/Extensions/    extension dock and host, developer tools
docs/                  PROJECT_CONTEXT.md (rules and history), NEXT_PROMPT*.md
installer/             Inno Setup script;  tools/typecheck/  Linux type-check helper
```

**Windows installer from GitHub:** push the project to a GitHub repo, then push a tag such as `v0.14.111` (or run the *build* workflow from the Actions tab). The workflow builds `Lemnis-Setup.exe` with Inno Setup; tags also attach it to a GitHub Release.
