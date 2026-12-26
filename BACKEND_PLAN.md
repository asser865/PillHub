# Pill Hub: the rules behind it

**Goal.** Someone opens the hub, sees their pills as they lie on the taskbar, changes one thing, and closes it.

**Scope.** One person, one PC, the main screen. Windows 10 and 11.

**Decisions already made** are in [PROGRESS.md](PROGRESS.md#decisions). Pages and movement are in [BUILD_PLAN.md](BUILD_PLAN.md). How the parts fit together is in [docs/how-it-works.md](docs/how-it-works.md).

## UI and UX

### Who it is for and what they ask

Somebody who installed a few pills and wants one of them different. They ask in this order:

1. Which pills do I have, and which are on?
2. How do I change this one?
3. Is there something new?

Everything else is secondary.

### Design principles

- **Lead with the answer.** The taskbar at the top shows it before anything is read.
- **Be honest.** "On" means that the program runs. If it does not, the page says "Closed" or what is wrong.
- **One place for each thing.** Quick things on the pill, lasting ones in the hub.
- **Stay calm.** The accent colour marks what is on, what is chosen, and the one main button.
- **Never lose anything.** Removing or updating a pill keeps its settings.

### Every state is designed

| State | What leads the page | Action |
| --- | --- | --- |
| No pills | "No pills yet" | Add one |
| All good | The pill's settings | |
| Runs outside the hub | "A copy outside Pill Hub is in use" | Move it in |
| Cannot start | What is wrong | Start it again |
| Update ready | What is new | Update |
| Working | What it is doing, such as "Starting" | Its buttons wait |
| Offline | "Could not reach the update page", and the last list stays | Check now |

### Quality bar for every page

- [ ] Works at 780 × 540 and at the size of the user's screen.
- [ ] Text contrast at least 4.5:1, marks at least 3:1. Measured.
- [ ] Everything can be reached with the keyboard, and the focus can be seen.
- [ ] A screen reader says the name and the state of each control.
- [ ] Right in dark and in light, and with a hard accent colour.
- [ ] Checked with the longest realistic text.
- [ ] Looked at as an image, then one unnecessary thing removed.

### Not allowed

Grids of equal cards. Small capital labels above titles. Emoji as icons. The same setting in the hub and in the right-click menu. A timer that works while the window is minimized. An animation that somebody has to wait for. A change to the dock look.

## First release

| Capability | What it does | When something is missing |
| --- | --- | --- |
| Switch a pill | Starts or closes its program, and remembers it | Says why it did not start |
| Change a setting | Closes the pill, writes its file, starts it | Keeps the old value |
| Add a pill | From the list or a `.pill` file | Refuses a damaged or unsafe one and says why |
| Update | Replaces the files of the package, keeps the user's | Puts the version before back |
| Move and lock | On the pill itself | |

**Limits.** Only the taskbar of the main screen. On a taskbar at the side of the screen pills cannot be dragged.

## Architecture

One process for the hub, one for each pill. They share no memory: settings go through files, places through marks on windows, closing through an event. See [how it works](docs/how-it-works.md).

## Contract between hub and pill

`widget.json` is the contract. Its entries are in [making a pill](docs/making-a-pill.md).

- **Missing values.** No file or no line means the default. An empty colour means automatic.
- **Compatibility.** The hub ignores entries that it does not know. A pill that needs a newer hub says so in `minHub`.
- **Failure.** A settings file is written beside the old one and then swapped, so half a file never exists.
- **Paths.** A package may only name files inside its own folder. Settings may also be in the user's application data.
- **Privacy.** Nothing from a pill's files goes into the hub's log or over the network.

## Outside access

The hub reads `catalog.json` at start and every 6 hours. Before anything is installed it checks the address (HTTPS), the size, the SHA-256 sum, the names inside the package, and that its `id` and version are the promised ones.

## Background work

| What | How often |
| --- | --- |
| Is every pill that is on still running? | Every 2 seconds; one that breaks down is started again, but not without end |
| Look for updates | At start, then every 6 hours |
| Window: look at the taskbar | Every 2 seconds, not while minimized |

## Local data

| File | Holds | Kept |
| --- | --- | --- |
| `hub.json` | Which pills are on, automatic updates, size of the window | Until the folder is deleted |
| `widgets\<id>\…` | The files under `data`, and settings | Also after Remove |
| `log.txt` | What went wrong | Started afresh at 200 KB |

## Domain rules: placing

1. A pill never lies over Start, the clock or another pill.
2. A locked pill stays at its place. Only fixed parts of the bar are stronger.
3. A pill that is not locked moves as little as possible, and goes home when there is room.
4. Dropped on a locked pill, it goes beside it, and nothing else moves.
5. Unlocking moves nothing.
6. The list of open apps keeps at least the room for a few buttons.
7. Each pill has its own place for the taskbar and for the dock.
8. All pills come to the same answer, in whatever order they start.

## Domain rules: readable text

Text is dark when the bar beside it is lighter than 155 of 255, and light again below 125. In between it stays as it is, so it cannot flicker. A shade lies under the letters only where they could not be read without it: none on a bar that is clearly dark (up to 80, for light text) or clearly light (from 185, for dark text), and more of it the closer the bar comes to the text's colour. While the pointer is on the pill there is none, because the pill is lit then.

## Upgrade path

A pill that ran from another folder is moved in with **Move it in**: its settings and history are copied, and the old folder stays. Positions from before version 1.1.0 are not taken over, because they meant something else.

## Acceptance tests

All use made-up data. The programs run in the temp folder or on a hidden desktop.

| ID | What is proved | Where |
| --- | --- | --- |
| T01 | Rules 1 to 6 of placing, with 233,295 checks of the arithmetic | `tests\bar\Tests.cs` |
| T02 | Five real pills on a pretend taskbar: drag, lock, more apps, restart | `tests\bar\Live.cs` |
| T03 | The same on a pretend Rusty Files dock, and back | `tests\bar\Live.cs` |
| T04 | Text on 59 even and 4 busy backgrounds | `tests\bar\Readable.cs` |
| T05 | Settings, packages, versions, unsafe paths | `tests\Tests.cs` |
| T06 | A pill that breaks down is started again, others are left alone | `tests\live.ps1` |
| T07 | From a new pill to an installed update, with a real window | `tests\release.ps1` |
| T08 | PhoneSend: sending, receiving, its pill on three kinds of bar | `tests\phonesend` |

### Trial on the real PC

1. Move the pills that run from other folders in.
2. Drag and lock each one, open and close many apps, restart Explorer.
3. Use it for a day or two, with the dock and without it.
4. Write down what happened in `PROGRESS.md`. What did not happen stays **unverified**.

## Open decisions

They are in [BUILD_PLAN.md](BUILD_PLAN.md#3-what-you-still-need-to-decide).

**Definition of done.** All tests pass, every request in part 18 of the build plan has its place, and the pills were used for a day on the user's own taskbar and dock without one moving by itself.
