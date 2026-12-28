# Pill Hub

Small useful pills on your Windows taskbar, all in one app. Switch each one on or off, put it where you like, change how it looks, and update with one click. Free, no ads, nothing to sign up for.

<p align="center">
  <a href="https://github.com/asser865/PillHub/releases/download/store/PillHub-Setup.exe"><img src="docs/pictures/download.png" width="380" alt="Download Pill Hub for Windows 10 and 11"></a>
</p>

![The Pill Hub window with the settings of the Net speed pill](docs/pictures/window.png)

## The pills

| Pill | What it does |
| --- | --- |
| **Net speed** | Upload and download speed and the data you used, with a warning when you pass a limit by day, week or month |
| **Prayer times** | The next prayer and how long is left |
| **PhoneSend** | Sends text, photos and files between your PC and your phone through your own Telegram bot |
| **PulsePill** | Processor, memory and graphics use, a memory boost and a cleanup of temporary files |
| **Interlude** | Pauses or lowers your music while another app plays sound, and pauses it at prayer time |

## Install

1. **[Download PillHub-Setup.exe](https://github.com/asser865/PillHub/releases/download/store/PillHub-Setup.exe)**
2. Open it and click **Install**. It needs no administrator rights and nothing else.

![The installer: one switch and one button](docs/pictures/install.png)

**If Windows says "Windows protected your PC":** the installer has no paid signature, so Windows does not know it yet. Choose **More info**, then **Run anyway** if you trust it. Smart App Control on some Windows 11 PCs blocks programs without a signature altogether.

**Without installing:** extract [PillHub.zip](https://github.com/asser865/PillHub/releases/download/store/PillHub.zip) into a folder of your own and start **PillHub.exe**.

**To remove it:** Windows **Settings**, **Apps**, **Pill Hub**, **Uninstall**. Your settings stay unless you choose to delete them too.

Tested on Windows 10. Made for Windows 11 too, but not tested there yet.

## The first time

A short guide opens. It shows five things, and you do each one with real pills: switch one on, add a second, put them together, take one out, and give it a colour. You can skip it. Most pills work at once. These ask for one thing first and tell you what to do:

| Pill | What it needs |
| --- | --- |
| **Prayer times** | Your city |
| **PhoneSend** | A free Telegram bot of your own. Its window walks you through it in about 2 minutes |
| **Interlude** | The name of your music player, if it is not Spotify |

## How to use it

| To | Do this |
| --- | --- |
| Move a pill | Drag it left or right |
| Make two pills share a place | Drag one onto the middle of the other and hold until a ring shows |
| Change between them | Turn the mouse wheel, or click the two dots |
| Take one out again | Press and hold it until it lifts, then drag |
| Keep a pill where it is | Right-click it, **Lock position** |
| Change how pills look | **Look** on the pill's page, or **Settings**, then **Look** for all pills |
| See the guide again | **Settings**, then **Help**, then **Start**. Your pills can be put back as they were at the end |

When the taskbar is full, pills share a place by themselves, so none disappears.

![Net speed and Prayer times share one place](docs/pictures/stack.png)

Updates and new pills show up in the app by themselves. Your settings are kept, and a pill that does not start after an update goes back to the version before.

## For makers

Make a pill, then try it on your taskbar:

```powershell
.\tools\new-pill.ps1 "Coffee timer"
```

```powershell
.\tools\try-pill.ps1 coffee-timer
```

Build the app. The C# compiler that comes with Windows does it, so there is nothing to install:

```powershell
.\build.ps1
```

[Where everything is](docs/folders.md) · [Making a pill](docs/making-a-pill.md) · [Publishing](docs/publishing.md) · [How it works](docs/how-it-works.md) · [What changed](CHANGELOG.md)
