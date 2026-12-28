# Making a pill

```powershell
.\tools\new-pill.ps1 "Coffee timer"
```

This makes `src\pills\coffee-timer` with a small clock that already works. Look at it on your taskbar:

```powershell
.\tools\try-pill.ps1 coffee-timer
```

Run the second command again after each change. It closes the copy from before.

## The two files to change

**`CoffeeTimer.cs`** is what the pill does. Everything you can change:

| Name | What it is |
| --- | --- |
| `Name` | The name in the menu |
| `Width` | How wide the pill is, at 100% scaling |
| `Every`, `Tick()` | How often it looks for something new, and what it does then |
| `Draw(Canvas c)` | The pill itself. `c.First` and `c.Second` write the two lines, and `c.BarRing` draws the ring, exactly where the other pills have them. `c.Ink` and `c.Soft` keep it readable on dark and light bars. `c.Text`, `c.Ring` and `c.Box` are for everything else |
| `PanelSize`, `DrawPanel` | The panel that a click opens. Leave them out to have none |
| `Click()`, `PanelClick(x, y)` | Something else on a click |
| `Menu(PillMenu m)` | Extra lines in the right-click menu: `m.Item("\uE72C", "Start again", "from zero", Restart)`. The first is a sign from the font Segoe MDL2 Assets, the third a short second line; both can be left out |
| `Settings.On`, `Settings.Color`, `Settings.Text` | What the user chose in the hub |
| `ReadsAgain` | Say `true` when the pill asks `Settings` each time it needs a value. A change in the hub then counts at once, without starting the pill again |

`src\pill-kit\Pill.cs` and `src\shared` do the rest: the place on the taskbar or the dock, dragging, locking, the menu, the panel's window and saving.

**`widget.json`** is what the hub shows.

| Entry | What it is |
| --- | --- |
| `id`, `name`, `version` | `id` is the same as the folder's name |
| `exe`, `icon`, `preview` | The program, a 96 by 96 icon, and a picture of the pill. The kit draws the picture itself |
| `description` | Leads the page: what the pill shows and what that is good for, in one or two sentences, for somebody who sees it for the first time |
| `uses` | "How it works" on the page: each a `what`, such as `Click` or `Ring`, and what it `does`. Not what the right-click menu has |
| `light` | The colour behind the glass while the pill is open in the window, such as `"#8CCBFF"`. Without one the hub picks it. In `pills`, each can have its own |
| `groups` | The pages of your settings: each has a `name`, a line that says what it is `about`, and an `icon`, the number of a sign in Segoe MDL2 Assets such as `"E9D2"`. Settings in the group `Taskbar` stand on the page of that name |
| `settings` | See below |
| `setup` | For a pill that cannot show anything right without an answer: `title`, `text` in simple words, and `keys`, the settings to ask for. It is asked once, when the pill is switched on. The guide for new users asks it too. Without `keys` nothing is asked: the pill asks in a window of its own, and the guide shows this text when no pill comes to the taskbar. With several pills, it stands inside the one in `pills` |
| `data` | Files that belong to the user. Updates never touch them |
| `open` | `label` and `args` for a button that opens the pill's own window |
| `pills` | Only when one program shows several pills, such as `netspeed`. Each has its own `description` and `uses` |

### Appearance on the taskbar

Keep the Appearance entries at the end of the template settings, in order. The hub shows them on your pill's page **Look**, and for all pills together under **Settings**, **Look**. Each pill still reads its own file. Leave `ReadsAgain` on to apply changes while the pill runs.

- `back` defaults to `clear`. Other values are `auto`, `dark` and `light`.
- `contrast` and `outline` range from 0 to 100. Both default to 0, and are for letters only.
- `size` and `letters` range from 0 to 3. Both default to 1.
- `colour` is a decimal RGB number. Empty means automatic.

Use `c.First`, `c.Second`, `c.Ink` and `c.Soft` for the two lines. Clear keeps both fully opaque. Allow for the widest value at XL and Bold in `TaskbarWidth`. Use `Settings.Appearance` to read the current style. The dock keeps its own width and drawing.

### Settings

| `type` | What people see | Extra |
| --- | --- | --- |
| `toggle` | A switch, saved as `0` or `1` | |
| `choice` | A row of choices, or a list when there are many | `options`: `value` and `label` |
| `color` | Coloured dots, saved as the chosen option value | `options`: `value` and `label` |
| `number` | A number with − and + | `min`, `max`, `step`, `unit` |
| `text` | A text field | |

Each one has a `key`, a `label`, a `default`, a `group` and, if it needs one, a `help` line. They are saved in `settings.ini` beside the pill. After a change the hub starts the pill again, unless it says `ReadsAgain`.

A setting that only does something while another one has a certain value says so: `"needs": { "key": "autoBoost", "is": ["1"] }`. Until then it is grey on the page.

**What goes where:** something people do now and then (open, send, pause, lock) belongs in the right-click menu. Something they choose once (size, colour, what is shown) belongs in `settings`. Not in both.

## Keep it light

- `Every` is the most important number. A clock without seconds does not have to look every second.
- Draw only what changed the answer. The kit skips drawing when nothing asks for it.
- A pill made with the kit takes about 22 MB and close to no processor time. Measure yours with `tests\taskbar\test.ps1` as the example.
- A list of apps with their names and pictures: `optional/AppInfo.cs` under `shared` in `build.json`.

## Another language

A pill can be any `.exe`. It needs a `widget.json`, and it should close when the event named in the environment variable `PILLHUB_QUIT` is set. If it makes an event with the same name and `.settings` at the end, it is told there to read its settings again. To share the bar with the other pills it has to follow [the rules for placing](how-it-works.md#where-a-pill-lies).

## Give it to somebody

Send the `.pill` file from `dist\packages`. They drop it on the hub's window. For everyone at once, see [publishing](publishing.md).
