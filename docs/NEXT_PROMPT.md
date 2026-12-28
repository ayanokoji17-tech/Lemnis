> 0.14.122 (owner request, not run on Windows): YouTube ad-skip script and saved payment cards REMOVED (stored cards are purged at startup). Do not add either back.

> 0.14.121 (owner request, not run on Windows): built-in password Vault and baked-in Proton Pass REMOVED. First-run screen picks a password manager extension (MainWindow.PasswordManager.cs). Do not add either back. Older notes below that mention the Vault are history.

> 0.14.129 (not run on Windows): Memory leak fix: _adFilterCores/_imageFilterCores are now weak, so closed/unloaded pages can be collected. Type-checked.

> 0.14.130 (not run on Windows): History is now a tab (lemnis://history, MainWindow.HistoryPage.cs): Ctrl+H, search, day/shift selection, delete selected or all; cap 5000. Type-checked.

> 0.14.131 (not run on Windows): Removed the search suggestions dropdown (inline host completion kept). Type-checked.

> 0.14.132 (not run on Windows): Audio kept playing after a window closed: MainWindow.Closed now calls KillAllViews (tabs, pins, split panes, peek). Type-checked, not run on Windows.

> 0.14.133 (not run on Windows): Two-finger back/forward refined (MainWindow.SwipeNav.cs): badge slides in/eases/pops/fades, commits at finger lift via coast detection, distance 480->300, axis lock in page scripts. Type-checked, not run on Windows.

# NEXT_PROMPT.md — paste this into a new AI chat together with the latest Lemnis zip

I'm continuing "Lemnis" (Windows copy of the Mac browser Search; WPF + WebView2, C# net8.0-windows).
The attached zip is Lemnis-0_14_129.zip. Read PROJECT_CONTEXT.md first (section 1 = my preferences, section 9 = rules,
section 2 = what each version did, newest at the bottom).
I do NOT use GitHub: I download your zip, run build.bat on Windows, and paste build-errors.txt back to you.

## Current version: 0.14.133
Latest: 0.14.120 renamed to Lemnis everywhere (NOT type-checked); 0.14.119 Settings over a snapshot of the page + black-page repaint nudge (NOT type-checked); 0.14.118 Infinite Folder (finished Live Folder: feed parsing, unread, auto refresh, >infinite, Settings buttons; NOT type-checked); 0.14.117 split drop lands on a real page + split mark in tab bar; 0.14.116 pinned sites per Space; 0.14.115 Proton Pass sign-in/upgrade menu; 0.14.114 Space-switch flicker fix + baked Proton Pass; 0.14.113 type-checked OK (dotnet works in the sandbox via apt), workflow Hello fallback; 0.14.112 separate theme per Space; 0.14.111 text colour in Themes + installer workflow. Before that: queue 7 (0.14.98-0.14.110, one session, see PROJECT_CONTEXT.md). Last: Windows Hello (MainWindow.Hello.cs).
NOT type-checked (no dotnet in the sandbox) and NOT run on Windows. If I paste build errors, fix only those first (the 0.14.95 notes tab, 0.14.110 error page, the 0.14.69 split files, 0.14.70 autofill and 0.14.71 caret and 0.14.72 spell-language and 0.14.73 phishing and 0.14.74 extra-window files are the freshest, unbuilt code).

## HOW YOU WORK (read this, it is the most important part)
Work through the queue below IN ORDER, one feature per version, WITHOUT stopping to ask me anything and WITHOUT waiting for my reply
between features. After each feature do ALL of this, then immediately start the next feature:
1. Implement it (smallest change that works; reuse existing helpers; UTF-8, LF endings).
2. Bump <Version> in Lemnis.csproj by one patch number and add a short entry at the end of PROJECT_CONTEXT.md section 2.
3. Type-check if you can (`bash tools/typecheck/run.sh`; needs dotnet + network). Never claim it was built or run on Windows.
4. Tick the item in the queue below, update "Current version" and "Next item" in this file.
5. Zip the whole project (files at the zip root, no bin/obj) as Lemnis-X_Y_Z.zip and give me the zip.
6. Give me THIS prompt as a separate file NEXT_PROMPT_X_Y_Z.md next to the zip (copy of the updated NEXT_PROMPT.md), so that if you hit
   a limit, the next AI can pick up exactly where you stopped.
7. Do NOT wait for my command, and do NOT ask me "shall I continue?": after giving the zip and prompt, start the next feature in the same reply.
   The user said explicitly: never wait for his command after each zip, keep the loop going on its own. Repeat until the queue is empty or you run out of room.
   If you are about to run out of room, finish the current feature, make its zip and prompt, and stop there.

## Queue (second round: things a normal browser has that Lemnis still lacks)
(Queue 1, items 1-10, is finished in 0.14.34.) Already existing, do NOT redo: full-page screenshot (>screenshot), HTTPS-first for typed addresses,
mute button for the media tab, reader mode, tab search, translate, tab groups, startup setting, basic-auth prompt, PDF save, spell check, tab reorder.
11. [x] Mute / unmute ANY tab from its right-click menu (and show a muted icon on the tab)
12. [x] QR code of the current page (page menu + >qr) shown in a small dialog, to scan with a phone  [use NuGet QRCoder 1.4.3, PngByteQRCode]
13. [x] HTTPS-only mode (Settings switch): warn with a full-page interstitial before loading plain http:// sites, "Continue anyway" per site
14. [x] Password generator (page menu + >password): length/symbols options, Copy button
15. [x] Request desktop site / change user agent for this site (page menu toggle, remembered per host)
16. [x] Reading list: save page for later (page menu + >readlater), panel to open/remove, separate from bookmarks
17. [x] Tab hover preview: small card with title + URL (+ thumbnail if cheap) when pointing at a tab
18. [x] Screenshot of the visible area and of a selected region (>shot, >regionshot), copy to clipboard or save
19. [x] Secure DNS (DNS over HTTPS) setting  [UNVERIFIED engine flag, mark it so]
20. [x] Read aloud (speak the page / selection with Windows speech; pause/stop)
21. [x] Lock the browser with a PIN at startup / after idle (Settings)
22. [x] Multiple windows (Ctrl+N, drag a tab out into its own window)
23. [x] Speed (Speedometer 3.1 was 8.49 in 0.14.16, goal 30+, see PROJECT_CONTEXT.md)
24. [x] Offer to save a password after a login form is submitted ("Save password for site?" bar/dialog -> vault)
25. [x] Pop-up blocker: block script pop-ups without a click, "pop-up blocked" toast with "Always allow on this site"
26. [x] Block third-party cookies (Settings switch)
27. [x] Global Privacy Control / Do Not Track signal (Settings switch)
28. [x] Block autoplay with sound everywhere (Settings switch; per-site allow stays)
29. [x] Install site as app: own small window + desktop/Start menu shortcut
30. [x] Customisable keyboard shortcuts (Settings)
31. [x] Font settings: default font + minimum font size
32. [x] Preferred languages for websites (Accept-Language)
33. [x] Proxy settings inside the browser  [engine switch, restart to apply]
34. [x] Profiles with a switcher (Work / Personal), separate data folders

## Queue 3 (gaps a normal browser has; queue 2 is finished in 0.14.70, queue 3 in 0.14.74)
35. [x] Real full-page screenshot (>screenshot / >fullshot via CDP Page.captureScreenshot captureBeyondViewport)
36. [x] Tab menu: Duplicate tab, Close other tabs, Close tabs to the right, Bookmark all tabs
37. [x] Clear browsing data automatically when the browser closes (Settings, choose what)
38. [x] Remember zoom per site
39. [x] Bookmarks bar overflow: "»" menu for the bookmarks that do not fit
40. [x] Guest mode (throwaway window/profile, wiped on close)
41. [x] Picture-in-picture button for the playing video (page menu + >pip)
42. [x] Import bookmarks/passwords from Firefox
43. [x] Search engine management: add own engines, @keyword shortcuts
44. [x] Autofill manager: saved addresses and cards (cards encrypted with DPAPI), fill from a panel
45. [x] Caret browsing (F7) + high-contrast option
46. [x] Several spell-check languages
47. [x] Safe Browsing / phishing protection switch (if an engine switch exists; else document)
48. [x] Extra windows: tabs, history recording, popup blocker  (largest, do last)
## Queue 4 (proposed by the AI; replace with the user's own list if he gives one)
49. [x] Copy link to selected text (text fragment) in the right-click menu
50. [x] (already existed) Open a downloaded file / show in folder buttons in the download toast and panel (check what exists first)
51. [x] Drag a tab onto the Pins grid to pin it
52. [x] Reopen last closed window (Ctrl+Shift+T for windows)
## Queue 5 (user said: all of them, in this order)
53. [x] Share page (Windows share sheet needs WinRT, so: menu with Email link / Copy link / Copy title+link / QR)
54. [x] "Search for selected text" in the right-click menu
55. [x] Force dark mode for web pages (Settings switch)
56. [x] Windows taskbar jump list (New window, New private window)
57. [x] Password breach check (k-anonymity range lookup, only a hash prefix is sent)
58. [x] Mouse gestures (right button + drag: back / forward / close tab / new tab)
59. [x] Energy saver mode (battery: limit background work)
60. [x] Homepage setting + optional Home button
61. [x] Voice search (microphone button, Windows speech recognition)
62. [x] Side panel (reading list, bookmarks, history next to the page)
## Queue 7 (user said: all of them, no server; finished in 0.14.110)
76. [x] Per-site settings page  77. [x] Save page as (mhtml)  78. [x] Back/forward list  79. [x] Import bookmarks from Chrome/Edge (not passwords/history)
80. [x] Download protection (Defender scan)  81. [x] Text-only mode  82. [x] Screenshot editor  83. [x] Per-tab volume  84. [x] Look up selection
85. [x] Tab auto-archive  86. [x] Copied-links history  87. [x] Storage and cache view  88. [x] Windows Hello (see 67)
Not feasible / skip unless asked: cross-device sync (needs a server), Windows Hello / passkeys for the vault (needs a WinRT target framework), in-page translation (no engine API).

## Queue 6 (user said: do the "most useful" gaps first, same loop as before; then "nice to have", then kiosk mode)
63. [x] Per-site data clearing (view page source already existed as Ctrl+U, so it was dropped)
64. [x] Named sessions: save all open tabs under a name, list/reopen/delete them (page menu + >sessions)
65. [x] Bookmarks manager page (reorder by Up/Down buttons, not drag)
66. [x] Folder sync: export/import bookmarks, history, settings to a folder the user picks (OneDrive/Dropbox), manual "Sync now" + optional on start/close (no server)
67. [x] (done in 0.14.110 as Windows Hello) Passkeys / Windows Hello for the vault (needs target net8.0-windows10.0.19041.0; do it last, say clearly it is unverified)
68. [x] Website blocker / focus mode (block listed sites, optional schedule)
69. [x] Find in all open tabs
70. [x] (already existed) Download settings: download folder, ask where to save each file
71. [x] (already existed, ShowPrintUI Browser) Print preview / page setup (check what PrintActive does first)
72. [x] Smooth-scrolling switch (engine flag, restart, UNVERIFIED)
73. [x] Notes / scratchpad tab in the side panel
74. [x] Custom offline / error page in the theme
75. [x] Kiosk mode (--kiosk: fullscreen, no chrome, Esc-Esc or Alt+F4 to leave)

Next item: none. Queue 7 is finished (all items below ticked). FIRST run build.bat and fix build errors; then ask the user for a new list.

## Rules
- Only use WebView2 APIs that exist in the NuGet version in the csproj (1.0.2957.106).
- New dialogs/UI are built in C# (see DialogColors(), MakeDialogButton(), ShowListPanel()); do not hook events inside XAML templates;
  keep hiding WebArea while WPF overlays are open (HWND airspace: WPF cannot draw over a WebView2).
- Keep my preferences: new tabs/windows/Spaces open the custom start page (never a search site), the browser always starts
  maximized on a fresh new tab (no old tabs), Ctrl+T always opens a new tab, sidebar controls stay visible, window buttons top-right,
  low RAM first, split view = drag a tab onto the page: the page under the pointer splits into the half where you drop (left/right/top/bottom),
  corners = quarter, up to 4 panes, no modes; faint theme-coloured preview; thick draggable divider; dragging a divider to the edge dissolves
  that side back into tabs; NO stash / double-swipe (removed in 0.14.70, user found it buggy); single swipe = back/forward.
