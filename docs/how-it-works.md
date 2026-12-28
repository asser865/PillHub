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

The code is in `src/hub`. [Where everything is](folders.md) shows all folders.

| File | What it does |
| --- | --- |
| `core`: `Program.cs` | Start, tray icon and menu |
| `core`: `Hub.cs`, `Runner.cs`, `Os.cs` | The pills and their processes; what is asked of Windows |
| `updates`: `Store.cs`, `Trial.cs`, `UpdateCard.cs` | Updates and packages; the first starts of a new version; the card that tells of it |
| `install`: `Installed.cs`, `SetupWindow.cs` | Installing and removing, and the small window for both. The installer in `src/installer` is made of the same files |
| `core`: `Model.cs` | Reading `widget.json`, settings files and `hub.json` |
| `core`: `OnBar.cs` | Where the pills lie now; Lock all |
| `window`: `Window.cs`, `Pages.cs` | The window and its pages |
| `guide`: `Guide.cs`, `GuideLook.cs`, `Before.cs` | The guide: its steps, how it looks, and putting the pills back after it |
| `window`: `Asking.cs` | What a pill has to know once, asked outside the guide |
| `window`: `Layout.cs` | The edges that every page stands on: sections, lines and their controls. And the wheel |
| `window`: `Look.cs`, `Theme.xaml` | Colours from Windows; the controls |

`src/hub/window/Window.cs` is the window: the bar at the top, the open pill at the left with the names of its pages, and the page. `src/hub/window/Pages.cs` has the pages. `PagesOf` makes their order from `widget.json`: how it works, the groups of settings, **Look**, **Taskbar**. `src/hub/window/Look.cs` has all colours; each pill names its own light in `widget.json`. `src/hub/window/Glass.cs` draws the ground: the light is drawn small for each colour, softened, and put together with the panes and their shadows as one picture for each size of the window. The hub draws without the graphics card, so a blur of WPF would be far too slow.

`src/hub/window/UpdatesPage.cs` has the pages Updates and Help. The lines of the updates stay while they work, and only their words and bars change (`moving`).

`src/hub/window/Carry.cs` is dragging on the bar of the window. The hub moves nothing itself: it sends the pill `PillHub.Put` with the window of another pill and how it wants to lie there (1 before it, 2 after it, 3 onto it, and 4 more for the whole stack). The pill works out its place with `Put` in `src/shared/taskbar/BarCarry.cs`, or leaves everything as it was when there is no room. A pill that knows this message says so with the number 16 in `PillHub.Pill`; for an older one the window says that it needs an update. Which pills share a place is read from `PillHub.Shares`, `PillHub.Place` and `PillHub.Front`.

`src/hub/guide/Guide.cs` is the guide for somebody new. It keeps no list of what was clicked: at every look (twice a second while it is open) it reads which pills are on, how they lie and how they look, and decides from that whether the step is done. So it does not matter where it was done. The first step depends on the pills that are there: none begins with switching on, one with a second pill, more with a stack, and when all share one stack, with taking one out. A step that cannot be done with these pills is left out.

`src/hub/guide/Before.cs` keeps how the pills were when the guide was opened by somebody who has pills: which are on, their homes, stacks and locks, and their look. It stands in `hub.json` as `guide` until the guide is over. When the window closes in the middle the pills are put back, and after a crash the next start of the hub does it. The hub asks each pill with `PillHub.NewHome`, `PillHub.Stack` and `PillHub.Lock`, and looks whether it is there. `toured` is saved when the guide is finished or skipped.

`src/hub/window/Frame.cs` gives the window its round corners. Windows 11 does that itself; before it the window is a see-through one, and the ground from `Glass.cs` has the corners cut out.

`src/hub/window/Appearance.cs` is the look of the pills: on the page **Look** of each, and for all together in the settings. A choice for all is written to every pill, only the key that was changed, once for each program. Where the pills differ, no value is shown. Contrast and outline are drawn in `src/shared/taskbar/BarText.cs`, where every pill writes its letters.

The hub collects changes by program, writes once per file and signals each program once. A shared file lock lets a position save keep the latest settings. PhoneSend reads its options again and updates its existing window.

When a setting changes, the hub writes the pill's file and sets the event `<PILLHUB_QUIT>.settings`. The pill made that event when it started, and reads its file again. A pill without such an event is stopped before the file is written, and started again after. The other way round, the open page looks every two seconds whether the pill has changed its file.

Every file with settings is written whole beside the old one and then takes its place in one step (`src\shared\common\SafeFile.cs`), so it is never found half written. It works while somebody reads the old one. `File.Replace` does not do: it sometimes leaves a helper file behind.

What a pill is told in its environment: `PILLHUB=1`, `PILLHUB_QUIT` (the event that asks it to close), `PILLHUB_EXE` and `PILLHUB_ARGS` (to open its settings page).

## Installing

`PillHub-Setup.exe` holds the same files as the ZIP. It puts them in `%LOCALAPPDATA%\Programs\PillHub`, adds a shortcut to the start menu and an entry to Windows' list of apps, and starts the hub. It downloads nothing. Installing over an older copy closes the hub and its pills first, exchanges only programs, and leaves out pills that were removed or are newer already. Uninstalling runs `PillHub.exe --uninstall`.

## Where a pill lies

Every pill runs the same arithmetic (`src\shared\taskbar\BarArrange.cs`) on the same facts, so all come to the same answer. Nobody is in charge, and two pills can never chase each other.

- **Home** is where the user put the pill.
- **Locked:** it lies at its home. Only fixed parts of the bar, such as the clock, are stronger. The list of open apps is made narrower before it.
- **Not locked:** it keeps its order, makes way as little as possible, and goes home when there is room.
- **Never moved:** it lines up beside the clock, or beside Start.
- **Full bar:** on the Windows taskbar one pill joins the pill beside it, and they share one place (a stack). It is one that was never moved before one that was, otherwise the one with the later name, and never a locked one. One that finds nobody to join, or a full dock, is left out. All come apart when there is room.
- **Shared place:** pills with the same `PillHub.Stack` share one also when there is room: the user put them there. The one with the newest `PillHub.News` is seen, else the highest `PillHub.Turn`. `src\shared\taskbar\BarStack.cs` draws the dots and the card, and turns through them. A pill made with `src\pill-kit\Pill.cs` takes part by itself.
- **Leaving a stack** (`src\shared\taskbar\BarCarry.cs`): the press after a click takes one pill, also as a double click, on the bar or on its row of the card. Until it is let go it only carries the mark `PillHub.Hand`, and the others lie as if it were not there. Its stack, turn and home change when the drop is accepted, so Escape, a drop beside the bar, a full bar or a program that ends in between change nothing. The frame that shows the place is worked out by the same arithmetic as the drop.

The facts are read from the bar and from marks that each pill puts on its own window:

| Window property | Holds |
| --- | --- |
| `PillHub.Pill` | 1 locked, 2 never moved, 4 likes the start, 8 on the dock, 16 knows `PillHub.Put`, 32 can forget that it was moved |
| `PillHub.Home`, `PillHub.Width` | Its home and width, plus 2^24 so that zero is not "missing" |
| `PillHub.NoRoom` | It is there only while the pill is hidden because the bar is full |
| `PillHub.Stack`, `PillHub.Turn` | With whom the user put it together, and how far in front it is |
| `PillHub.News`, `PillHub.Open`, `PillHub.Card` | It has something to say; a panel or menu of it is open; it shows the card of the shared place |
| `PillHub.Hand` | It is in the user's hand, taken from its stack: the others do not count it |
| `PillHub.Shares` | It shares its place (1), and there is room for it beside the others (2). The hub reads it |
| `PillHub.Wheel` | When the wheel last turned this shared place: it turns once in 400 ms |
| `PillHub.Part` | A window of a pill that is not the pill (the dots, the card): nobody places around it |

| Message (registered) | Means |
| --- | --- |
| `PillHub.Look` | Something changed, look again |
| `PillHub.NewHome` | You have another home; -1: as if you were never moved |
| `PillHub.Lock` | Lock (1) or unlock (0) |
| `PillHub.Tone` | The bar behind the pills became dark or light |
| `PillHub.Stack` | You now belong to this stack, this far in front |
| `PillHub.TakeOut` | Leave your stack, as for "Move to taskbar" in the menu |
| `PillHub.Face`, `PillHub.LightFace`, `PillHub.NoFace` | Draw your row of the card (on a dark or a light bar), and take it away |

`src\shared\taskbar\BarPlace.cs` reads the bar and moves the window. While dragging it only moves the window: nothing is drawn again, so it follows the pointer.

On Windows 10 a pill is a child of the taskbar, so open apps and the Start menu never cover it. On Windows 11 it lies on top, and the taskbar owns it (`BarPlace.Find` sees to that): Windows keeps such a window above its owner, also when the taskbar is clicked or Search opens. If the bar covers it all the same, it comes up again. A pill on top hides for a film or a game; `BarFilm` in `src\shared\taskbar\BarPlace.cs` decides for all pills what counts as one. Search, Start and Task View do not.

When the Rusty Files dock is there, the pills go to the dock and take its look. Only windows of `rustyfiles.exe` count as the dock.

## When something goes wrong

- **Settings of the hub:** `hub.json.before` is the file before the last change. A `hub.json` that cannot be read is kept as `hub.json.damaged`, and the one before counts. It has a number for its format. What a newer hub has written and this one does not know is kept. A step to a new format that fails (`Config.Steps`) leaves the file as it was.
- **Files of the pills:** `SafeFile` writes a new file and swaps it in one step, so a program that is ended in between leaves the old one or the new one. Values that cannot be read are the usual ones.
- **Pills:** `Runner.cs` starts one that crashed again, three times in ten minutes. One whose window does not answer for about 15 seconds is ended and started again.
- **A new version of the hub:** `Trial.cs` keeps the program from before as `PillHub.exe.old` until the new one has run for two minutes, and counts its starts in `PillHub.exe.starts`. A crash starts it again at once. After three starts that went wrong, the one from before takes its place, says so, and does not offer that version again. This happens before settings, window or internet are touched.
- **Report:** `Report.cs` writes a text with the user's words and, if they agree, the exact build (`1.5.2+4675658`: the commit), Windows, the pills and the last 60 lines of the log. `Report.Clean` takes out names, folders, addresses and keys. The hub sends nothing: the user copies the text.
- **Log:** `log.txt` of the hub, and `error.txt` of Net speed and PulsePill. `src\shared\common\Journal.cs` writes one line for each event, with tabs between time, version, build of Windows, component, kind and text. The kinds of failures are `pill-crash`, `pill-hang`, `pill-start`, `app-crash`, `update` and `error`; the rest is `note`.

## See-through taskbars

`src\shared\common\BarMenu.cs` is the right-click menu of every pill, of the icons beside the clock and of the hub. Its last lines are the same everywhere and come from `src\shared\common\PillLines.cs`. The taskbar and the dock never take the keyboard, so Windows does not tell a menu that somebody clicked there. The menu therefore looks 30 times a second, only while it is open, whether a button went down outside it.

`src\shared\taskbar\BarText.cs` writes the letters of every pill on the taskbar with the text engine of Windows, in the way the clock does. What .NET draws by itself is fainter and wider apart. On the dock the pills keep the letters of .NET.

`src\pills\pulse\cleaning\Cleanup.cs` finds and deletes the caches for "Deep cleanup". It never deletes outside the folders it was given, never follows a link to another folder, and leaves apps that are open alone. The look and the cleaning are two steps, and only the person starts the second. One thread goes through the folders and up to four others delete what it hands them; a folder is removed by whichever finishes the last thing in it.

`src\shared\taskbar\BarRows.cs` is the layout of every pill on the taskbar: the two lines that the letters stand on, their sizes and weights, the ring, its line and its sign, and the room between them. `tests\taskbar\RowsTest.cs` measures the drawn points of each pill against it, from 100% to 250%. Prayer times and PulsePill say the most, so they have a little less room at their ends and inside (`Near` and `Close`). On the dock of Rusty Files each pill draws its own look, which does not use it.

The taskbar pills and the kit use `src/shared/taskbar/BarStyle.cs`. Clear draws no plate and both lines use solid text. It is also the default for an old file. It can be hard to read against bright wallpaper. Clear and Automatic take the default text colour from Windows. Dark puts light text over 57% black and Light puts dark text over 63% white. A chosen colour takes priority. PulsePill keeps its coloured names.

Only Automatic samples the bar. `src/shared/taskbar/BarLook.cs` waits for two matching readings before changing the plate. See `tests/taskbar/Readable.cs` for the contrast checks with automatic text on Automatic, Dark and Light.
