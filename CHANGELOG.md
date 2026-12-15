# Changelog

All notable changes to Spark. New entries are added automatically by the release workflow.

## [3.2.8] - 2026-12-15

- 3.2.8: fix Replay viewer update failing while the viewer is open ([`5611ca8`](https://github.com/heisthecat31/Spark/commit/5611ca8a04140651b441ef9b8732fd429cf141a2))

**Full changes:** https://github.com/heisthecat31/Spark/compare/update-3.2.7...update-3.2.8

## [3.2.7] - 2026-12-08

- Add AI Director camera and direct memory camera writes ([`e0405b4`](https://github.com/heisthecat31/Spark/commit/e0405b4efea77421924ecf64d4e8823000d56306))
- 3.2.7: crisp text, resizable dashboard, trimmed tabs, new wiki link ([`f3c07a4`](https://github.com/heisthecat31/Spark/commit/f3c07a4509069bd604e1f6cd1b6df7aedc8d9abb))

**Full changes:** https://github.com/heisthecat31/Spark/compare/update-3.2.6...update-3.2.7

## [3.2.6] - 2026-12-02

- Fix settings corruption, stop tracking SecretKeys.cs, add release workflow ([`d5c1341`](https://github.com/heisthecat31/Spark/commit/d5c13415238fbbef7c1d7428d76f39f5e042fb89))
- Fix release script failing on multi-line commit messages ([`43c4c48`](https://github.com/heisthecat31/Spark/commit/43c4c4893f75947961e60fff74449e64ba1562d0))

**Full changes:** https://github.com/heisthecat31/Spark/compare/update-3.2.5...update-3.2.6

## [3.2.5] - 2026-11-15

Replaced all VRML to EML,
Added team logos and overlay upgrades,
Added new replay viewer and replay recorder option (includes voices in replays).

## [3.2.4] - 2026-11-04

Fixed overlays and improved them,
Also fixed ui bug with tabs.

## [3.2.3] - 2026-10-05

### Music tab: EchoVRMusic (replaces Echo Speaker System)
Your PC's music, playing out of Echo VR's own in-game speakers.

- **Real in-game speakers.** Audio goes through Echo's own sound engine, from speakers placed around each map. No virtual audio cable and no API access needed.
- **One-click install.** Open the Music tab and press **Install EchoVRMusic**. It installs into the Echo VR folder Spark already knows, and sets up the `plugins` folder and the plugin loader for you. It tells you if Echo VR is still running.
- **Settings right in the tab, applied in game instantly:**
  - volume
  - "Silent beyond" (cut-off distance)
  - full-volume radius
  - nearest speakers only
  - stereo
  - pause Echo's own music
  - all of Windows or one app as the source
- **Speakers built in** for the Arena, Dyson, Surge, Combustion and Fission. The lobby uses its own speakers, and on other maps the music plays beside you.
- **Ctrl+Alt+M** turns the music on and off in game.
- **Matches your Spark theme,** including live theme changes.

### Map testing invite
A one-time popup inviting PC players to the Echo VR map testing Discord, where you can install custom maps and play them online with others.

### Fixes
- The Quest IP search can no longer crash Spark when pings fail.
- Speed and velocity stats now use the API's measured frame rate instead of the target rate, so they stay correct when polling runs slower than requested.
- The API fetch loop no longer holds a background thread while it waits between frames.

### Removed
- **Echo Speaker System:** the separate Unity app, its installer, its update check, and the virtual audio cable setup. The **Speaker** tab is now **Music**, and its switch in Settings is renamed to match.

## [3.2.2] - 2026-10-05

### Music tab: EchoVRMusic (replaces Echo Speaker System)
Your PC's music, playing out of Echo VR's own in-game speakers.

- **Real in-game speakers.** Audio goes through Echo's own sound engine, from speakers placed around each map. No virtual audio cable and no API access needed.
- **One-click install.** Open the Music tab and press **Install EchoVRMusic**. It installs into the Echo VR folder Spark already knows, and sets up the `plugins` folder and the plugin loader for you. It tells you if Echo VR is still running.
- **Settings right in the tab, applied in game instantly:**
  - volume
  - "Silent beyond" (cut-off distance)
  - full-volume radius
  - nearest speakers only
  - stereo
  - pause Echo's own music
  - all of Windows or one app as the source
- **Speakers built in** for the Arena, Dyson, Surge, Combustion and Fission. The lobby uses its own speakers, and on other maps the music plays beside you.
- **Ctrl+Alt+M** turns the music on and off in game.
- **Matches your Spark theme,** including live theme changes.

### Map testing invite
A one-time popup inviting PC players to the Echo VR map testing Discord, where you can install custom maps and play them online with others.

### Fixes
- The Quest IP search can no longer crash Spark when pings fail.
- Speed and velocity stats now use the API's measured frame rate instead of the target rate, so they stay correct when polling runs slower than requested.
- The API fetch loop no longer holds a background thread while it waits between frames.

### Removed
- **Echo Speaker System:** the separate Unity app, its installer, its update check, and the virtual audio cable setup. The **Speaker** tab is now **Music**, and its switch in Settings is renamed to match.

## [3.2.1] - 2026-09-14

Added replay analyser as a tab, merged from separate repo,
Fixed combat dashboard kill feed not updating,
Added name converting for combat gun names and stuff,
Added more TTS speed options,
Added private match only option to Ping Spike TTS,
Added option to fix broken .butter files to convert to .echoreplay files,
Updated how butter files record to hopefully avoid future corruption.

## [3.2.0] - 2026-09-07

Friends tab now lets you join friends that are in lobbies,

### Echo speaker has been updated to add many new features and bug fixes.

- Added a "Pause when not in game" setting - Windows pauses your music or video when Echo VR is not reporting an active match, and resumes it when you are back in. Works with anything that uses the Windows media controls (Spotify, YouTube in a browser, VLC)
- VB-CABLE is now detected as well as Virtual Audio Cable. If neither is installed, ESS names a recommended one and gives you the download link
- If the cable you used before is gone but another one is installed, ESS switches to it instead of failing
- Your selected app is now put back on the virtual cable automatically when ESS starts, instead of having to re-pick it
- Fixed ESS hanging on startup with no window and no error when the audio device could not be opened - the only way out was Task Manager. It now explains the problem and lets you pick a different input
- Fixed apps being left stuck on the Virtual Audio Cable after ESS exits or crashes. Every redirected app is now put back on the device it was actually using, not just the selected one
- Fixed a silent or near-silent GoalHorn.wav permanently muting every speaker after a goal
- Fixed the update check offering older releases as updates
- Fixed spawn room logging that could add tens of MB to the Unity log file every session
- Much lower Echo VR API polling when running standalone, and smoother listener movement in the arena
- Fixed settings being wiped on launch if ESS was installed to a folder whose path contained "reset"
- Update checks and release notes now come from github.com/heisthecat31/Echo-VR-Speaker-System

[Created by [iblowatsports](https://github.com/iblowatsports) - fork maintained by heisthecat31]

## [3.1.9] - 2026-09-06

Revamped quest spectator mode to be simple spectator mode,
Added friends tab again and fixed theme issue.

## [3.1.8] - 2026-09-03

Added overall community play time and leaderboard,
Added new colour preset in themes.

## [3.1.7] - 2026-08-28

Added combat dashboard,
Fixed ui glitches,
Improved api detection,
Improved server location detection,
Changed all time total to only go up when echo is open.

## [3.1.6] - 2026-08-28

Full UI overhaul,
Media controller bug fixed not detecting clicks,
Clips Controller bug fixed not detecting clips,
Performance boost by updating event logger,
Updated update function,
Removed useless code and update systems,
Improved theme controller,
Added session logger,
Tracking all time spark usage when echo is open (minutes).

## [3.1.5] - 2026-08-09

Added Combat API, thanks to dualgame,
Casters Message ME.

## [3.1.4] - 2026-08-06

Added Caster Mode (DM me if you are a caster for more info)
Fixed TTS (current cache will be ignored)

## [3.1.3] - 2026-07-22

Added ping spike TTS option,
Added option to remove exit warning message.

## [3.1.2] - 2026-07-21

Spectator ping now shows in player pings section.

## [3.1.1] - 2026-07-19

Reverted to old TTS since the api is back online, backup offline TTS will be used if api cannot be reached again.

## [3.1.0] - 2026-07-02

Temporarily changed how TTS works until ignite API comes back online,
Pre-packaged .NET into spark so no 3rd party downloads required (spark is significantly larger by this).

## [3.0.9] - 2026-07-01

Fixes broken server lookup.

## [3.0.8] - 2026-06-17

Added specific numbers option to TTS, "18.67" instead of just "18.6",
Fixed issue causing spark black screen using oculus dash,
Added echo combat dashboard,
Updated overlays (they are still broken a bit),
Fixed issue causing settings to reset for spark,
Updated loading screen tips option,
Fixed 60hz option in replay and updated replay accuracy.

## [3.0.7] - 2026-05-31

Added echovr.exe detection so executable path does not to be exact.
Added combat update for bullet visuals on guns missing them.

## [3.0.6] - 2026-05-17

Hid FriendTab,
Added Update checker on startup,
Included needed .NET components in build,
Fixed crashing issues at startup.

## [3.0.5] - 2026-04-27

Added friends tab,
Added Web browser tab,
Option to hide tabs in settings,

## [3.0.4] - 2026-04-19

Update 3.0.4
Added MediaController,
Added new clipping option,
Updated version number,
Added Sickmave into about section.

## [3.0.3] - 2026-04-15

UI Overhaul (rounded ui)
Fixed bug causing default theme to pink, 
Upgrade to .NET 10
