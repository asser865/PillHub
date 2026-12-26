# Build plan

What Pill Hub is, page by page, how it moves, how light it has to be, and in which order things are built. Written 25 December 2026.

| File | What it answers |
| --- | --- |
| This file | What we build and in which order |
| [design/screens](design/screens/) | One picture of each page, and [every word on them](design/screens/WORDS.md) |
| [BACKEND_PLAN.md](BACKEND_PLAN.md) | Placing, settings, updates, failures and tests |
| [PROGRESS.md](PROGRESS.md) | What is done, what is next |

**Contents:** 1 The app · 2 Settled · 3 To decide · 4 Look · 5 Pages · 6 Added pages · 7 Signature element and limits · 8 Motion · 9 Values · 10 Construction · 11 Outside services · 12 Notices · 13 Tests · 14 Steps · 15 Releasing · 16 Risks · 17 Your part · 18 Your requests

## 1. The app in short

People open it for less than a minute and get one answer: **which pills do I have, and are they the way I want them?** Then: is there something new, and what else is there.

- Where the data comes from: the pills' own files, the taskbar, and the list on GitHub.
- What it never does: collect anything about the user, or change the taskbar for good.
- What it includes: the list of pills, a page for each, Get more pills, Hub settings.

## 2. What is settled

| Settled | Meaning for the build |
| --- | --- |
| One app for all pills, and people can add more | Each pill is a folder with a `widget.json` |
| Updates install very easily | One click, or none with automatic updates |
| Pills move left and right and lock one by one | One shared engine places all of them |
| Hub settings and right-click settings are different | Lasting choices in the hub, quick things on the pill. Nothing is in both |
| The look on the Rusty Files dock stays | Compared point by point with `design\dock` |
| Pills work on a see-through taskbar | Text colour is read from the bar, and a soft shade lies under it |
| Very light | The limits in part 7 |
| One project folder and one public repository | Source and downloads are in the same place |

## 3. What you still need to decide

| # | Question | My recommendation | Needed at step |
| --- | --- | --- | --- |
| D2 | A licence | MIT if others may use the source. Without one, all rights stay with you | 9 |
| D3 | Sign the programs? | Apply to the SignPath Foundation, which signs public open source projects for free; it needs D2 first, and lists itself as the publisher. Microsoft's own service is for individuals in the USA and Canada only. No signature stops the Windows warning at once: trust also grows with downloads | After release |

**Never added:** advertising, tracking, accounts, pills that switch themselves on.

## 4. The look

The window looks like a part of the taskbar it is about. It takes three things from Windows: dark or light, the accent colour, and the wallpaper.

### Colours

Fixed ones, from `hub\Look.cs`. All text is at least 4.5:1 on its surface.

| Job | Dark | Light |
| --- | --- | --- |
| Page | `#1E1F22` | `#FAFAFB` |
| List | `#17181A` | `#EEEFF2` |
| Buttons, fields, banners | `#2F3136` | `#E3E5EA` |
| Text, second text | `#F1F2F4`, `#ADB0B8` | `#191A1D`, `#575A62` |
| Needs attention | `#FFB52E` | `#9A5B00` |
| Main button and switches | The accent colour of Windows, moved until it is 3.2:1 on the page. Its text is black or white, whichever reads better | |

Colour never carries meaning alone: a switch also moves, a problem also has words.

### Type and size

| Use | Font | Size |
| --- | --- | --- |
| Page title | Bahnschrift, the lettering of gauges and signs | 28 |
| App name, titles of questions | Bahnschrift | 22, 20 |
| Text, labels | Segoe UI | 14, 13 |
| Help lines | Segoe UI | 12 |

The window is 960 × 700 at first and works down to 780 × 540. In a narrow one the group names go above their settings.

### Words

- One name for each thing: pill, Pill Hub, Lock position, Get more pills. Never "widget", "module" or "plug-in" on screen.
- Buttons say what happens. Errors say what happened and what to do next.

### Never

Grids of equal cards, small capital labels above titles, emoji as icons, decoration that says nothing, and any number added to fill space.

## 5. Every page

| Page | What it does | Picture |
| --- | --- | --- |
| A pill | What it is, its settings in groups, what its right-click menu has, its version, Remove | [net-speed](design/screens/net-speed.png), [prayer-times](design/screens/prayer-times.png), [phonesend](design/screens/phonesend.png), [pulsepill](design/screens/pulsepill.png), [interlude](design/screens/interlude.png) |
| Get more pills | New ones from the list, and Add from a file | [get-more-pills](design/screens/get-more-pills.png) |
| Hub settings | Lock all, updates, Start with Windows, folder | [hub-settings](design/screens/hub-settings.png) |

## 6. What the design was missing

| # | Was missing | Now drawn as |
| --- | --- | --- |
| N01 | A pill that already runs from another folder | [outside-copy](design/screens/outside-copy.png) |
| N02 | A pill that cannot start | [problem](design/screens/problem.png) |
| N03 | An update | [update](design/screens/update.png) |
| N04 | No pills at all | [no-pills](design/screens/no-pills.png) |
| N05 | A question before something is moved or removed | [question](design/screens/question.png) |
| N06 | Light mode, and an accent colour that is hard to see | [light](design/screens/light.png), [light-odd-accent](design/screens/light-odd-accent.png) |
| N07 | A small window | [narrow](design/screens/narrow.png) |

## 7. The signature element

**Your taskbar along the top of the window**, with your wallpaper behind it and the pills in the order in which they really lie there. A small lock shows on locked ones. A line glides to the chosen one, as Windows draws under the app in use.

**Smooth and light: the limits.** Measured on the user's PC on 25 December 2026.

| What | Limit | Measured |
| --- | --- | --- |
| Hub in the background | 32 MB, 0.5% of one core | 30 MB, 0.1 to 0.4% |
| Hub with its window open | 90 MB, freed when it closes | about 80 MB, then 30 MB |
| Graphics | 0% at rest | 0% |
| A pill from the kit | 25 MB, 0.1% | 23 MB, 0 to 0.1% |
| Net speed and Prayer times together | 32 MB, 0.5% | 27 MB, 0.3% |
| PulsePill | 25 MB, 0.5% | 22 MB, under 0.1% |
| Answer to one mouse move while dragging | 16 ms | 2.7 to 3.5 ms |

## 8. Motion

Movement answers a touch or shows what changed. Nothing waits for it.

| # | When | What happens | Time |
| --- | --- | --- | --- |
| 1 | A pill is dragged | It follows the pointer | at once |
| 2 | A pill makes way or goes home | It glides | 150 ms |
| 3 | Another pill is chosen | The line on the taskbar glides, the page fades in | 180, 130 ms |
| 4 | A switch is turned | The knob slides | 130 ms |

With "Show animations in Windows" off, the line and the page change at once.

## 9. The values behind the pages

| Shown | Where it comes from |
| --- | --- |
| On, Off, Closed | `hub.json`, and whether the program runs |
| The order on the taskbar, and the locks | The marks that the pills put on their windows |
| A setting | The pill's own file, read again each time the window comes to the front |
| New version, new pills | The list, checked at start and every 6 hours |

## 10. How the app is made

See [how it works](docs/how-it-works.md). **Left out on purpose:** any library, installer or service. Windows has all that is needed.

**Commands:** see [CLAUDE.md](CLAUDE.md#7-this-project).

## 11. Using outside services safely

- Only the list in this repository, over HTTPS. Every file is checked against its SHA-256 sum.
- A failed check or download changes nothing that is installed.
- PhoneSend talks only to Telegram, with the user's own bot.

## 12. Notices

| Message | When | How often |
| --- | --- | --- |
| An update or a new pill is there | After a check | Once for each version |
| Updates were installed | With automatic updates on | Once |
| A pill had to be put back to the version before | At once | Once |

Pills have notices of their own, such as the time of prayer. **Quiet for today** silences those.

## 13. Tests

| What | How |
| --- | --- |
| Reading `widget.json`, settings, packages, versions | `tests\test.ps1` |
| Start, stop, window, a pill that breaks down | `tests\live.ps1` |
| Make a pill, publish, install, update, change a setting | `tests\release.ps1` |
| Placing, dragging, locking, dock, readable text | `tests\bar\test.ps1` |
| PhoneSend | `tests\phonesend\test.ps1` |

## 14. The build steps

The table is in [CLAUDE.md](CLAUDE.md#6-the-sequence). For version 1.1.0:

| Step | What was made | Gate |
| --- | --- | --- |
| 1 | One folder with all pills, plans filled in | Every request is in part 18 |
| 2 | Shared engine for moving and locking | `tests\bar` passes |
| 3 | Text for see-through bars | Contrast measured, and seen on the real bar |
| 4 | Hub and right-click settings divided | No setting is in both |
| 5 | New window | Every page viewed as a picture; the user agrees |
| 6 | Light | Part 7 |
| 7 | Everything tested | `tests\all.ps1` |
| 8 | Repository | Nothing private in it |

## 15. Releasing

| Needed | State |
| --- | --- |
| Public repository | Done on 26 December 2026 |
| Licence | D2 |
| Signature | None. The README explains the warning |
| Not looking like someone else's app | Own name and icon. Spotify, Telegram and Rusty Files are only named |
| Privacy | Nothing is collected. The hub only downloads |
| Tested on Windows 11 | Not yet |

## 16. Risks

| Risk | What we do |
| --- | --- |
| A Windows update changes the taskbar | Placing is in one file, `shared\BarPlace.cs`. Without the parts it knows, a pill lies beside the clock |
| An antivirus stops an unsigned program | The page of the pill says so, and what to do |
| A broken update reaches everyone | The version before comes back by itself |
| Rusty Files changes its windows | The pills go to the taskbar |

## 17. What only you can do

| When | What |
| --- | --- |
| Now | Look at the new window and say if you agree |
| Now | Decide D2, the licence |
| Next days | Use it on your taskbar and dock for a day or two |

## 18. Where each of your requests went

| You asked for | Where |
| --- | --- |
| A much better design, without glitches | Parts 4 to 8, `hub\Window.cs`, `hub\Pages.cs` |
| Very light on processor, graphics and memory | Part 7 |
| One project folder with all widgets | `widgets` |
| One professional repository | This one |
| Move pills left and right, lock them one by one, no lag | `shared`, [how it works](docs/how-it-works.md#where-a-pill-lies) |
| Needed settings for each pill in the hub, others in the right-click menu | `settings` and `quick` in each `widget.json` |
| Keep the dock design | [design/dock](design/dock/) |
| Work on a see-through taskbar | `shared\BarLook.cs` |
| Use the template | This file and its neighbours |
