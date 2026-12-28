# NEXT_PROMPT.md — paste this into a new AI chat together with the latest Lemnis-SearchEdition<N>.zip

I'm continuing "Lemnis", a Windows 1:1 copy of the Mac browser Search
(searchbrowser.app; read its source at github.com/driceroland/Search), built with
WPF and WebView2. I do NOT use GitHub for this project: I only download your zip,
run build.bat, and paste build-errors.txt back to you. The zip is attached. Read PROJECT_CONTEXT.md first, especially §1
(my preferences), §7 and §9 (rules).

## Next feature
Make these windows match the original Search app exactly: Settings, Vault,
History, Extensions and Diagnostics.

1. Fetch the original's Swift source (Settings.swift and the Vault, History,
   Extensions and Diagnostics views) from github.com/driceroland/Search, plus
   the screenshot in .github/ if there is one.
2. Rebuild Settings with the original's 12 sections, their order, labels and
   spacing. Keep the settings search working (MainWindow.SearchSettings.cs).
3. Rebuild the Vault, History, Extensions (OpenExtensionsWindow) and
   Diagnostics (RunDiagnosticsAsync) windows to look like the originals.
   Window controls stay at the top right.
4. Follow §9: build dialogs in C#, attach events in code (not inside XAML
   templates), keep hiding WebArea while overlays are open.
5. Add settings for the engine switches (ExtensionsEnabled, LowMemoryMode,
   RendererProcessLimit, ExtremeLowMemory, BakedUBlock).

## First, test 0.12.0 (written without a compiler)
Gradient flowing into the top bar, gear next to the window dots, Settings > Card, the first-start name prompt, and the sidebar media card with its visualizer
(see PROJECT_CONTEXT.md section 2, 0.12.0). Paste build errors first.

## Resume protocol (so nothing is lost if you stop mid-way)
- Work ONE window at a time. After each window: update PROJECT_CONTEXT.md §2
  (what is done, what is not), bump <Version> in the csproj, and write the
  full project as Lemnis-SearchEdition<N+1>.zip. Then say which window is next.
- Keep a checklist at the top of §2 of PROJECT_CONTEXT.md:
  [ ] Settings  [ ] Vault  [ ] History  [ ] Extensions  [ ] Diagnostics  [ ] engine switches UI
  Tick each box only when that window is written.
- If I paste the latest zip and this prompt again, read the checklist, skip
  everything already ticked, and continue with the first unticked item.
- When the whole list is done, update §7, and write a new NEXT_PROMPT.md for the
  next feature from §7 (building with build.bat and testing on Windows comes first
  if it has not happened yet).
- If I paste build errors (build-errors.txt), fix ONLY those first before any new feature.
- If there is no dotnet in your sandbox, say so. Never claim it compiles.
