<p align="center">
  <img src="src/Optimizer.App/Assets/o7-icon.png" width="96" alt="O7 Optimizer">
</p>

<h1 align="center">O7 Optimizer</h1>

<p align="center">
  Keep the apps you care about running, then give a game more of the PC.
</p>

<p align="center">
  <a href="https://github.com/joengs/Optimizer/releases/latest"><strong>Download the latest installer</strong></a>
</p>

O7 Optimizer is a Windows app that keeps your allowlist and locked Windows essentials running, then suspends other background processes so a game can use more CPU and RAM. Suspended apps stay in memory and resume when you switch back to Idle.

Windows cannot run only a game. Core processes such as `csrss.exe`, `lsass.exe`, and `svchost.exe` are never suspended.

## Download

1. Open the [latest release](https://github.com/joengs/Optimizer/releases/latest).
2. Download `O7OptimizerSetup.zip` or `O7OptimizerSetup.exe`.
3. If you downloaded the zip, extract it.
4. Run `O7OptimizerSetup.exe` and approve the administrator prompt.

The installer is self-contained. The other PC does not need the .NET SDK.

Windows SmartScreen may warn because the installer is not code-signed. Choose **More info**, then **Run anyway**, if you trust this download.

## Install

Setup installs O7 Optimizer to `C:\Program Files\O7 Optimizer` and adds a Start menu shortcut.

On the setup screen you can also:

- Create a desktop shortcut
- Turn on **Start O7 Optimizer when Windows starts**

That startup option launches the app minimized to the tray after you sign in. You can change it later in **Settings**.

O7 Optimizer checks this GitHub repo for a newer release when it starts. If one is available, a popup offers to download and install it automatically. You can also use **Check for updates** in Settings.

Uninstall from Windows Settings. Your allowlist and settings in AppData are left in place.

## Requirements

- Windows 10 or Windows 11
- Administrator rights (the app and installer request elevation)
- .NET 8 SDK only if you want to build from source

## Use

1. Open **Allowlist** and add apps that should keep running, such as Steam, Discord, or a launcher.
2. Open **Games** and add the game executables that should trigger auto-boost.
3. Add every app you still need, then switch to **Game Mode**. Auto Game Mode is off by default.
4. Switch back to **Idle** from the window or the tray icon when you are done.
5. Open **Benchmark** to measure the same listed game with Game Mode off, then on. Stay in the same place in both halves.
6. Open **Performance** and press **Start tracking** to watch each logical processor. Tracking stays off until you start it.

If the mouse or keyboard stops responding, press **Ctrl+Shift+F12**.

## Game Mode

Game Mode:

- Suspends processes that are not protected and not on your allowlist
- Switches to a high-performance power plan
- Leaves game priority unchanged so mouse and keyboard input stay responsive
- Optionally pauses Windows Search and SysMain
- Optionally keeps listed games, launchers, and game-folder helpers on physical CPU cores only, one CCD, or both
- Lets each game override those general CPU settings
- Optionally keeps background apps off the game cores, disables core parking, and requests 1 ms timer resolution
- Optionally keeps the game working set in RAM and re-trims suspended apps every 30 seconds
- Optionally prefers the high-performance GPU, asks NVIDIA for maximum performance, and disables fullscreen optimizations for listed games
- Trims RAM from suspended background apps and clears standby memory
- Shows dedicated VRAM use
- Watches for new background processes and suspends those too
- Saves each Game Mode session and the apps that were suspended, viewable on the History page
- Can compare Game Mode Off vs On for a listed game on the Benchmark page, including FPS, stutter, CPU, RAM, and VRAM

Game Mode also keeps these running:

- Apps that currently have a visible window
- The Windows audio engine, shell input hosts, and Xbox input
- Device software for keyboard, mouse, camera, Tobii, and ASUS hotkeys

Windows cannot disable SMT itself. Physical cores only is a software stand-in for that. A game with anti-cheat may need a restart after enabling the CPU limits. Windows also cannot empty another app's VRAM directly; suspending background GPU apps is how video memory is freed.

## Settings

- Switch to Game Mode when a listed game starts
- Switch back to Idle when the game exits
- Pause Windows Search in Game Mode
- Pause SysMain in Game Mode
- Use physical CPU cores only in Game Mode
- Keep the game on one CCD in Game Mode
- Keep background apps off the game cores in Game Mode
- Disable core parking in Game Mode
- Use 1 ms timer resolution in Game Mode
- Keep the game working set in RAM in Game Mode
- Re-trim suspended apps every 30 seconds in Game Mode
- Prefer the high-performance GPU for listed games
- Ask NVIDIA for maximum performance in Game Mode
- Disable fullscreen optimizations for listed games
- Start O7 Optimizer when Windows starts

Minimize the window to keep Game Mode running from the tray. Closing the window switches back to Idle.

## Safety

- Boot-critical processes such as `csrss.exe`, `lsass.exe`, `svchost.exe`, `dwm.exe`, and `explorer.exe` stay locked
- `svchost.exe` is never killed or suspended
- `audiodg.exe` stays running so game and desktop sound keep working
- The default action is suspend, not terminate
- Closing or exiting the app restores the previous state
- The optimizer runs at High priority so Restore and the emergency hotkey stay responsive
- If the app crashes or is ended in Task Manager during Game Mode, a watchdog restores the PC
- A scheduled task named `WindowsGameOptimizerRestore` also checks once a minute in case both processes are gone

Restore immediately with:

```powershell
& "C:\Program Files\O7 Optimizer\Optimizer.exe" --restore
```

## Build from source

```powershell
dotnet build Optimizer.sln
dotnet run --project src/Optimizer.App/Optimizer.App.csproj
```

The first launch asks for administrator approval.

Create the installer with:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

This writes `dist\O7OptimizerSetup.exe`.

## Self-test

```powershell
dotnet run --project src/Optimizer.App/Optimizer.App.csproj -- --self-test "%TEMP%\optimizer-self-test.log"
```

The self-test suspends and restores a dummy process only. It does not boost the whole desktop.
