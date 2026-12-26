# Progress

Rules for using this file are in [CLAUDE.md](CLAUDE.md). Tick a box only after seeing its check pass.

## Now

- **Current step:** none. Version 1.2.1 is published.
- **Last finished:** 9. The repository is public, and the downloads are in its release `store`.
- **Next action:** the open boxes below.
- **Waiting for the user:** D2, the licence, in [BUILD_PLAN.md](BUILD_PLAN.md#3-what-you-still-need-to-decide), agreement with the new window, and a day or two of use.
- **What was checked, and where:** see the boxes below.
- **Last updated:** 26 December 2026

| # | Step | Status |
| --- | --- | --- |
| 0 | Understand the request and the files | Done |
| 1 | Plans and this file | Done |
| 2 | Hub or right-click, for each setting | Done |
| 3 | Design | Drawn and viewed. **The user has not agreed yet** |
| 4 | Build | Done |
| 5 | Test | Done |
| 6 | Measure | Done |
| 7 | Real taskbar | Done for PulsePill and a trial pill. The others wait until they are moved in |
| 8 | Version and changelog | Done |
| 9 | Publish | Done |

**Steps of the template that were left out,** and why:

| Template step | Why not |
| --- | --- |
| Welcome pages, sign-in | There is no account. The page "No pills yet" is enough |
| Sample data for the pages | The real window draws the pictures with the real pills |
| Prototype | The pills existed already and are the proof |
| Battery trial, touch, doubled text | It is a desktop app. Scaling of Windows is covered at 100% and 125% |
| Signing key | The programs are not signed. See D3 |

## What exists today

| Part | Status |
| --- | --- |
| Hub 1.2.1: window, tray icon, updates | Done |
| Installer `PillHub-Setup.exe`, and removing | Done |
| Interlude 1.2.0, NetSpeedPill 1.2.1, PhoneSend 2.2.1, PulsePill 1.3.1 | Done |
| Shared engine for places, and the kit for new pills | Done |
| Online list and downloads | Published on 26 December 2026 |

## Requirements

### Moving and locking

Check: `tests\bar\test.ps1`, on a pretend taskbar and a pretend dock on a hidden desktop.

- [x] A pill is under the pointer while it is dragged
- [x] A locked one cannot be dragged, and stays when apps open, other pills come or go, and after a restart
- [x] Each one is locked by itself, and all together from the hub
- [x] Five pills started together never lie over each other
- [x] On the real Windows 10 taskbar: PulsePill and a trial pill dragged and locked
- [ ] On the real taskbar: NetSpeedPill and PhoneSend, after they are moved in
- [ ] On the real Rusty Files dock
- [ ] On Windows 11

### See-through taskbar

- [x] Contrast at least 4.5:1 on even and 3:1 on busy backgrounds. Check: `tests\bar\Readable.cs`
- [x] No shade where the text can be read without it. The user saw dark edges on version 1.2.0. Check: `tests\bar\Readable.cs`
- [x] Looked at on the user's own see-through taskbar, enlarged

### Installer

Check: `tests\setup.ps1`, in a trial folder.

- [x] One click installs and opens the hub, without administrator rights
- [x] Over an older copy: settings, removed pills and newer pills stay as they are
- [x] Removing leaves no program and no entry, and keeps settings unless told otherwise
- [ ] `NetSpeedPill.exe` carries its name and version. Mended in `build.ps1`; it goes out with the pill's next version
- [x] Bitdefender on this PC calls every file clean. Check: `tools\ask-antivirus.ps1`
- [x] Installed in the usual place on a real PC, by the user, and three pills moved in
- [ ] SmartScreen and other antivirus programs. Without a signature a warning is to be expected at first, see D3

### Dock look

- [x] Not one point differs from the original, clear and solid, all four pills. Check: `make-previews.ps1 -Dock`

### Settings

- [x] Each pill has its lasting settings in the hub and quick things in its menu, and none in both. Check: `widget.json` read against the menus
- [x] "Settings…" in a pill's menu opens its page. Check: `tests\release.ps1`

### The window

- [x] Every page and state viewed as a picture, dark, light, hard accent colour, narrow
- [x] Everything reached by name, as a screen reader does. Check: `tests\release.ps1`
- [ ] Heard with a real screen reader
- [ ] The user agrees

### Light

- [x] The limits in [BUILD_PLAN.md](BUILD_PLAN.md#7-the-signature-element). Check: `tests\measure.ps1`, `tests\bar\test.ps1`

### Updates

- [x] A new pill, an update of a pill, and an update of the hub, from a server on this PC. Check: `tests\release.ps1`
- [x] From GitHub, not signed in: every download has the right sum, an older PulsePill was updated, and a missing one was added
- [x] An update of the hub itself from GitHub: 1.1.0 became 1.2.0 with one click

### Limits that must always hold

- [x] No token, personal file or history in the repository
- [x] A failed download changes nothing. Check: `tests\Tests.cs`
- [x] Updates never touch the user's files. Check: `tests\Tests.cs`

## Decisions

| Date | Decision | Why |
| --- | --- | --- |
| 25 Dec 2026 | The compiler of Windows, no installer | Nothing to install, small programs |
| 25 Dec 2026 | Each pill stays its own program | One that breaks down takes nothing with it |
| 25 Dec 2026 | All pills work out their places from the same facts | Before, each pushed the others: "the widgets have placment issues and cant stay in place" |
| 25 Dec 2026 | A locked pill is stronger than the list of apps | "i can lock them one by one without interfering issues" |
| 25 Dec 2026 | Lasting settings in the hub, quick things in the menu | "i want u to divide them" |
| 25 Dec 2026 | The window shows the user's own taskbar and takes its colours from Windows | It fits every desktop, and shows the answer first |
| 25 Dec 2026 | The hub starts itself afresh when its window closes | Gives back about 50 MB |
| 25 Dec 2026 | One repository for source and downloads | "i need 1 github repo for the hub" |
| 26 Dec 2026 | The shade behind the text follows what lies behind the pill, from none to full | A shade that is always there made the pills look dirty on a dark bar |
| 26 Dec 2026 | An installer of our own, in one file, exchanged only with a new hub version | The user wants one click and no warnings. Each new unsigned file starts without a reputation |
| 26 Dec 2026 | The repository is public and 1.1.0 is published | The user's yes: "Publish it" |
| 25 Dec 2026 | The dock look is frozen as pictures in `design\dock` | "make sure u dont delete the design for the widgets for the rusty files dock" |

## Problems found, not fixed

| # | Problem | Where | What to do |
| --- | --- | --- | --- |
| P1 | The window takes about 80 MB while it is open. About 25 MB of it is the graphics driver, which WPF loads by itself | WPF | Accepted: it is freed when the window closes |
| P2 | Pills are only on the taskbar of the main screen | `shared\BarPlace.cs` | Later, if it is missed |
| P3 | On a taskbar at the side of the screen pills cannot be dragged | `shared\BarPlace.cs` | Later, if it is missed |
