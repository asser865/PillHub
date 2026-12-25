# Publishing

Everything comes from one GitHub release of this repository, with the tag `store`: the ZIP for new people, one `.pill` file for each pill, and `catalog.json`, the list that every hub reads.

**The repository has to be public.** From a private one nobody else can download, and `publish.ps1` says so.

## An update

```powershell
.\publish.ps1 pulse 1.4.0 "Shows the temperature too"
```

This raises the version, builds, and uploads. Everyone with Pill Hub gets a notice within 6 hours and installs it with one click, or without a click if they switched on automatic updates.

| Command | What it does |
| --- | --- |
| `.\publish.ps1 hub 1.2.0 "New look"` | The same for the hub itself |
| `.\publish.ps1` | Publishes everything whose version is higher than online, and new pills |
| `.\publish.ps1 -Remove coffee-timer` | Takes a pill off the list. People who have it keep it |
| `.\publish.ps1 -LocalFolder C:\somewhere` | Writes the files there instead, to try it out |

If a pill was changed but its version was not raised, the script warns and does not publish it.

## Before publishing

1. `.\tests\all.ps1` passes.
2. The pill was looked at on a real taskbar.
3. [CHANGELOG.md](../CHANGELOG.md) says what is new, in the words of someone who uses it.
4. `git status` shows no file that belongs to a user.

## What makes an update safe

- Each file has a SHA-256 sum in the list, and the hub refuses a file that does not match.
- The hub only follows the list from this repository, over HTTPS.
- Files named under `data`, and all settings, stay.
- If the new version does not start, the version before comes back.
