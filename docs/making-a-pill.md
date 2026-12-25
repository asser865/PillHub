# Making a pill

```powershell
.\new-pill.ps1 "Coffee timer"
```

This makes `widgets\coffee-timer` with a small clock that already works. Look at it on your taskbar:

```powershell
.\try-pill.ps1 coffee-timer
```

Run the second command again after each change. It closes the copy from before.

## The two files to change

**`CoffeeTimer.cs`** is what the pill does. Everything you can change:

| Name | What it is |
| --- | --- |
| `Name` | The name in the menu |
| `Width` | How wide the pill is, at 100% scaling |
| `Every`, `Tick()` | How often it looks for something new, and what it does then |
| `Draw(Canvas c)` | The pill itself. `c.Text`, `c.Ring`, `c.Ink` and `c.Soft` keep it readable on dark and light bars |
| `PanelSize`, `DrawPanel` | The panel that a click opens. Leave them out to have none |
| `Click()`, `PanelClick(x, y)` | Something else on a click |
| `Menu(PillMenu m)` | Extra lines in the right-click menu |
| `Settings.On`, `Settings.Color`, `Settings.Text` | What the user chose in the hub |

`sdk\Pill.cs` and `shared` do the rest: the place on the taskbar or the dock, dragging, locking, the menu, the panel's window and saving.

**`widget.json`** is what the hub shows.

| Entry | What it is |
| --- | --- |
| `id`, `name`, `version`, `description` | `id` is the same as the folder's name |
| `exe`, `icon`, `preview` | The program, a 96 by 96 icon, and a picture of the pill. The kit draws the picture itself |
| `quick` | What the right-click menu has. The page in the hub lists it |
| `settings` | See below |
| `data` | Files that belong to the user. Updates never touch them |
| `open` | `label` and `args` for a button that opens the pill's own window |
| `pills` | Only when one program shows several pills, such as `netspeed` |

### Settings

| `type` | What people see | Extra |
| --- | --- | --- |
| `toggle` | A switch, saved as `0` or `1` | |
| `choice` | A row of choices, or a list when there are many | `options`: `value` and `label` |
| `color` | Coloured dots, saved as `#RRGGBB` | `options`: `value` and `label` |
| `number` | A number with − and + | `min`, `max`, `step`, `unit` |
| `text` | A text field | |

Each one has a `key`, a `label`, a `default`, a `group` and, if it needs one, a `help` line. They are saved in `settings.ini` beside the pill. After a change the hub starts the pill again.

**What goes where:** something people do now and then (open, send, pause, lock) belongs in the right-click menu. Something they choose once (size, colour, what is shown) belongs in `settings`. Not in both.

## Keep it light

- `Every` is the most important number. A clock without seconds does not have to look every second.
- Draw only what changed the answer. The kit skips drawing when nothing asks for it.
- A pill made with the kit takes about 22 MB and close to no processor time. Measure yours with `tests\bar\test.ps1` as the example.

## Another language

A pill can be any `.exe`. It needs a `widget.json`, and it should close when the event named in the environment variable `PILLHUB_QUIT` is set. To share the bar with the other pills it has to follow [the rules for placing](how-it-works.md#where-a-pill-lies).

## Give it to somebody

Send the `.pill` file from `dist\packages`. They drop it on the hub's window. For everyone at once, see [publishing](publishing.md).
