# Portal Knights Mod Manager

A small Windows app that installs, updates and removes [my Portal Knights mods](https://github.com/Raevv/portal-knights-mods).
One click per mod, no files to move by hand.

> **Unofficial project.** It is not affiliated with, endorsed by or supported by Keen Games or 505 Games.
> Portal Knights belongs to its owners. This app contains no game files, logos or images.

![The list of mods, with one button for each mod](docs/images/my-mods.png)

## Download

1. Open the [latest release](https://github.com/Raevv/portal-knights-mod-manager/releases/latest).
2. Download `PortalKnightsModManager.exe`.
3. Open it. There is nothing to install.

You need Windows 10 or 11 and the Steam version of the game (made for version 1.7.2).

**Back up your saves before using any mod.** Steam keeps them in `Steam\userdata\<your id>\374040\remote`.

### "Windows protected your PC"

Windows SmartScreen can show this blue window the first time. It does so for new apps that few people have downloaded
and that have no paid signature. This app has none.

To open it anyway: click **More info**, then **Run anyway**.

You do not have to trust me blindly:

- The full source code is on this page, and you can [build the app yourself](#build-it-yourself).
- You can check that your file is the one from the release. Open PowerShell in your download folder and type:

  ```powershell
  Get-FileHash .\PortalKnightsModManager.exe
  ```

  The result must match the SHA-256 in the release notes and in `SHA256SUMS.txt`.

## How to use it

1. **First start:** the app looks for your game in Steam. Check the folder, then click **Show my mods**. If the game is
   not found, click **Browse**, or drop the game folder on the window.
2. **My mods** shows what is installed and what you can add, even if you installed mods by hand before.
3. Click **Install**, **Update** or **Remove** next to a mod. Close the game first.
4. Click **Launch game**.

| First start | After an install |
| --- | --- |
| ![The game folder page](docs/images/first-start.png) | ![A message says that the mod is installed](docs/images/installed.png) |

## What it does to your game folder

- It only changes `dinput8.dll` (the mod loader) and the `mods` folder. Game files and saves are never touched.
- Everything is downloaded and checked (size and SHA-256) before the first file is changed.
- If a step fails, your folder goes back to how it was. This also works after a crash or a power cut.
- Your settings in `mods\config` are kept when you update. When you remove a mod, you choose.
- Mods by other people, such as ReShade, are shown but never changed.
- If another mod already uses `dinput8.dll`, the app asks first, keeps a backup and puts it back when you uninstall.
- Old versions of my mods with other file names are moved to `mods\manager\backup`, not deleted.

## Privacy

The app collects nothing. It only connects to GitHub, to read the mod list, download mods and check for a new version
of the app. Like any website, GitHub sees your IP address.

Your game folder, the downloaded mods and a log are stored in `%LOCALAPPDATA%\PortalKnightsModManager`.

## FAQ

**Can I use it without internet?**
Yes. It uses the mods it downloaded before, or the copy inside the app, and shows "Offline mode".

**It says that the game is running, but I closed it.**
Wait a few seconds: the game can take a moment to close. If it does not help, look for `portal_knights_x64.exe` in the
Task Manager.

**Why does it ask for administrator rights?**
It normally does not. Windows protects some folders, such as `Program Files`. If your game is in one of them, the app
explains it and offers to restart as administrator.

**Drag and drop does not work.**
Windows blocks it when the app runs as administrator. Use **Browse**.

**A mod is shown with "other version".**
You have a file that the app does not know, for example an older version. **Update** installs the current one and keeps
your old file in `mods\manager\backup`.

**It says that my game has another version.**
The mods were made for one version of the game. A mod that does not recognize the game turns itself off.

**Does the app update itself?**
No. It tells you when a new version exists and opens the download page. Mods are updated only when you click.

**How do I remove everything?**
Open **Settings** and click **Uninstall everything**. Then delete the exe and, if you want,
`%LOCALAPPDATA%\PortalKnightsModManager`. The logs of the mods stay in `mods\logs`.

**My antivirus complains.**
The app copies DLL files into a game folder, and the mods work inside the game. Some antivirus programs do not like
that. See the source code and the SHA-256 above.

**Something does not work.**
Click **Copy details** on the error, or **Settings > Open log**, and
[open an issue](https://github.com/Raevv/portal-knights-mod-manager/issues). For a problem inside the game, use the
[page of the mods](https://github.com/Raevv/portal-knights-mods/issues).

## Build it yourself

You need Windows and the [.NET SDK](https://dotnet.microsoft.com/download) 8 or later. Visual Studio is not needed.

```powershell
.\scripts\get-mods.ps1    # downloads the mods for the offline copy, and checks them
.\scripts\test.ps1        # runs the tests on fake game folders
.\scripts\build.ps1       # writes dist\PortalKnightsModManager.exe
```

To try the app without your real game, run `.\scripts\new-fake-game.ps1` and open the shortcut in `fake-game`.

If Windows blocks the scripts, start them with `powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1`.

- `src/ModManager.Core`: finding, downloading, installing and removing mods. No interface.
- `src/ModManager`: the WPF interface. .NET Framework 4.8, one exe, no other library.
- `tests/ModManager.Tests`: the tests.
- [docs/RELEASING.md](docs/RELEASING.md): how a release is made.

## Made with AI

This app was created with the help of Claude, an AI made by Anthropic. The icon and the pictures were drawn for this app.

## License

[MIT](LICENSE). The app also contains a copy of the mods, which include code by other people:
see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
