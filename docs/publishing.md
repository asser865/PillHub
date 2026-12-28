# Publishing

Everything comes from one GitHub release of this repository, with the tag `store`: `PillHub-Setup.exe` and the ZIP for new people, one `.pill` file for each pill, and `catalog.json`, the list that every hub reads.

**The repository has to be public.** From a private one nobody else can download, and `publish.ps1` says so.

## An update

1. Raise the version, in `src\hub\version.json` for the hub or in the pill's `widget.json`. `"notes"` beside it is one sentence for the small card.
2. Write what is `new` and what is `fixed` in this version into `changes.json` in the same folder: short sentences, without a full stop. Pill Hub shows them before the update, on a card after it, and on the page "What is new". **A version that says nothing there is not built,** so it cannot go out.
3. Add the same to [CHANGELOG.md](../CHANGELOG.md), in the words of someone who uses it.
4. Push to `main`.

That is all. [GitHub builds, tests and publishes it](../.github/workflows/publish.yml), which takes a few minutes. Every Pill Hub looks for updates when it starts and every 6 hours, shows a card, and installs it with one click, or without a click where automatic updates are on.

**A push that raises a version goes to everyone.** A push that raises none publishes nothing. If a test fails, nothing is published, and GitHub sends a mail.

**To try it without giving it to anyone,** push to the branch `publish-test`. The run says under "Publish what has a higher version" what `main` would publish.

### Step by step

Write one of these beside the version in `version.json` or `widget.json`, and the new version does not go to everyone:

- `"share": 10` offers it to 10 of 100 installations. Each installation decides by itself, with a number that never leaves the PC, and the next version starts with others.
- `"early": true` offers it only to people who switched on "Preview versions" under Settings, Updates.

Then, without a new build:

| Command | What it does |
| --- | --- |
| `.\publish.ps1 -State` | Says who is offered what |
| `.\publish.ps1 -Reach hub -Share 50` | Offers it to 50 of 100. With 100 it is the version for everyone |
| `.\publish.ps1 -Pause hub` | Something is wrong: offers it to nobody. People who have it keep it |
| `.\publish.ps1 -Resume hub` | Goes on where it was |

These versions are in a part of `catalog.json` of their own, `next`. Pill Hub 1.5.2 and older does not read it, so people with those versions get a new version only when it is for everyone.

### By hand

`publish.ps1` is what GitHub runs. It works on a PC too:

| Command | What it does |
| --- | --- |
| `.\publish.ps1 pulse 1.4.0 "Shows the temperature too"` | Raises one pill's version, says what is new, and publishes |
| `.\publish.ps1 hub 1.2.0 "New look"` | The same for the hub itself |
| `.\publish.ps1` | Publishes everything whose version is higher than online, and new pills |
| `.\publish.ps1 -Remove coffee-timer` | Takes a pill off the list. People who have it keep it |
| `.\publish.ps1 -LocalFolder C:\somewhere` | Writes the files there instead, to try it out |

If a pill was changed but its version was not raised, the script warns and does not publish it.

## Before raising a version

1. `.\tests\all.ps1` passes, and `.\tools\ask-antivirus.ps1` calls every file clean.
2. The pill was looked at on a real taskbar.
3. `git status` shows no file that belongs to a user.
4. The [README](../README.md) does not say that the version "is not out yet".

## Warnings about the installer

The programs are not signed. Windows then goes by how often a file was downloaded, and a new file starts at zero. So `PillHub-Setup.exe` is exchanged only when the hub itself has a new version, not with every pill. It may bring a pill that is one version behind; the hub then offers the update.

If an antivirus flags a file by mistake, report it to its maker as a false positive. For Bitdefender: [bitdefender.com/submit](https://www.bitdefender.com/submit/).

## What makes an update safe

- Each file has a SHA-256 sum in the list, and the hub refuses a file that does not match.
- The hub only follows the list from this repository, over HTTPS.
- Files named under `data`, and all settings, stay.
- If the new version does not start, the version before comes back. For Pill Hub itself this also counts when it crashes three times in its first two minutes.
