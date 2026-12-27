# How it works

```text
PillHub.exe  ── starts, stops and updates ──►  widgets\<id>\<pill>.exe   (one process each)
     │                                                   │
     ├─ hub.json   which pills are on and share a look   ├─ its own settings files
     └─ catalog.json on GitHub: updates, new pills       └─ shared\: its place on the bar
```

A pill that breaks down takes nothing else with it, and the hub starts it again.

## The hub

In the background it is only an icon by the clock. The window needs WPF, which is heavy, so when the window closes the hub starts itself afresh and picks up the running pills again. That is why it falls back to about 30 MB.

| File | What it does |
| --- | --- |
| `Program.cs` | Start, tray icon and menu |
| `Hub.cs`, `Runner.cs`, `Store.cs`, `Os.cs` | The pills and their processes; updates and packages; what is asked of Windows |
| `Installed.cs`, `SetupWindow.cs` | Installing and removing, and the small window for both. The installer in `setup` is made of the same files |
| `Model.cs` | Reading `widget.json`, settings files and `hub.json` |
| `OnBar.cs` | Where the pills lie now; Lock all |
| `Window.cs`, `Pages.cs` | The window and its pages |
| `Layout.cs` | The edges that every page stands on: sections, lines and their controls. And the wheel |
| `Look.cs`, `Theme.xaml` | Colours from Windows; the controls |

`hub/Appearance.cs` is the page **Appearance**: one place for the look of every taskbar pill that has these settings. `look` in `hub.json` names the chosen pills, such as `netspeed/speed`; without it every pill is chosen, also one added later. A choice is written to each chosen pill, only the key that was changed, once for each program. Where the chosen pills differ, no value is shown. Contrast and outline are drawn in `shared/BarText.cs`, where every pill writes its letters.

The hub collects changes by program, writes once per file and signals each program once. A shared file lock lets a position save keep the latest settings. PhoneSend reads its options again and updates its existing window.

When a setting changes, the hub writes the pill's file and sets the event `<PILLHUB_QUIT>.settings`. The pill made that event when it started, and reads its file again. A pill without such an event is stopped before the file is written, and started again after. The other way round, the open page looks every two seconds whether the pill has changed its file.

Every file with settings is written whole beside the old one and then takes its place in one step (`shared\SafeFile.cs`), so it is never found half written. It works while somebody reads the old one. `File.Replace` does not do: it sometimes leaves a helper file behind.

What a pill is told in its environment: `PILLHUB=1`, `PILLHUB_QUIT` (the event that asks it to close), `PILLHUB_EXE` and `PILLHUB_ARGS` (to open its settings page).

## Installing

`PillHub-Setup.exe` holds the same files as the ZIP. It puts them in `%LOCALAPPDATA%\Programs\PillHub`, adds a shortcut to the start menu and an entry to Windows' list of apps, and starts the hub. It downloads nothing. Installing over an older copy closes the hub and its pills first, exchanges only programs, and leaves out pills that were removed or are newer already. Uninstalling runs `PillHub.exe --uninstall`.

## Where a pill lies

Every pill runs the same arithmetic (`shared\BarArrange.cs`) on the same facts, so all come to the same answer. Nobody is in charge, and two pills can never chase each other.

- **Home** is where the user put the pill.
- **Locked:** it lies at its home. Only fixed parts of the bar, such as the clock, are stronger. The list of open apps is made narrower before it.
- **Not locked:** it keeps its order, makes way as little as possible, and goes home when there is room.
- **Never moved:** it lines up beside the clock, or beside Start.
- **Full bar:** on the Windows taskbar one pill joins the pill beside it, and they share one place (a stack). It is one that was never moved before one that was, otherwise the one with the later name, and never a locked one. One that finds nobody to join, or a full dock, is left out. All come apart when there is room.
- **Shared place:** pills with the same `PillHub.Stack` share one also when there is room: the user put them there. The one with the newest `PillHub.News` is seen, else the highest `PillHub.Turn`. `shared\BarStack.cs` draws the dots and the card, and turns through them. A pill made with `sdk\Pill.cs` takes part by itself.

The facts are read from the bar and from marks that each pill puts on its own window:

| Window property | Holds |
| --- | --- |
| `PillHub.Pill` | 1 locked, 2 never moved, 4 likes the start, 8 on the dock |
| `PillHub.Home`, `PillHub.Width` | Its home and width, plus 2^24 so that zero is not "missing" |
| `PillHub.NoRoom` | It is there only while the pill is hidden because the bar is full |
| `PillHub.Stack`, `PillHub.Turn` | With whom the user put it together, and how far in front it is |
| `PillHub.News`, `PillHub.Open`, `PillHub.Card` | It has something to say; a panel or menu of it is open; it shows the card of the shared place |
| `PillHub.Wheel` | When the wheel last turned this shared place: it turns once in 400 ms |
| `PillHub.Part` | A window of a pill that is not the pill (the dots, the card): nobody places around it |

| Message (registered) | Means |
| --- | --- |
| `PillHub.Look` | Something changed, look again |
| `PillHub.NewHome` | You have another home |
| `PillHub.Lock` | Lock (1) or unlock (0) |
| `PillHub.Tone` | The bar behind the pills became dark or light |
| `PillHub.Stack` | You now belong to this stack, this far in front |
| `PillHub.Face`, `PillHub.LightFace`, `PillHub.NoFace` | Draw your row of the card (on a dark or a light bar), and take it away |

`shared\BarPlace.cs` reads the bar and moves the window. While dragging it only moves the window: nothing is drawn again, so it follows the pointer.

On Windows 10 a pill is a child of the taskbar, so open apps and the Start menu never cover it. On Windows 11 it lies on top. When the Rusty Files dock is there, the pills go to the dock and take its look. Only windows of `rustyfiles.exe` count as the dock.

## See-through taskbars

`shared\BarMenu.cs` is the right-click menu of every pill, of the icons beside the clock and of the hub. Its last lines are the same everywhere and come from `shared\PillLines.cs`. The taskbar and the dock never take the keyboard, so Windows does not tell a menu that somebody clicked there. The menu therefore looks 30 times a second, only while it is open, whether a button went down outside it.

`shared\BarText.cs` writes the letters of every pill on the taskbar with the text engine of Windows, in the way the clock does. What .NET draws by itself is fainter and wider apart. On the dock the pills keep the letters of .NET.

`widgets\pulse\Cleanup.cs` finds and deletes the caches for "Deep cleanup". It never deletes outside the folders it was given, never follows a link to another folder, and leaves apps that are open alone. The look and the cleaning are two steps, and only the person starts the second. One thread goes through the folders and up to four others delete what it hands them; a folder is removed by whichever finishes the last thing in it.

`shared\BarRows.cs` is the layout of every pill on the taskbar: the two lines that the letters stand on, their sizes and weights, the ring, its line and its sign, and the room between them. `tests\bar\RowsTest.cs` measures the drawn points of each pill against it, from 100% to 250%. Prayer times and PulsePill say the most, so they have a little less room at their ends and inside (`Near` and `Close`). On the dock of Rusty Files each pill draws its own look, which does not use it.

The taskbar pills and the kit use `shared/BarStyle.cs`. Clear draws no plate and both lines use solid text. It is also the default for an old file. It can be hard to read against bright wallpaper. Clear and Automatic take the default text colour from Windows. Dark puts light text over 57% black and Light puts dark text over 63% white. A chosen colour takes priority. PulsePill keeps its coloured names.

Only Automatic samples the bar. `shared/BarLook.cs` waits for two matching readings before changing the plate. See `tests/bar/Readable.cs` for the contrast checks with automatic text on Automatic, Dark and Light.
