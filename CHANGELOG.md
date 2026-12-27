# Changelog

## Pill Hub 1.5.2 (27 December 2026)

**The hub**
- New: the first time you open Pill Hub, a short tour shows how to switch pills on, move them and let them share a place. "Show" in Hub settings brings it back.
- New: a pill that needs to know something asks for it when you switch it on: Prayer times asks for your city, Interlude for your music player.
- A new window. The list shows the pills themselves, on your own wallpaper, and the one you choose opens into the page beside it. No more empty top.
- Every page has the same clear order: what the pill does and what that is good for, how it works, then its settings. All controls stand in one column, in a small and in a large window.
- A setting that does nothing right now is grey, such as the volume while your music is paused.
- Scrolling is calm: the page moves as far as you turn the wheel or move your fingers on a touchpad, and turning the wheel never changes a setting by accident.
- All four taskbar pills can change their look while running. PhoneSend also picks up changes to its shortcut, notices and pill switch while running.
- One new page, Appearance, holds how your pills look: text size, weight, colour and background, for all pills or for the ones you choose. The pages of the pills no longer repeat it.
- New: Text contrast makes the letters and numbers stronger, and Text outline draws a thin edge around each one. Both are off until you turn them up.
- What you change in a pill shows in the open window by itself. A text colour of your own has its dot there too.
- When there is no room on the taskbar for a pill, the window says so.
- New: when a new version of Pill Hub or of a pill is out, a small card comes up and says what is new. "Update now" installs it.
- Lighter while it is open: it reads a settings file again only when the file has changed.
- New icons for all pills. The list of what a right-click does is gone.

**Net speed 1.7.2**
- A card comes up beside the pill when the data limit is passed, once each time.
- New: the data limit counts by day, by week or by month. You choose it in the list at the limit, for all apps and for each app.
- New: the prayer reminder has a sound of its own, soft bells, and no longer the sound of Windows.
- New: a limit for each app. Click the pill, open the app and type a number of GB. A card tells you when the app passes it, and the month view lists these limits.
- Lighter: while much is moving, it asks less often which apps are using the internet.

**PulsePill 1.8.2**
- New: temporary files can clean themselves. Set a size under "Auto clean" in the pill's panel, or on PulsePill's page in Pill Hub. Once that much in the Temp folder is a day old and not in use, it is removed. Off until you set a number.
- Deep cleanup leaves alone temporary files that carry the name of your antivirus.
- A new, larger panel. Click CPU, RAM or GPU to see which apps use it most, with their icons and real numbers.
- Deep cleanup. Scan looks for caches of apps and browsers, old temporary files, caches of Windows and the Recycle Bin, and shows how much each takes. You choose, and only then it cleans. You stay signed in everywhere, open apps are left alone, and the Recycle Bin is never chosen by itself.
- Boost works on every app that is resting, not only on about 20 known ones. It leaves alone the app you are using, apps that play sound, Windows and your antivirus. It then says what it measured, also when nothing was gained.
- Auto Boost tries again while memory stays full: after five minutes when it helped, after half an hour when there was nothing to free.

**PhoneSend 2.5.2**
- Setting it up is explained step by step in simple words, also the username that Telegram asks for, and the setup window comes up in front.

**On the taskbar**
- All pills are one set now: their words stand on the same two lines, their rings have the same size and thickness, and the letters are those of the clock of Windows. "Weight" in the settings makes them heavier.
- Net speed and PulsePill keep still while their numbers change. From 1000 Mb/s on, Net speed counts in Gb/s.
- PhoneSend has a small dot that is green when it is ready and orange when it is offline.
- Clear is the default, including after an update. It leaves the taskbar visible and gives both lines full strength. For more contrast, Automatic adds a background where needed. Dark and Light always show one. Your own text colour stays as you chose it.
- Pills take the right size at once when you change the scaling of Windows.
- Locked pills keep their order when the icons beside the clock need more room.
- Lighter: the pills no longer take more and more memory in the first hour, and they look at the taskbar less often while nothing changes. Net speed and Prayer times need much less of the processor when there is no Rusty Files dock.
- New: when the taskbar is full, pills share a place. Small dots beside it say how many there are and which one you see. Turn the wheel over it, or click the dots, for the next one; however fast the wheel spins, it goes one at a time. Point at it for a moment to see them all, and click one to keep it in front.
- New: drag a pill onto another and hold it there for a moment to put them together. To part them, press and hold the one you want out until it lifts and then drag it, or right-click it and choose "Take out of the stack".
- A pill with news comes to the front by itself for a little while: a prayer that is near, a data limit passed, something from your phone. "Let news come forward" in its right-click menu turns that off.
- Pills never lie over each other or over your apps, and come apart when there is room again.
- Prayer times: the sun and the moon stand in the middle of their ring.
- PulsePill: each name stands exactly over its number.
- PhoneSend has an icon beside the clock only while its pill is not on the taskbar.
- Places and settings are not lost when the power goes while they are saved, and no leftover files stay in the folder.

**One right-click menu for all pills** (Net speed and Prayer times 1.7.0, PhoneSend 2.5.0, PulsePill 1.8.0, Interlude 1.4.0)
- It looks the same everywhere, also on the icons beside the clock, and ends with the same lines: Lock position, Back to its usual place, Settings, Close.
- It closes with a click or tap anywhere else, with Escape, or with a second right-click.
- Arrow keys and screen readers work in it.
- PhoneSend: a right-click opens its own menu. Before, the menu of the Windows taskbar came up instead.

## Pill Hub 1.2.2 (came out with 1.5.2)

**The hub**
- A slow or silent internet connection no longer holds up a switch or closing Pill Hub.
- An update that is interrupted, by a power cut for example, is put right at the next start. Before, the pill could be lost.
- If a new version of Pill Hub does not run on your PC, the one you had comes back by itself.
- With automatic updates on, you are told what was installed, and a version that did not run is not tried again and again.
- Which pills are on is not forgotten when `hub.json` gets damaged.
- Installing an update works while the window is open, and also after Pill Hub was ended by force.
- Opening a `.pill` file while Pill Hub runs asks whether to add it.
- Pill Hub can be kept at the top of a drive.
- One damaged pill can no longer keep the others from starting.

**Net speed and Prayer times 1.2.2, PhoneSend 2.2.2, PulsePill 1.3.2**
- Pills stay on the taskbar when another program has windows that look like the Rusty Files dock.
- PhoneSend: on keyboards where Ctrl+Alt+C types a letter, such as the Polish one, it stays a letter and sends nothing.
- Net speed: its panel closes when the pill is gone.
- PulsePill: no longer keeps a little memory each time Explorer starts again.

## Pill Hub 1.2.1 (26 December 2026)

**Net speed and Prayer times 1.2.1, PhoneSend 2.2.1, PulsePill 1.3.1**
- Text has no dark edges any more on a dark taskbar. The shade behind it only comes where the bar is too light or too busy to read it without.

## Pill Hub 1.2.0 (26 December 2026)

- **PillHub-Setup.exe:** one file that installs Pill Hub with one click, without administrator rights.
- Pill Hub is in the start menu and in Windows' list of apps, and can be uninstalled there. Settings and history stay unless you choose otherwise.

## Pill Hub 1.1.0 (26 December 2026)

**The hub**
- A new window. Along the top is your own taskbar with your pills in their real order; choose one there or in the list.
- It follows Windows: dark or light, your accent colour, your wallpaper, and "show animations".
- Settings stand in groups. Each page also says what the pill's right-click menu has.
- **Lock all** and **Unlock all**.
- **Settings…** in a pill's menu opens its page.
- The window can be resized and maximized, and remembers its size.

**All pills**
- Moving and locking are new. A pill follows the pointer while you drag it, others make way, and a locked one never moves.
- Text stays readable on a see-through taskbar.
- The right-click menu holds quick things only. Lasting settings moved to the hub.

**Net speed and Prayer times 1.2.0**
- Prayer times: **Quiet for today**.
- Uses less processor time and memory.

**PhoneSend 2.2.0**
- New settings: show the pill, Ctrl+Alt+C, notice when something arrives.

**PulsePill 1.3.0**
- Choose which of CPU, RAM and GPU it shows.

**Interlude 1.2.0**
- **Settings…** opens its page in the hub.

## Pill Hub 1.0.0 (25 December 2026)

- First version: one app for all pills, with switches, settings, new pills and one-click updates. It was never published.
