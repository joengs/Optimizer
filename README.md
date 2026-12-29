# O7 Optimizer

O7 Optimizer keeps a list of apps you want running, plus locked Windows essentials, then suspends other background processes so a game can use more of the CPU. Suspended apps stay in memory and resume when you restore.

Windows cannot run only a game. Core processes such as `csrss.exe`, `lsass.exe`, and `svchost.exe` are never suspended.

## Requirements

- Windows 10/11
- .NET 8 SDK to build
- Administrator rights (the app requests elevation)

## Build and run

```powershell
dotnet build Optimizer.sln
dotnet run --project src/Optimizer.App/Optimizer.App.csproj
```

The first launch asks for administrator approval.

## Use

1. Open **Allowlist** and add apps that should keep running, such as Steam, Discord, or a launcher.
2. Open **Games** and add the game executables that should trigger auto-boost.
3. Add every app you still need, then switch to **Game Mode**. Auto Game Mode is off by default. Game Mode also trims RAM from background apps.
4. Press **Restore** from the window or the tray icon when you are done. If the mouse stops responding, press **Ctrl+Shift+F12**.

Game Mode:

- Suspends processes that are not protected and not on your allowlist
- Switches to a high-performance power plan
- Leaves game priority unchanged so mouse and keyboard input stay responsive
- Optionally pauses Windows Search and SysMain
- Trims RAM from suspended background apps and clears standby memory
- Shows dedicated VRAM use. Suspending background GPU apps is how video memory is freed; Windows cannot empty another app's VRAM directly
- Watches for new background processes and suspends those too
- Saves each Game Mode session and the apps that were suspended, viewable on the History page
- Never suspends apps that currently have a visible window
- Never suspends the Windows audio engine, shell input hosts, Xbox input, or device software for keyboard, mouse, camera, Tobii, and ASUS hotkeys
- Does not auto-boost a game that was already running when the optimizer opened

If the app crashes or is ended in Task Manager during Game Mode, a watchdog process restores the PC. A scheduled task named `WindowsGameOptimizerRestore` also checks once a minute in case both processes are gone. You can restore immediately with:

```powershell
.\src\Optimizer.App\bin\Debug\net8.0-windows\Optimizer.exe --restore
```

## Safety

- Boot-critical processes such as `csrss.exe`, `lsass.exe`, `svchost.exe`, `dwm.exe`, and `explorer.exe` stay locked
- `svchost.exe` is never killed or suspended
- `audiodg.exe` stays running so game and desktop sound keep working
- The default action is suspend, not terminate
- Closing or exiting the app restores the previous state
- The optimizer runs at High priority so Restore and the emergency hotkey stay responsive
- Killing the app in Task Manager no longer leaves background processes suspended

## Self-test

```powershell
dotnet run --project src/Optimizer.App/Optimizer.App.csproj -- --self-test "%TEMP%\optimizer-self-test.log"
```

The self-test suspends and restores a dummy process only. It does not boost the whole desktop.
