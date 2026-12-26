# Pill Hub

Small pills for the Windows taskbar, all in one app. Switch each one on or off, put it where you like, change how it looks, and install updates with one click.

![The Pill Hub window with the settings of the Net speed pill](design/screens/net-speed.png)

## The pills

| Pill | What it shows |
| --- | --- |
| **Net speed** | Upload and download speed, and how much data you used today |
| **Prayer times** | The next prayer and how long is left |
| **PhoneSend** | Sends text, photos and files between the PC and your phone through your own Telegram bot |
| **PulsePill** | Processor, memory and graphics use |
| **Interlude** | Pauses your music or lowers it while another app plays sound |

They work on the taskbar of Windows 10 and 11, also when it is see-through, and on the [Rusty Files](design/dock) dock with a look of their own.

## Install

**[Download PillHub-Setup.exe](https://github.com/asser865/PillHub/releases/download/store/PillHub-Setup.exe)**, open it, and click **Install**. That is all: it needs no administrator rights and nothing else to be installed.

![The installer: one switch and one button](design/screens/install.png)

**If Windows says "Windows protected your PC":** the installer has no paid signature, so Windows does not know it yet. Choose **More info**, then **Run anyway** if you trust it. Some Windows 11 PCs have Smart App Control, which can block programs without a signature altogether.

**To remove it:** Windows **Settings**, **Apps**, **Pill Hub**, **Uninstall**. Your settings and history stay unless you choose to delete them too.

**Without installing:** extract [PillHub.zip](https://github.com/asser865/PillHub/releases/download/store/PillHub.zip) into a folder of your own and start **PillHub.exe** there.

Pill Hub is tested on Windows 10. It is made for Windows 11 too, but not tested there yet.

## Use

- **Move a pill:** drag it left or right. The others make way and go back when there is room again.
- **Lock a pill:** right-click it and choose **Lock position**. It then stays exactly there, whatever happens around it. **Lock all** is in Hub settings.
- **Quick things** are in the right-click menu of each pill. **Lasting settings** are in the hub, on the pill's own page.
- **A pill you already use from another folder:** its page offers **Move it in**, with its settings.
- **New pills and updates** show up in the hub by themselves. Settings are never lost in an update, and a pill that does not start after one goes back to the version before.

## Make your own pill

```powershell
.\new-pill.ps1 "Coffee timer"
```

```powershell
.\try-pill.ps1 coffee-timer
```

The first makes a small working pill in `widgets\coffee-timer`, the second shows it on your taskbar. [How to make a pill](docs/making-a-pill.md) explains the rest, and [how to publish](docs/publishing.md) brings it to everyone.

## Build and test

Nothing has to be installed: the C# compiler that comes with Windows does it.

```powershell
.\build.ps1
```

```powershell
.\tests\all.ps1
```

The first makes `dist\PillHub-Setup.exe`, `dist\PillHub.zip` and `dist\PillHub`. The second also runs every test, in about a minute.

## What is where

| Folder or file | What it holds |
| --- | --- |
| [hub](hub/) | The app: window, tray icon, starting and updating pills |
| [setup](setup/) | The installer |
| [widgets](widgets/) | One folder for each pill |
| [shared](shared/) | What every pill uses: its place on the bar, reading the bar's colour, the link to the hub |
| [sdk](sdk/) | The kit for new pills, and the template they start from |
| [tests](tests/), [tools](tools/) | Tests, measurements, and the scripts that draw pictures |
| [docs](docs/) | [Making a pill](docs/making-a-pill.md), [publishing](docs/publishing.md), [how it works](docs/how-it-works.md) |
| [design](design/) | Research, pictures of every page, every word in the window |
| [CHANGELOG.md](CHANGELOG.md) | What changed in each version |
| [BUILD_PLAN.md](BUILD_PLAN.md), [BACKEND_PLAN.md](BACKEND_PLAN.md) | What it has to be, and the rules behind it |
| [PROGRESS.md](PROGRESS.md), [CLAUDE.md](CLAUDE.md) | Where the work stands, and how it is done |
