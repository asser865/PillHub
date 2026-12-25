# How it works

```text
PillHub.exe  ── starts, stops and updates ──►  widgets\<id>\<pill>.exe   (one process each)
     │                                                   │
     ├─ hub.json   which pills are on                    ├─ its own settings files
     └─ catalog.json on GitHub: updates, new pills       └─ shared\: its place on the bar
```

A pill that breaks down takes nothing else with it, and the hub starts it again.

## The hub

In the background it is only an icon by the clock. The window needs WPF, which is heavy, so when the window closes the hub starts itself afresh and picks up the running pills again. That is why it falls back to about 30 MB.

| File | What it does |
| --- | --- |
| `Program.cs` | Start, tray icon and menu |
| `Hub.cs`, `Runner.cs`, `Store.cs` | The pills and their processes; updates and packages |
| `Model.cs` | Reading `widget.json`, settings files and `hub.json` |
| `OnBar.cs` | Where the pills lie now; Lock all |
| `Window.cs`, `Pages.cs` | The window and its pages |
| `Look.cs`, `Theme.xaml` | Colours from Windows; the controls |

When a setting changes, the hub stops the pill, writes the pill's file and starts it again.

What a pill is told in its environment: `PILLHUB=1`, `PILLHUB_QUIT` (the event that asks it to close), `PILLHUB_EXE` and `PILLHUB_ARGS` (to open its settings page).

## Where a pill lies

Every pill runs the same arithmetic (`shared\BarArrange.cs`) on the same facts, so all come to the same answer. Nobody is in charge, and two pills can never chase each other.

- **Home** is where the user put the pill.
- **Locked:** it lies at its home. Only fixed parts of the bar, such as the clock, are stronger. The list of open apps is made narrower before it.
- **Not locked:** it keeps its order, makes way as little as possible, and goes home when there is room.
- **Never moved:** it lines up beside the clock, or beside Start.

The facts are read from the bar and from marks that each pill puts on its own window:

| Window property | Holds |
| --- | --- |
| `PillHub.Pill` | 1 locked, 2 never moved, 4 likes the start, 8 on the dock |
| `PillHub.Home`, `PillHub.Width` | Its home and width, plus 2^24 so that zero is not "missing" |

| Message (registered) | Means |
| --- | --- |
| `PillHub.Look` | Something changed, look again |
| `PillHub.NewHome` | You have another home |
| `PillHub.Lock` | Lock (1) or unlock (0) |

`shared\BarPlace.cs` reads the bar and moves the window. While dragging it only moves the window: nothing is drawn again, so it follows the pointer.

On Windows 10 a pill is a child of the taskbar, so open apps and the Start menu never cover it. On Windows 11 it lies on top. When the Rusty Files dock is there, the pills go to the dock and take its look.

## See-through taskbars

`shared\BarLook.cs` reads the line of screen just above the pill and chooses dark or light text, then lays a soft shade under the letters. On an ordinary bar the shade cannot be seen. The contrast is measured in `tests\bar\Readable.cs`: at least 5.3 to 1 on even backgrounds.
