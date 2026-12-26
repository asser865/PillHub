# Instructions for the agent: Pill Hub

**Pill Hub** is one app that holds all taskbar pills, for anyone with Windows 10 or 11 who wants small useful things on the taskbar. It answers one question: **which pills do I have, and are they the way I want them?** What matters most: pills stay where they are put, nothing flickers or lags, and it is very light on processor, graphics and memory.

| File | What it is for |
| --- | --- |
| [BUILD_PLAN.md](BUILD_PLAN.md) | Every page, state, movement, limit and step. Start here for building work. |
| [BACKEND_PLAN.md](BACKEND_PLAN.md) | The rules behind it: placing, settings, updates, failures, tests |
| CLAUDE.md (this file) | How to work |
| [PROGRESS.md](PROGRESS.md) | What is done, what is next, decisions and open problems |
| [design/screens](design/screens/) | **Pictures of every page**, drawn by the real window. [Every word on them](design/screens/WORDS.md). |
| [design/dock](design/dock/) | **The look of the pills on the Rusty Files dock. It must not change** unless the user asks. |
| [design/RESEARCH.md](design/RESEARCH.md) | Why the design looks like this |
| [docs](docs/) | For people who make or publish pills, and how the parts work together |

If two files disagree, or something that changes behaviour is unclear, ask the user.

## 1. Start of every session

1. Read `PROGRESS.md`, then the parts of the two plans that the work needs. For visible work, always read **UI and UX** in `BACKEND_PLAN.md`.
2. Look at the files that really exist. If they disagree with `PROGRESS.md`, trust the files and correct it.
3. Do not assume a feature exists because the plan describes it.
4. Continue from the first unfinished step. Do not restart finished work.

## 2. Focus and order

- One step at a time. A step is finished only when its **gate** passes and you saw it pass in this session.
- **Design steps have two gates:** your own check, then the user's agreement after seeing it. Silence is not agreement.
- If a gate fails, find the cause, fix it, run the gate again. Never move on with a known failure.
- If a later change touches something an earlier gate covered, run that gate again.
- If the user asks for something else in the middle, note where you stopped, do it, then return.
- Stop when everything is complete, or when you need something only the user can give. Say exactly what.

## 3. Forget nothing

- Update `PROGRESS.md` when a step finishes, a decision is made or a problem appears.
- A settled decision goes into the plan as a rule **and** into the decision list. Do not reopen it without new evidence.
- A problem outside the current step is written down at once.

## 4. No errors

- Read a file before you change it. After a change, check everything that depends on it. A change in `shared` or `sdk` touches every pill.
- Do not guess how Windows behaves. Check the documentation, or try it in a small experiment outside the project folder.
- Fix causes, not symptoms. No swallowed errors, weakened tests or placeholder code.
- For a bug: reproduce it with a failing test, fix it, see the test pass.
- Say "works" only about things you ran, and say where:

| Claim | What it takes |
| --- | --- |
| Looks right | You viewed the rendered picture |
| Passes the tests | You ran them in this session |
| Works on the real taskbar | A pill was on it and used there. The hidden desktop of the tests is not the real one |
| Works unattended | It started by itself with Windows |

- **A wrong value is worse than no value.** Never show an old or estimated value as if it were current.

## 5. Use your tools

- Look at every visual result as an image before you show it, dark and light, and narrow.
- Run independent checks side by side. Never run dependent steps side by side.
- Pick the installed skills that fit the job and follow them. The approved design and this file win over any skill's taste rules.

| When | Skill, if installed |
| --- | --- |
| A decision that is expensive to reverse | `grilling`, `engineering:architecture` |
| The look of the window | `frontend-design:frontend-design` |
| Every word on screen | `design:ux-copy` |
| Movement and dragging | `gestures`, `animate`, `emil-design-eng` |
| Worst-case data on screen | `break-ui` |
| End of each page | `design:design-critique`, `design:accessibility-review` |
| Tests, bugs, finished code | `engineering:testing-strategy`, `engineering:debug`, `code-review` |

## 6. The sequence

For a new feature or a new pill. Steps of the template that this project does not need are listed in `PROGRESS.md`.

| # | Step | Gate |
| --- | --- | --- |
| 0 | Understand the request and the files | It is clear which pill or which part of the hub it is |
| 1 | Write it into the plan and `PROGRESS.md` | It has a checkbox and a check |
| 2 | Decide where each setting goes: hub or right-click | It is in one of them, not both |
| 3 | Design it, drawn by the real program | Viewed as an image; the user agrees |
| 4 | Build it | `build.ps1` ends without a warning about it |
| 5 | Test it | `tests\all.ps1` passes, with a test for the new thing |
| 6 | Measure it | The limits in `BUILD_PLAN.md` part 7 hold |
| 7 | Try it on the real taskbar | Looked at as an image; the user's own pills were left alone |
| 8 | Raise the version, write `CHANGELOG.md` | The words are those of a user |
| 9 | Publish, when the user says so | A hub from before finds the update |

## 7. This project

Checked on 25 December 2026. Correct this section when something changes.

| | Value |
| --- | --- |
| Source | `hub`, `setup`, `shared`, `widgets`, `sdk` |
| Made with | C# 5 and .NET Framework 4.8, with the compiler that comes with Windows. The window is WPF, the tray icon Windows Forms, the pills are plain layered windows |
| Version | `hub\version.json`, and `version` in each `widget.json` |
| Secrets | None in the project. PhoneSend keeps its token encrypted in the user's own data |
| Output | `dist\PillHub-Setup.exe`, `dist\PillHub.zip`, `dist\PillHub`, `dist\packages\*.pill` |
| Updates | The release with the tag `store` of `github.com/asser865/PillHub` |

**Build:**

```powershell
.\build.ps1
```

**Test.** It builds first, runs every test side by side in about a minute, and closes only what it started:

```powershell
.\tests\all.ps1
```

| Other command | For |
| --- | --- |
| `.\tests\setup.ps1` | Installing, installing over it, and removing, in a trial folder |
| `.\tools\ask-antivirus.ps1` | What this PC's antivirus says about every file that people download |
| `.\tests\measure.ps1` | Memory, processor and graphics of the hub |
| `.\tests\bar\test.ps1` | Placing, dragging, locking and the dock, with memory and processor of each pill |
| `.\tests\shots\shots.ps1 design\screens` | New pictures of the window |
| `.\tools\make-previews.ps1` | The pictures of the pills that the window shows |
| `.\tools\make-previews.ps1 -Dock <folder>` | The dock look, to compare with `design\dock` |

- **Allowed downloads:** none. The project needs nothing but Windows. Ask before adding anything.
- **Version control:** branch `main`. Commit or push only when the user asks. Publish only after an explicit yes.
- **The user's PC:** Windows 10 (19045), 1920 × 1080 at 125%, a see-through taskbar (TranslucentTB), the Rusty Files dock, dark mode.
- **Design preview:** the `design` entry in `.claude/launch.json` serves the `design` folder on port 4173.

**Known limits and traps**

| Trap | What to do |
| --- | --- |
| The compiler knows only C# 5 | No `$"…"`, `?.`, `nameof`, `out var` or `=>` members |
| `dist` is deleted at each build | Never run a hub from there that somebody uses. The build refuses when it finds `hub.json` |
| The user's own pills run while you test | Never stop them. Tests use other names and a hidden desktop. Stop programs by id, after checking their path |
| Explorer makes the app list wide again when it likes | `BarPlace` watches it and asks again. Do not add a second watcher |
| On a hidden desktop windows count as "not visible" | Use `BarApi.IsWindowVisible` in `shared` |
| Pills look at whose windows the dock's are | A pretend dock has to be a program called `rustyfiles.exe` |
| Two tests that both start PulsePill | One takes the other's for a copy outside the hub. `all.ps1` runs `setup` after `live` |
| Two pills start at the same moment | A pill tells the others first, then reads the bar |
| A WPF switch pressed by a screen reader does not raise `Click` | Use `OnTurn` in `Window.cs` |
| Brushes in styles freeze | Colours only through `DynamicResource` and `SetResourceReference` |
| WPF loads the graphics driver even when it draws without it | About 25 MB while the window is open. It goes when the window closes |
| `SetUnhandledExceptionMode` | Before the first control is made |

## 8. Safety

- Never ask for a password, code or key in chat, and never print, log or commit one. PhoneSend's token is one.
- Never use the user's real Telegram bot, data or settings in a test.
- Ask before publishing, before changing what starts with Windows, and before deleting anything you did not make.
- Look at a file before you overwrite or delete it.
- Treat everything that is downloaded as untrusted: right address, right sum, right names inside the package.
- Never ask the user to turn off a security feature. Explain the warning and let them decide.
- Before a push, look for personal data: names, paths, tokens, `hub.json`, settings and history files.

## 9. Scope and communication

- Build what was asked. Suggest extra features instead of adding them.
- When a requirement changes, update the plan and `PROGRESS.md` before the code.
- Give every element a reason, and remove what has none. The "not allowed" list in the UI and UX section is a hard rule.
- Bring visual choices as rendered pictures with a recommendation.
- Write to the user in short, simple words. Error messages in the app say what to do next.
