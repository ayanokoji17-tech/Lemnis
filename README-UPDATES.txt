UPDATING LEMNIS WITHOUT GITHUB
==============================
Any website that serves files over https works (Netlify, Cloudflare Pages, your own hosting...).

ONE TIME
1. Make a free site, e.g. on Netlify: https://app.netlify.com/drop  (drag any folder in; you get https://something.netlify.app).
2. Put that address in two places:
   - release.ps1:                       $BaseUrl = 'https://something.netlify.app'
   - Browser/Shell/MainWindow.Update.cs: UpdateLinkUrl = "https://something.netlify.app/latest.json"
3. Build the installer as usual and install that copy. This is the last manual install.

EVERY UPDATE
1. Change the code and raise <Version> in Lemnis.csproj (e.g. 0.14.125).
2. Double-click release.bat. It builds and fills the "site" folder.
3. Upload the contents of "site" to your site (Netlify: open the site > Deploys > drag the "site" folder in).
Everyone gets it the next time they open Lemnis; it installs when they close the app.

NOTES
- The version must be higher than the installed one.
- Whoever can edit your website can push updates to your users, so protect that account (two-factor).


NO WEBSITE AT ALL: USING DROPBOX (or any cloud drive that gives a direct-download link)
-----------------------------------------------------------------------------------
ONE TIME
1. Make a folder in your Dropbox, e.g. Dropbox\LemnisUpdates. In release.ps1 set  $OutDir = 'C:\Users\YOU\Dropbox\LemnisUpdates'
2. Run release.bat once (it makes Lemnis-win-x64.zip and latest.json there). Wait for Dropbox to sync.
3. In Dropbox, right-click each of the two files > Share > Copy link. End each link with  ?dl=1  (change dl=0 to dl=1).
4. Put the link of Lemnis-win-x64.zip in release.ps1:  $ZipUrl = '...'
   Put the link of latest.json in Browser/Shell/MainWindow.Update.cs:  UpdateLinkUrl = "..."
5. Run release.bat again (so latest.json now holds the right zip link), build the installer, install it.
EVERY UPDATE: raise <Version>, double-click release.bat. Dropbox syncs the new files over the old ones and the links stay the same.
NOTE: Dropbox free accounts limit download traffic on shared links; fine for a few users.


SIGNING, STAGED ROLLOUT, ROLLBACK
---------------------------------
SIGNING (do this once, before building the first installer)
  Double-click make-keys.bat. It creates update-private.xml (SECRET, back it up!) and puts the public key in the app.
  After that release.bat signs every update automatically and installed copies reject anything unsigned or tampered with.

STAGED ROLLOUT
  release.bat -Rollout 10            -> about 10% of installs get the update on their next launch
  release.bat -Rollout 100 -KeepBuild  -> open it to everyone (re-uses the same build, only rewrites latest.json)
  release.bat -Rollout 0 -KeepBuild    -> pause: nobody new gets it
  Settings > "Check now" always installs the update, so you can test it yourself first.

ROLLBACK
  - Every update keeps the previous program as Lemnis.previous.exe in the install folder
    (%LocalAppData%\Programs\Lemnis). To go back manually: close Lemnis, delete Lemnis.exe, rename Lemnis.previous.exe to Lemnis.exe.
  - To roll back EVERYONE: put the old code back, raise <Version> above the bad one (e.g. 0.14.126), run release.bat.
    (Updates only go upward, so a rollback is a new, higher version that contains the old code.)
