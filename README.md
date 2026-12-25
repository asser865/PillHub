# Pill Hub

One app for all your taskbar pills: Net speed, Prayer times, PhoneSend, PulsePill and Interlude. Switch each one on or off, change its settings, add new pills, and install updates with one click.

## Use it

1. Run `.\build.ps1`. It makes `dist\PillHub` and `dist\PillHub.zip`.
2. Extract the ZIP somewhere it can stay, such as Documents, and start `PillHub.exe`. Do not use the copy in `dist`: that folder is made afresh with each build.
3. If a pill already runs from another folder, its page says so. **Move it in** closes that copy, takes its settings along, and starts it from the hub from then on. The old folder stays as it is.

Closing the window leaves the hub by the clock. Right-click its icon for the switches and to quit.

The programs are not signed, so Windows or an antivirus may stop them the first time. Allow the Pill Hub folder there.

## Make a new pill

```powershell
.\new-pill.ps1 "Coffee timer"
```

```powershell
.\try-pill.ps1 coffee-timer
```

The first command makes `widgets\coffee-timer` with a small working pill. Change two files in it:

- `CoffeeTimer.cs`: what the pill draws, how often it looks for something new, what a click does.
- `widget.json`: the name, the description, and the settings that Pill Hub shows.

`sdk\Pill.cs` does the rest: the place on the taskbar, dragging, the right-click menu, the panel that opens above the pill, and saving. A pill in any other language works too: it needs a `widget.json` that names its `.exe`.

### Settings in widget.json

| type | what people see | extra |
| --- | --- | --- |
| `toggle` | a switch, saved as `0` or `1` | |
| `choice` | a row of choices, or a list when there are many | `options`: `value` and `label` |
| `color` | coloured dots, saved as `#RRGGBB` | `options`: `value` and `label` |
| `number` | a number with - and + | `min`, `max`, `step`, `unit` |
| `text` | a text field | |

Each one has a `key`, a `label`, a `default` and, if you like, a `help` line. They are saved in `settings.ini` beside the pill. Files listed under `data` belong to the user, and updates never touch them.

To give a pill to one person, send them the `.pill` file from `dist\packages`. They choose **Add a pill from a file**.

## Publish an update

```powershell
.\publish.ps1 pulse 1.3.0 "Shows the temperature too"
```

That raises the version, builds, and uploads it. Everyone with Pill Hub gets a notice within 6 hours and installs it with one click, or without a click if they switched on automatic updates. If an updated pill does not start, the hub puts the version from before back.

`.\publish.ps1` alone publishes every pill whose version is higher than online, and new ones. `.\publish.ps1 hub 1.1.0 "New look"` updates Pill Hub itself.

The first time, `.\publish.ps1 -CreateRepo` makes the public GitHub page that the downloads come from. It holds only the finished programs, the list of updates and `store\README.md`, not this source.

## Test

`tests\all.ps1` builds everything and runs every test in about a minute. It closes only what it started.
