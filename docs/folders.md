# Where everything is

```text
build.ps1            builds the app into dist
publish.ps1          gives a new version to everyone
CHANGELOG.md         what changed in each version

src                  everything that goes to the user
  hub                Pill Hub itself: the window, the icon by the clock, updates
    core             start, pills on and off, their settings, what is asked of Windows
    window           the window, its pages, its colours and its glass
    guide            the guide for new users
    updates          looking for updates, installing them, going back when one fails
    install          installing and removing Pill Hub
    version.json     the version of Pill Hub and one sentence about it
    changes.json     what is new and fixed in each version, as the users read it
  installer          the start of PillHub-Setup.exe
  pills              the pills, one folder each
    interlude        pauses or lowers the music
    netspeed         one program with two pills
      speed          Net speed: the pill, its lists of apps, its limits
      prayer         Prayer times: the pill, the times, its sound
      common         what both use
    phonesend        text and files between PC and phone
    pulse            PulsePill
      pill           the pill itself
      readings       processor, memory, graphics, and which apps use them
      cleaning       memory boost and cleanup of temporary files
      panel          the panel that a click opens
  shared             code that is built into the pills
    taskbar          their place on the taskbar, stacks, letters and look
    common           the menu, saving files, the log, talking to the hub
    optional         only for pills that ask for it in build.json
  pill-kit           the kit and the template for a new pill

tests                in the same order as src
  quick.ps1          the tests to run after each change
  all.ps1            everything, also with real programs on a hidden desktop
  hub, taskbar       the window, guide and updates; the taskbar, stacks and dragging
  netspeed, ...      what belongs to one pill
  real-programs      installs, updates and runs the real programs

tools                helpers for makers
  new-pill.ps1       starts a new pill
  try-pill.ps1       shows one pill on your taskbar
  try-hub.ps1        tries the whole app with your own settings
  ask-antivirus.ps1  asks the antivirus about the finished files
  art                draws the icons and pictures, makes the sound

docs                 how it works, making a pill, publishing
```

These appear while you work and are never in git: `dist` (what `build.ps1` made) and `try` (copies to try out).

## In the folder of a pill

| File | What it is |
| --- | --- |
| `widget.json` | What the hub shows: name, version, settings, how it works |
| `changes.json` | What is new and fixed in each version, as the users read it |
| `build.json` | How it is built, and which shared code it takes |
| `*.cs` | The code. Folders inside are built too |
| `icon.png`, `preview.png` | Its pictures in the hub |

In the installed app and in the code the folder of the pills is called `widgets`, and their file `widget.json`. That name stays: the settings of everyone who has Pill Hub are there.

## Where do I change

| To change | Look in |
| --- | --- |
| What one pill shows | `src/pills`, its folder |
| How all pills lie, move or look on the taskbar | `src/shared/taskbar` |
| The right-click menu | `src/shared/common/BarMenu.cs` |
| A page of the window | `src/hub/window/Pages.cs` |
| The words of the guide | `src/hub/guide/Guide.cs` |
| A version number | `src/hub/version.json`, or the pill's `widget.json` |
