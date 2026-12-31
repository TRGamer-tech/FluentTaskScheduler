# To Do:

1. ~~**Weekly/Monthly triggers skip today.** If today is one of the selected days and the scheduled
   time hasn't passed yet, a Weekly or Monthly trigger should fire today and then continue on its
   normal cycle. Instead it always rolls to the next occurrence, skipping today even when it should
   run. Daily triggers do not have this problem. Pre-existing behavior, not caused by the refactor.~~
   (Done: the editor keeps the start date you pick, and Windows runs a weekly or monthly trigger on
   the first chosen day from that date on, today included.)
2. **"Queue" / "Stop existing instance" policies don't apply to manual Run.** Manually clicking Run
   while a task is already running always starts a new instance in parallel for these two policies,
   even though "Do not start" and "Parallel" behave correctly. Likely a Windows Task Scheduler
   limitation: `RunEx` (manual run) only honors IgnoreNew/Parallel; Queue/StopExisting are only
   enforced when a trigger fires while an instance is running. Needs research for an app-side workaround.
   (The README now says that a start from the app ignores the task's conditions and its rule for an
   instance that is already running.)
3. ~~**Tray icon running-task badge is unreliable / unreadable.** Pre-existing: (a) the badge is only
   recomputed when the task list reloads (page load, Refresh, F5), not when a task starts/stops/finishes;
   (b) it is drawn on a 32px bitmap with a 14px circle and ~7.5pt number, which Windows downscales to 16px
   in the tray, making the digit an illegible blob.~~ (Done: the count is read from Task Scheduler every
   10 seconds, and the icon is drawn at the size the notification area shows it, with a 9 px digit at
   16 px, for the display the taskbar is on.) There is still no taskbar-button badge, only the tray icon.
4. ~~Translate the v1.9.0 additions (Snooze, Pipelines, Dashboard analytics, Library/Templates, onboarding slides) into `de-DE`, `ja-JP`, `zh-CN`.~~ (Done: all 217 v1.9.0 keys translated into all three locales; every `.resw` now has identical key counts.)
5. ~~Submit the Scoop / Chocolatey / WinGet manifests of v2.0.0 once its GitHub Release is published. They are in `packaging/`, written by the release workflow for the files of the draft; CONTRIBUTING.md says where each one goes.~~ (Done: submitted on 2026-12-22.) The three status lines in the release notes still have to be
   updated as each package goes live.
6. ~~**Fix the in-app auto-updater's arch collision before ever uploading `releases.win.json`/`.nupkg` to a GitHub Release.**~~ (Done: Fixed in V1.9.0. Added -c win-x64/win-arm64 at pack time, and pass ExplicitChannel to UpdateOptions).

# Changelog:

## [V2.0.2] - not published yet

### Updates and installation
- After an update of an app that is installed for all users, only administrators can change its
  files, as right after the installation. The update also puts right what an earlier one left behind.
- An update is also found when the computer was offline as the app started, or when a download
  stopped moving. The app tries again after a minute, ten minutes and an hour.
- A program or script started from the app no longer keeps an update from being installed.
- Uninstalling an app that was installed for all users removes the updates it had downloaded.

### Editing tasks
- Saving a task writes only what you changed. What a snooze or another program changed while the
  editor was open stays, and if both changed the triggers or the actions, the editor says so.
- A task keeps its access rights when it is renamed or moved, and moving it no longer starts a task
  that runs whenever it is registered.
- A task of a domain account stays with it although a local account has the same name.
- A task of another user that runs without a stored password can be changed. Windows wants the
  password for that, and the editor now asks for it.
- A task that needs a password no longer keeps the rest of its folder from being renamed.
- A task you may not read is no longer taken for deleted.
- Tasks that wait for an idle computer without saying how long can be edited, and so can those that
  also start on a state change inside Windows.
- Triggers: the last week can be taken off a monthly one, "every 90s" is no longer saved as every
  minute, a new type keeps the id and the time limit, and the suggested expiry is never in the past.
- Arguments of several lines are shown and kept.
- Text left in the box of an option that is off no longer keeps a task from being saved.
- Enter saves the number typed right before it.
- Task files in UTF-8 can be imported, and the import shows what is in its way.

### Task list and folders
- With the history of Windows switched off, the list also shows what became of a task you started,
  stopped or changed, and it is read again when the window comes back to the screen.
- Selected tasks stay selected when the sorted list changes its order.
- The menu key and Shift+F10 open the menu of the selected task, and the keys of the list work at
  once for a task that the dashboard leads to.
- A click on a category filters the list and no longer opens the task as well.
- Ctrl+R held down starts the selected tasks once instead of over and over.
- The pane keeps up with the folder tree, and in a narrow window it closes after a click on a folder.
- A task whose schedule is switched off no longer shows a next run.
- The run figures in the details cover the whole period and not only the newest 500 events.
- A message with a line for each of many tasks can be read to its end.

### Snoozing and reminders
- A snoozed task that you enable, disable or delete is no longer snoozed and stays the way you left
  it.
- A snoozed task that the app cannot see, for example without administrator rights, is not left
  disabled for good, and it is no longer reported as disabled once Windows has enabled it.
- A snooze that ends while the computer sleeps is over soon after it wakes up.
- Reminders are on time after the computer has slept, and a task with a random delay is announced
  once instead of again and again.

### Command line
- `--run`, `--enable` and `--disable` refuse more than one path. A path with spaces and without
  quotes could start or disable a task that was not meant.

### Settings, scripts and windows
- A script you have not saved is back in the editor after the app was closed or restarted.
- Settings that cannot be read when the app starts, as another program has the file open, are no
  longer replaced by the defaults. They apply as soon as they can be read.
- A power cut right after a change no longer costs you your settings or scripts.
- Importing settings changes only what the file mentions.
- Copies of scripts that were running when the app ended no longer stay in the data folder.
- A window that is asked for comes to the front, on a display that is there, and the app ends with
  all of its windows, also when there are three or more.
- Screen readers announce a problem again when a second try fails.

### Speed
- The app starts faster. On the computers that build it, the list can be used after 0.9 instead of
  1.3 seconds with an x64 processor, and after 1.7 instead of 2.3 with ARM64.
- Task Scheduler is asked for the tasks of several folders at once. They are listed in little more
  than half the time, at the start as well as with F5.
- While a task runs and the window is hidden in the notification area, the app no longer goes on
  drawing the task's progress ring. On the same computers that took 6 % of a processor core for as
  long as the task ran.
- The look for tasks that run soon, which comes every five minutes, no longer reads the tasks of
  Windows itself. It takes up to 15 ms instead of up to 0.7 seconds.

### Memory and disk space
- The details of a task leave the memory when you close them. Until now all that were opened stayed,
  with their history, for as long as the app ran.
- A second window that is closed for good leaves the memory as well. Each of them left about 30 MB.
- So does what a window showed before a change of the language, of OLED black or of smooth scrolling,
  for which it is built anew. Each change left about 7 MB.
- The package an update came in is deleted once the update is installed. It took over 70 MB of the
  disk.
- The app takes 185 MB of the disk instead of 176, and the downloads are up to 3 MB bigger. The
  faster start needs 18 MB more, and 9 MB of that is saved elsewhere: the app comes without files
  that only a debugger reads, and without the texts of WinUI in 82 languages that it does not speak.

## [V2.0.1] - 2026-12-30

- A snooze ends on time although the app is closed, and also after it was uninstalled. For every end of
  a snooze, a hidden task in Windows enables the snoozed tasks and then deletes itself. The app shows
  neither these tasks nor their folder, `\FluentTaskScheduler Snooze`. (#40, suggested by jame_581)
- The entries of the navigation pane have colored icons. High contrast themes keep the plain ones.
  (#45, suggested by thefpspower)
- While all windows are hidden in the notification area, the app asks Windows to run it
  power-efficiently. Its priority stays the same, so reminders and completion actions are not held
  up on a busy computer. (#43, suggested by Recent-Simple-5991)
- Clicking another folder in the tree no longer freezes the window. The tree's highlight is now put
  right after a click has been dealt with instead of in the middle of it, where each correction set
  off the next one. A UI test clicks through several folders. (#41, reported by
  Recent-Simple-5991, confirmed by BassemZouari and digital-wish-with-tush)
- In a batch file, an answer of the command line goes where it is sent. `--list > tasks.json` left an
  empty file, a pipe to another program got nothing, and `> nul` showed the answer all the same.
- The pictures in the README show the colored icons.
- The README says how to save an answer in PowerShell, where `>` alone leaves an empty file.
- When another program has one of your files open, the Setup copies the file back instead of moving
  it. A Setup that is killed during that copy no longer leaves half a file behind for good: the next
  start of the app deletes it, and so does Delete App Data.
- The README names the folder `KeptBySetup` where it explains how to delete the app's files by hand,
  and says why a Setup that was interrupted should be run again before the app is started.
- The README no longer claims that PowerShell waits for the app's answer when it only goes into a
  variable. It has to be passed on with a pipe, as the examples do.
- CONTRIBUTING says how 2.0.0 was submitted to winget, Scoop and Chocolatey, what to do when winget's
  tool cannot synchronize the fork, and how Scoop gets the right hashes after a release was replaced
  under the same number.

## [V2.0.0] - 2026-12-22

This is the build that replaced the one of 2026-12-21 under the same number. What the build before
does not have is listed first.

### New in this build
- The Setup MSI can take the place of an older version, and of a build with the same number. Over
  1.9.0 the one of the build before left out two files, without which the app did not start, and the
  old version's uninstall deleted the settings and scripts. Now every file is installed, the user's
  files are carried over the uninstall, and an installation that broke this way is repaired.
- An installation for all users looks for updates without administrator rights too. The prompt says
  that Windows will ask for them, and Windows asks once the user agrees to the restart.
- After such an update Windows lists the new version as installed, in its Settings and for winget.
- The Setup asks a running app to end, and the app ends when an installer needs its files or the
  user signs out. Before, an installer could not close it in the notification area and wanted
  Windows restarted.
- The Setup preselects "just for you" if the app is installed for one user.
- winget recognizes an installed app, also one that was installed with the Setup, and upgrades it for
  whom it is installed: for one user or for all. Chocolatey does the latter as well. Before, both
  put a second copy next to an installation for all users.
- The app could crash while it was closing, when a timer or a finished task still reported to its
  window.
- The release workflow completes the MSI after packing it, and installs it over 1.9.0 and over the
  latest release before it makes a draft: for all users and for one, on x64 and ARM64, with the
  older version running. The update of an installed 1.9.0 is gone through for all users as well.

### The whole version
The app was rebuilt on a Core library that holds all logic and is tested on its own, with the
window, pages and dialogs only binding to it. Two reviews went over every part of it, and every fix
has a test; the UI tests drive the published app on Windows x64 and ARM64 in CI. It now runs on
.NET 10 and Windows App SDK 2.7.

### Fixed issues
- Triggers keep the type and time you set, also for weekly and monthly triggers, and keep their time
  zone (#21).
- Saving a task keeps its run time limit, account and every setting the editor does not show (#28).
- Tasks created in the Windows Task Scheduler show up, and the list follows tasks that other programs
  create, change or delete while the history log is on (#29).
- Tasks exported on another computer or for another user can be imported: the app shows what they run
  and lets you choose the name, folder, account and privileges first (#30).
- The welcome tour has a fixed height (#24), the app follows the WinUI 3 styles (#26), and the
  navigation pane folds to icons and then to a menu button in narrow windows (#27).
- The main page was split into a shell, the task list, the folder tree and dialogs (#25).
- The SHA-256 table in the release notes is written by the release workflow from the files it
  attaches, so it can no longer disagree with the downloads (#31).

### Tasks and folders
- Renaming or moving a task or folder updates the completion actions of other tasks that start it,
  and keeps its snooze. A task Windows protects is left where it was instead of being copied.
- The task list opens on the folder you chose last. A new task goes into the folder the list shows,
  also one made from a template or a script of the library.
- The editor suggests saved tags as well as categories, and separates tags at a Japanese or Chinese
  comma too.
- The task details fit a narrow window, and every failure is told in the app's language.
- A disabled task shows no next run.

### Snoozing, dashboard and notification area
- A snooze follows its task when the task or its folder is moved or renamed, a snooze until a picked
  time follows a change of time zone, and a run a snooze refuses no longer blames a global snooze.
- The dashboard shows no figures from half-read data, reads only the task that ran after a run,
  rests while its window is hidden, and writes hours the way your clock does.
- The notification area icon comes back after Explorer restarts, and its running-task count and
  pause sign can be read at any display scaling.
- A new app icon in the Fluent style: a calendar with a clock, with an image of its own for ten
  sizes from 16 to 256 pixels. The notification area shows the image of its size as it is; at a
  scaling the icon has no image for, the next larger one is made smaller.

### Quick actions, library and script editor
- The output of sfc, DISM and other console programs arrives in full and in the right encoding.
- Tab indents the selected lines of a script.
- When a setting rebuilds the pages, as a change of language does, the script stays in the editor
  with its output, and a script or quick action that is running runs on.

### Your settings and scripts
- The app keeps its files in `%LOCALAPPDATA%\TRGamer-tech\FluentTaskScheduler`, outside the folder
  of the installer, and moves them there at its first start. Uninstalling and every way of updating
  from 2.0 on leave them alone. Scripts saved with 1.9 also stay where tasks created back then run
  them from.
- "Delete App Data" in the settings takes them off the computer: it resumes snoozed tasks, switches
  Start with Windows off, ends the app and deletes its files.
- Start with Windows survives a reinstallation and an upgrade by a newer Setup MSI.
- Uninstalling asks a running copy of the app to end first, and a start by the installer never
  opens the window, also for an installation for all users.

### Texts, updates and packaging
- 263 texts that nothing showed were removed; German says "du" throughout; Japanese and Chinese use
  Windows' own terms, and every text of both languages was reviewed again.
- An update you put off is offered again instead of being installed at the next start.
- The command line is answered by the program in the `current` folder; the README says so, and the
  Scoop manifest points there.
- A release installs, starts and uninstalls its MSI, and takes an installed 1.9.0 to the new
  version the way its updater does, before it makes a draft. It also writes the manifests for
  winget, Scoop and Chocolatey for the files it has built.
- The README's screenshots are taken by the UI tests, and other UI tests change the display scaling
  while the app runs.

### Accessibility
- Controls a screen reader could only call "button" or "combo box" have names, neighbours that were
  called the same are told apart, and page titles and sections are headings.
- A screen reader is told how a quick action ended, what a check for updates found and what the
  next slide of the welcome tour says. The release notes can be scrolled with the keyboard.
- Every page and dialog is checked against the rules of Accessibility Insights for Windows, and
  walked with the Tab key, by the UI tests.

## [V1.9.0] - 2026-07-25

### Task Chaining & Execution Pipelines
- New "Completion Actions" section in the task editor: chain downstream tasks to run when a task
  succeeds (exit code 0) or fails (any other code), configured through a dedicated Fluent-styled
  dialog (`TaskPipelineDialog`).
- An event-driven `TaskPipelineService` watches the Task Scheduler operational log (no polling) and
  starts the configured downstream tasks, with cycle detection and a rate limit to prevent runaway
  chains.
- Tasks with a configured pipeline now show a "Chained" badge in the task list.

### Global Snooze / Pause
- "Snooze All Tasks" pauses task execution app-wide for 30m / 1h / 3h / until next reboot / a custom
  time, with an optional "suspend scheduled triggers" mode that disables tasks at the OS level and
  restores them automatically when the snooze ends.
- Snooze status is surfaced via a banner on the task list, a toolbar button next to Sort, and the
  system tray icon/tooltip.

### Dashboard Analytics
- Added a 24-hour execution heatmap, a health-score ring, average/longest run duration, 24h/7d
  throughput, and a filterable live execution log (Success / Failed / Snoozed).
- Replaced the old per-task history polling with a single bulk read of the Task Scheduler event log,
  which is both faster and the basis for the new analytics.
- The Dashboard now fills the full available width instead of being centred inside a fixed 1400px
  column, which left large empty gutters on either side with the sidebar open (#20).
- All figures stay hidden until a load finishes, so partially-populated or zeroed statistics no
  longer flash on screen while the Dashboard is refreshing.

### Library: Task Templates + Scripts, merged
- Merged the separate Script Library and a new Task Template Library into one "Library" page with a
  segmented switcher and a shared search box.
- 17 built-in templates across System Maintenance, Developer Tools, and Power & Utility (temp
  cleanup, restore points, DISM/SFC scan, Git fetch, Docker prune, project backup, idle shutdown,
  and more). Deploying one opens the task editor pre-filled; nothing is registered until you save.

### Localization fixes
- Found and fixed the root cause of the app showing OS-language text regardless of the in-app
  language picker: many dialogs used `x:Uid`, which resolves against the *Windows display language*
  instead of the selected app language. Removed all remaining `x:Uid` usages and routed everything
  through `LocalizationService`.
- `.NET` culture (`CultureInfo`) is now synced to the language picker, so dates, numbers, and
  framework-generated text follow the app language too, not just `.resw` lookups.
- Task History entries are now built from the event's own data fields instead of Windows'
  pre-rendered (OS-language) description, for every event type the app understands.
- The About page version number is read from the assembly at runtime, so it can no longer drift out of
  sync with the actual build, and all four locales now carry a translated version format string.

### Settings & UI polish
- Moved Export/Import Settings ("Data") into the Advanced panel.
- Categories & Tags now list vertically at full width instead of a cramped horizontal wrap.
- OLED Mode now follows the *effective* theme (including "System Default" resolving to a dark OS)
  instead of only the stored theme preference, which previously left it greyed out incorrectly.
- Replaced the sidebar's Running/Enabled/Disabled entries with a single status dropdown (now
  including "Snoozed") next to the search box in the task list toolbar.
- CSV history exports now write a UTF-8 BOM so non-ASCII task/user names survive the round trip.

### Onboarding
- Added two new walkthrough slides covering task chaining/snooze and the dashboard/library, and
  refreshed several step icons.

## [Full-app correctness audit]
Ran a systematic audit of every feature in the app after finding the trigger start-time/recurrence
bugs. Found and fixed 26 issues, from silent data loss to dead code:

**Data-loss / silently corrupted existing data:**
1. Script Editor "Save" wiped all saved script templates on every save.
2. Editing an existing task silently cleared `OnlyIfAC` / `OnlyIfNetwork` / `WakeToRun`.
3. Folder rename/move could silently drop a task if copying it failed.
4. "Restart on failure" could be silently dropped on save if the interval failed to parse.

**Features that didn't do what they claimed:**
5. Task expiration date/time was completely unwired.
6. "Stop task if runs longer than" was completely unwired.
7. Idle-trigger duration, Event-trigger fields, and idle Conditions settings were completely unwired.
8. History date filter (Today/Yesterday/This Week/All Time) was a no-op.
9. Dashboard "Run History" chart over-counted failures.
10. Dashboard chart/recent-activity/failed-list silently capped at the 20 most-recently-run tasks.
11. Import Settings didn't actually re-localize the running app.
12. Tray icon was never removed on Exit, leaving a ghost icon.
13. "Task Started"/"Task Failed" toast notifications didn't route back into the app on click.
14. Quick Actions status could be clobbered mid-run by a stale reset timer from a previous run.
15. `sfc`/`DISM` Quick Actions had a stdout pipe-buffer deadlock risk.
16. Update-apply failures were silently swallowed with zero user-facing feedback.
17. Stats-panel "Failed" count and the "Failed" filter disagreed on what counted as a failure.
18. `WhatsNewDialog` could throw if GitHub returned `null` for a release's fields.

**Lower severity (leaks, dead code, minor UX):**
19. `EventLogReader` was never disposed: a native handle leak.
20. `Error_Log.txt`/`Crash_Log.txt` had no size cap.
21. Batch Stop didn't clear the spinning-ring state the way single-task Stop does.
22. History detail dialog omitted `ExitCode`.
23. Ctrl+N could throw if pressed while another dialog was already open.
24. Dashboard language-switch edge case could zero out the dashboard for languages missing from a hardcoded string list (e.g. ja-JP); replaced with a language-independent flag.
25. Removed ~150 lines of dead COM interop code (`NlmInterop.cs`).
26. `SettingsService` load/save failures are now logged instead of silently swallowed.
