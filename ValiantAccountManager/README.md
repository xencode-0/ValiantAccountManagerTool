# Valiant Account Manager

Windows app to run several Roblox accounts at once.

## Run it
1. Install Visual Studio 2022 Community with the ".NET desktop development" workload.
2. Open `ValiantAccountManager.csproj`, press F5 (or Publish > Folder for a normal exe you can pin).
3. Close every Roblox window BEFORE starting the app. It has to start first.

## What it does
- Multi-instance (holds the Roblox singleton lock while the app is open)
- Add accounts through the real Roblox login page (the app never sees your password)
- Accounts and settings are stored encrypted, tied to your Windows user, in %APPDATA%\ValiantAccountManager
  (accounts from the old "RoMulti" version are copied over automatically)
- Launch selected / launch all (MAIN is skipped by "Launch all" unless you tick it), staggered
- Join a game, a private server (full link, share link, or code + place ID), a player, or a server job ID
- Optional: each account in a different public server
- Saved targets: store games / private server links and reload them in one click
- Home: card per running client with live preview, avatar, CPU / memory, Show / Minimize / Close
- Layout menu: Grid, Columns, Rows, Cascade, Focus, Tiny strip, Restore all, Minimize all
- Auto-rejoin when a client closes or crashes (5 tries) and optional Discord alerts with @ping

## Not built yet
GPU meter, Anti-AFK, FPS cap / low graphics, macros, mute on launch, web dashboard.

## Security
A session cookie is full access to the account. Never share the data folder, logs, or screenshots of cookies.

## License keys (optional)
Each user needs a key tied to their own PC, so a key can't be passed around.
1. Run `1-CreateKeys.bat` ONCE. It makes your private key (kept in %APPDATA%\ValiantKeyGen - never share it) and builds the matching public key into the app.
2. Run `3-BuildExe.bat` to make the exe you give out.
3. A friend opens the exe, copies the Machine ID from the window and sends it to you.
4. Run `2-MakeKey.bat`, enter their name, Machine ID and how many days the key lasts (0 = forever), and send them the key it prints.
Keys can also be disabled later: set RevocationUrl in Services/LicenseService.cs to a text file with the Key IDs to block.
