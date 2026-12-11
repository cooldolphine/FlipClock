# Flip Clock

A lightweight flip clock and screen saver for Windows 10, with built-in resolution and orientation controls for multi-monitor setups.

It is a single C# file with no dependencies. You build it with the compiler that already ships with Windows, so there is nothing to install.

##ScreenShots

![Flip clock](screenshots/5.jpg)

![Settings - Clock tab](screenshots/2.jpg,screenshots/3.jpg,screenshots/4.jpg)

## Features

- Flip-style clock with dark tiles, large digits, a split line and an AM/PM label
- Smooth flip animation (can be turned off)
- Date shown under the clock, with a custom date format
- 12-hour or 24-hour time
- Adjustable **clock size** (30-150%) and **date size** (50-250%)
- Custom colors for background, tiles and digits
- Works on multiple screens, and rotates to a stacked layout on portrait screens
- **Display settings:** change the resolution and orientation of each screen from the app, with a 15-second auto-revert if you don't confirm
- **Screen saver mode:** choose which screens show the clock (the others go black), set the idle time, and optionally require sign-in on resume
- Low resource use: the clock wakes once a minute and only runs at about 30 fps during the 0.65 s flip

## Requirements

- Windows 10 (or newer)
- .NET Framework 4.x, which is already included with Windows 10

## Build

1. Download or clone this repository.
2. Double-click `build.bat`.
3. It creates `FlipClock.exe` and `FlipClock.scr` in the same folder.

`build.bat` uses `csc.exe` from `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\`, so no Visual Studio or SDK is needed.

Manual build:

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /out:FlipClock.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll FlipClock.cs
```

## Usage

| Command | What it does |
| --- | --- |
| `FlipClock.exe` | Opens the settings window |
| `FlipClock.exe /run` | Shows the clock on all screens until you press Esc or click |
| `FlipClock.exe /s` | Screen saver mode (closes on any key, click or mouse movement) |
| `FlipClock.exe /c` | Opens the settings window (used by Windows for `.scr` files) |

### Settings window

**Clock tab**
- Clock size and date size sliders
- 24-hour time, flip animation, show date, date format
- Background, tile and digit colors

**Displays tab**
- Pick a resolution and orientation (landscape, portrait, or either one flipped) for each connected screen and press **Apply**
- Windows asks you to confirm. If you don't answer within 15 seconds, the previous setting is restored
- Orientation changes need a graphics driver that supports rotation

**Screen saver tab**
- Choose which screens show the clock (unticked screens go black)
- Idle time in minutes
- **On resume, show the sign-in screen:** require your password, PIN or Windows Hello when waking from the screen saver
- **Set as my screen saver** / **Turn screen saver off**
- **Preview (saver mode)** and **Run clock now** to test your settings

## Installing as a screen saver

1. Open `FlipClock.exe` and go to the **Screen saver** tab.
2. Choose your screens and idle time.
3. Click **Set as my screen saver**.

This copies the app to `%LOCALAPPDATA%\FlipClock\FlipClock.scr` and registers it for your user account. No admin rights are needed. If it doesn't start right away, sign out and back in once.

Windows' own Screen Saver dialog only lists savers stored in `System32`, so this one won't appear in that list. If you want it there, right-click `FlipClock.scr` and choose **Install**.

After rebuilding the app, press **Set as my screen saver** again so the installed copy is updated.

## Where settings are stored

Settings are saved per user in the registry at `HKEY_CURRENT_USER\Software\FlipClock`.

## Uninstall

1. Open the app and click **Turn screen saver off**.
2. Delete the folder `%LOCALAPPDATA%\FlipClock`.
3. Delete the registry key `HKEY_CURRENT_USER\Software\FlipClock` (optional).
4. Delete the downloaded files.

## Troubleshooting

- **Build fails:** make sure `FlipClock.cs` and `build.bat` are in the same folder, then run `build.bat` again and check the error line it prints.
- **Windows SmartScreen warning:** the app is not code-signed, so Windows may warn you the first time you run it. Choose **More info**, then **Run anyway**.
- **Resolution list is missing a mode:** only 32-bit modes of 800x600 or larger are shown.
- **Screen saver doesn't start:** check that the idle time is set, press **Set as my screen saver** again, and sign out and back in.

## Project structure

```
FlipClock.cs   # the whole app
build.bat      # builds FlipClock.exe and FlipClock.scr
README.md
.gitignore
```

