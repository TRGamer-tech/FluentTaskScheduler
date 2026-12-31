
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Assets/Logo-dark.png">
  <img src="Assets/Logo.png" alt="FluentTaskScheduler logo" width="560">
</picture>

FluentTaskScheduler is a Windows app for the tasks of the Windows Task Scheduler. It shows what is
scheduled and when each task ran last, and, while Windows records task history, how its runs went.
You can create, change, start, stop, snooze and move tasks without the Task Scheduler console that
comes with Windows. Built with WinUI 3 and .NET 10.

Every task in the app is an ordinary Windows task. It runs on its schedule whether or not the app is
open.

Website: [fts.schmidtbit.ch](https://fts.schmidtbit.ch)

> [!IMPORTANT]
> **AI Development Disclaimer**: This application was developed primarily with the assistance of Artificial Intelligence. Users should be aware that AI-generated code may contain unforeseen bugs, logic errors, or security vulnerabilities. Please test all tasks in a safe environment before deployment. The developer assumes no responsibility for any system instability or data loss resulting from the use of this software.

### Donate on Buy me a coffee
If you like what this project is for, I would really appreciate a (optional!) donation:
<br><a href="https://buymeacoffee.com/t.r.g"><img src="/Assets/yellow.png" alt="Buy Me a Coffee Donation Link" width="auto" height="75"></a>

## Screenshots

<p align="center">
  <img src="Assets/1-Overview.png" width="400" alt="Main Interface">
  <img src="Assets/2-Dashboard.png" width="400" alt="Dashboard">
</p>
<p align="center">
  <img src="Assets/3-QuickActions.png" width="400" alt="Quick Actions">
  <img src="Assets/4-ScriptLibrary.png" width="400" alt="Script Library">
</p>
<p align="center">
  <img src="Assets/5-ScriptEditor.png" width="400" alt="Script Editor">
  <img src="Assets/6-Settings.png" width="400" alt="Settings">
</p>
<p align="center">
  <img src="Assets/7-Add-And-Edit.png" width="400" alt="Add And Edit">
  <img src="Assets/8-Snooze-All.png" width="400" alt="Snooze All">
</p>

## Installation

The app runs on Windows 10 version 1809 (build 17763) or later, on x64 and ARM64. It brings its own
.NET runtime and Windows App SDK, so nothing else has to be installed.

### From the releases page
Each release on the [releases page](https://github.com/TRGamer-tech/FluentTaskScheduler/releases)
offers two downloads per architecture (x64 and ARM64). The other files there are the update feed
that the app's updater reads.
- **Setup MSI**: an installer. You choose whether it installs the app for you alone or for all
  users.
- **Portable ZIP**: unpack it anywhere and start `FluentTaskScheduler.exe`, which starts the app in
  the `current` folder next to it. Keep the whole folder.

Both look for a new release each time the app starts, download it and ask whether to restart to
install it. If that fails, for example because the computer is not online yet, they try again after a
minute, ten minutes and an hour. Settings, About has a button for the same check. If the app is
installed for all users, Windows asks for administrator rights before the update is installed.
Versions before 2.0 and the earlier builds of 2.0.0 cannot ask: installed for all users, they only
find updates while the app runs as administrator. Run the current Setup MSI once instead, and from
then on the app can ask.

### winget
```
winget install -e --id TRGamer-tech.FluentTaskScheduler
```
This installs the app for you alone. Version 2.0 and later can also be installed for all users: add
`--scope machine`.

### Scoop
```
scoop bucket add extras
scoop install extras/fluenttaskscheduler
```

### Chocolatey
[Package page](https://community.chocolatey.org/packages/fluenttaskscheduler)
```
choco install fluenttaskscheduler
```

winget and Chocolatey install the Setup MSI. Scoop installs the portable ZIP.

## What it does

### The task list
- All tasks of the Task Scheduler in one list, or the tasks of one folder from the folder tree. A
  row shows the task's state, path, next run, category and tags, and a switch that enables or
  disables the task.
- Search by name, path, category or tag. Clicking a task's category puts it in the search box.
- Show only running, enabled, disabled or snoozed tasks.
- Sort by name, status, next run or last run. Choosing the same order again reverses it.
- Run, stop, enable, disable, move to another folder and delete tasks, one at a time or several at
  once.
- Export a task to an XML file, in the format the Task Scheduler itself uses.
- Import such a file, also one from another computer or user. The app shows what the task runs and
  when. You choose its name, its folder, the account it runs as and whether it runs with highest
  privileges before the task is registered.
- Folders: create, rename and delete them.
- Hidden tasks are shown dimmed, unless a setting hides them.
- A task you start from the app or with `--run` runs at once: its conditions and its rule for an
  instance that is already running do not apply. A task that a completion action starts is started
  the way its trigger would start it, so both apply.
- While Windows records task history (see [Task history in Windows](#task-history-in-windows)), the
  list keeps itself up to date. Runs that start and end show on their rows, and tasks that other
  programs create, change or delete appear, change and disappear.

### Task details
Clicking a task opens its details:
- its triggers in words and the command lines of its actions, its next and last run, its author,
  category and tags;
- its history from the event log of the Task Scheduler for today, yesterday, the last seven days or
  all that Windows kept, up to the newest 500 events;
- how many runs there were, how many succeeded and failed, and the last result. These numbers also
  filter the list of events;
- for a selected event, what the log says about it (event ID, level, result, action, account and
  run), and what the computer did within five minutes of it: start, shutdown, sleep, wake, logon
  and logoff;
- the history as a CSV file or on the clipboard;
- buttons to run, stop, edit, snooze, export and delete the task.

### Creating and changing tasks
The editor opens for a new task, for a task of the list, and for a template or script of the library.
A new task goes into the folder that is shown (the root folder while all tasks are shown) and starts
out with a daily trigger at the next full hour.

- **Triggers**, any number of them:
  - one time;
  - daily, every n days;
  - weekly, every n weeks on chosen days;
  - monthly, on chosen days of the month (the last day included) or on chosen weekdays of chosen
    weeks, such as the first Monday, in chosen months;
  - at log on, at startup, or on idle;
  - on an event, by log, source and event ID, or by your own XML query;
  - on a session change: lock, unlock, local or remote connect and disconnect.

  Every trigger can repeat at an interval, for a while or indefinitely. It can expire, and it can be
  switched off. Triggers at a time of day can also wait a random delay.
- **Actions**, any number of them, in order: start a program or script with arguments and a working
  folder. The add menu also has two PowerShell actions to fill in: one sends an email, one shows a
  message box. For PowerShell scripts, the editor shows which arguments to use.
- **Conditions**: start only when the computer is idle (and stop when it no longer is), only on AC
  power (and stop on battery), only with a network or with one particular network. Wake the computer
  to run the task.
- **Settings**: run with highest privileges, hide the task, start a missed run as soon as possible,
  stop the task after a time limit, restart it after a failure, choose what happens when it is
  already running, set its priority, delete it 30 days after its last trigger has expired, and allow
  it to be ended by force.
- **Account**: run as you, as another user or as SYSTEM. A task set up here for a user runs while
  that user is signed in. A task for which Windows keeps a password asks for it again when it is
  saved. So does another user's task that runs without a stored password while that user is signed
  out.
- **Completion actions**: start other tasks when this one succeeds (exit code 0) or ends any other
  way. The app carries them out while it runs and Windows records task history. For a task you may
  not read without [administrator rights](#administrator-rights), such as one that runs as SYSTEM,
  it has to run as administrator. No task is started twice in one chain, and completion actions
  start a task at most 20 times in 10 minutes.
- **Category and tags**, for searching the list and narrowing the dashboard. Both fields suggest
  the categories and tags you used before and those listed in the settings. Tags are separated by
  commas, and a tag chosen from the suggestions comes with the comma for the next one. Category,
  tags and completion actions are kept in the task's description, so they travel with an exported
  task.

Saving writes only what changed. What the editor does not show stays as it was. Triggers and actions
of kinds the editor cannot change are listed and kept as they are.

### Dashboard
The dashboard sums up the last seven days, for all tasks or for one category or tag:
- the number of tasks, of enabled tasks and of running tasks;
- a health score: of the runs that succeeded or failed, the share that succeeded;
- the number of runs, and how many of them were in the last 24 hours;
- the average duration of a run, and the longest run with its task;
- at which hours of the day the runs began, and the busiest hour;
- the tasks that are running now, and the next five to run;
- a log of the newest 50 entries: runs, and starts that a snooze refused. It can be narrowed to
  succeeded, failed or snoozed.

A click on a task or a log entry leads to the task. While the dashboard is on screen and Windows
records task history, it adds runs as they happen. `F5` reads everything again.

### Snoozing
- Snooze all tasks for 30 minutes, an hour, three hours, until you sign out or restart Windows, or
  until a date and time you pick. This is in the toolbar of the task list and in the menu of the
  icon in the notification area.
- While all tasks are snoozed, the app starts none of them: not from the list, not from the command
  line and not as a completion action. Windows still starts tasks on their schedule, unless
  **Also suspend scheduled triggers** is chosen. Then the app disables every enabled task it is
  allowed to change (tasks Windows protects, and tasks it cannot see, stay enabled), and enables
  exactly those again when the snooze ends. The tasks of Windows itself, under `\Microsoft\`, are
  left alone unless you include them as well.
- Snooze a single task from its details, with the same choices. It is disabled until the snooze
  ends. A task that is disabled already is left as it is.
- A snoozed task that you enable or disable yourself in the app is no longer snoozed, and stays the
  way you set it when the snooze ends.
- A banner on the task list, a Snoozed badge and filter, the icon in the notification area and the
  dashboard show what is snoozed and which starts were refused.
- The app ends a snooze while it runs, also from the notification area. For tasks it disabled, Windows
  does so if the app is closed or was uninstalled: about a minute after the snooze ends, some ten
  minutes after the computer wakes up if it slept through that, or after the next sign-in if you are
  signed out or the computer is off by then. For that the app registers a hidden task in the folder
  `\FluentTaskScheduler Snooze` of the Task Scheduler, which it does not list, and which is deleted
  when the snooze is over. Should Windows refuse that task, the log says so, and the snooze ends at
  the next start of the app.

### Quick actions
Six maintenance commands, one click each: flush the DNS cache, clear the temp folder, restart
Explorer, renew the IP address, run the System File Checker, and run a DISM health check. The last
three need administrator rights. Clearing the temp folder and restarting Explorer ask first. While a
command runs, the page shows its newest line and can stop it. Afterwards it shows how the command
ended and, where that helps, its last lines.

### Library and script editor
- **Templates**: 17 ready-made tasks in three groups (system maintenance, developer tools, power and
  utility), such as a temp folder cleanup, a weekly restore point, a Git fetch of every repository
  in a folder and up to two levels below it, and a shutdown at night when the computer is idle. A template opens the task
  editor filled in, and nothing is registered until you save. Most templates say what to check
  first.
- **Scripts**: 13 built-in commands and the PowerShell scripts you saved. **Create Task from Script**
  opens the editor with a task that runs it. A saved script runs as a file with
  `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File`, so later changes to the
  script reach the tasks made from it.
- One search box covers templates and scripts.
- The **script editor** runs a PowerShell script with Windows PowerShell 5.1 and shows its output and
  errors as they arrive. It can stop the script, copy or clear the output, and save the script to
  the library with a name and a description. What you have not saved is back in the editor after the
  app was closed or restarted as administrator.

### Settings
- Theme: light, dark or that of Windows. The Mica backdrop where Windows supports it. A black
  background for OLED screens in the dark theme.
- Language: English, German, Japanese or Simplified Chinese. Without a choice, the app uses the
  Windows display language, or its own translation of the same language (German for Austrian
  German, Simplified Chinese for Traditional Chinese), and English otherwise. A new language applies
  at once.
- Smooth scrolling, on by default.
- Notifications, on by default: when you start a task, when a completion action starts a task or
  cannot start one, when a snooze refuses a start, when a snooze of all tasks begins, and when it
  runs out. Ending a snooze yourself shows no notification.
- Reminders before an enabled task runs: 1, 5 (the default), 10, 15 or 30 minutes ahead. Hidden tasks
  and the tasks of Windows itself are left out.
- Start with Windows, for your account.
- Close to tray, on by default: closing the window hides it in the notification area, and the app
  keeps running, power-efficiently while no window is open. Minimize to tray, off by default, does
  the same for minimizing. The icon shows how many tasks are running and whether all tasks are
  snoozed. Its menu brings windows back, snoozes and resumes all tasks, opens another window and
  ends the app.
- Completion actions, on by default: start the tasks they name when a task succeeds or fails.
- Show hidden tasks, on by default.
- Confirm before deleting, on by default.
- Logging, on by default, with errors in a file of their own unless Separate log files is switched
  off. Links open the log files.
- Execution history log, off by default: the app keeps every finished run in monthly files of its
  own and deletes all but the twelve newest of them. The history of Windows is limited in size and
  overwrites itself.
- Export and import of the settings as a JSON file.
- Data folder: where the app keeps its files, with a link that opens the folder.
- Delete app data: takes your settings, saved scripts, execution history and logs off the computer
  and ends the app. Uninstalling does not do that. See
  [Where the app keeps its files](#where-the-app-keeps-its-files).
- Lists of categories and tags for your tasks.
- About: the version, a check for updates, the release notes, the welcome tour, and links to the
  source code and to report a problem.

Starting the app a second time brings its window back instead of opening a second copy. The window
opens at the size it had last, and the task list on what you chose last: a folder, or all tasks. A
welcome tour comes up at the first start, and the release notes of a new version after an update.

### Keyboard shortcuts

On the task list:

| Shortcut   | Action                         |
| :--------- | :----------------------------- |
| `Ctrl + N` | Create a task                  |
| `Ctrl + E` | Edit the selected task         |
| `Ctrl + R` | Run the selected tasks         |
| `Delete`   | Delete the selected tasks      |
| `F5`       | Reload the task list           |
| `F1`       | Show the shortcut overview     |

`Ctrl + E`, `Ctrl + R` and `Delete` work while the list has the focus, so `Delete` in the search box
deletes text, not tasks. On the dashboard, `F5` reads everything again. In the script editor, `F5`
runs the script, `Shift + F5` stops it and `Ctrl + S` saves it to the library.

## Command line

`FluentTaskScheduler.exe` in the `current` folder of the app answers these commands without opening
a window, so scripts can use it. In an installation for you alone that is
`%LOCALAPPDATA%\FluentTaskScheduler\current\FluentTaskScheduler.exe`, in the portable ZIP
`current\FluentTaskScheduler.exe`. The `FluentTaskScheduler.exe` one folder up, which the Start menu
and the portable ZIP start, only launches the app: it mixes log lines of its own into the answer, and
its exit code is 0 even when the command failed.

A task is named by its path, as `--list` shows it, in quotes if there is a space in it. The commands
work whether or not the app is open.

```powershell
$fts = "$env:LOCALAPPDATA\FluentTaskScheduler\current\FluentTaskScheduler.exe"

# All tasks as JSON: name, path, state, last run and next run
& $fts --list

# Start, enable or disable a task
& $fts --run "\Backups\Nightly"
& $fts --enable "\Backups\Nightly"
& $fts --disable "\Backups\Nightly"

# A task's history as CSV, newest event first (history.csv in the current folder unless a file is named)
& $fts --export-history "\Backups\Nightly" --output "C:\logs\history.csv"

# The usage (also -h and /?)
& $fts --help
```

The exit code is 0 on success, 1 when the command failed and 2 when it was not understood. A run that
a snooze prevents counts as failed.

This program is a windowed program as well, and shells do not always wait for those: PowerShell
waits only when the output goes into a pipeline, and cmd only inside a batch file. Without waiting,
the answer appears after the next prompt or not at all, and `$LASTEXITCODE` still holds the code of
the command before. A variable or `>` alone is not enough either: `$tasks = & $fts --list` stays
empty, and so does the file of `& $fts --list > tasks.json`. In PowerShell, pass the output on:

```powershell
$tasks = & $fts --list | ConvertFrom-Json
& $fts --list | Set-Content tasks.json
& $fts --run "\Backups\Nightly" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "The task was not started." }
```

## Task history in Windows

Windows records what its tasks do only while the history log of the Task Scheduler is switched on,
and Windows comes with it switched off. Without it, the details and the dashboard show no new runs,
the task list shows what other programs change only once you refresh it or bring its window back to
the screen, and completion actions and the execution history log stand still. The details of a task
and the dashboard offer to switch it on, which needs administrator rights. From an elevated prompt:

```
wevtutil sl Microsoft-Windows-TaskScheduler/Operational /e:true
```

## When the app is closed

The tasks run on their schedule whether or not the app is open. Completion actions, reminders,
notifications and the execution history log need the app to run. By default, closing the window
leaves the app running in the notification area. Tasks that a snooze disabled are enabled on time
all the same.

## Administrator rights

The app starts without administrator rights. Windows then lists only the tasks you may read, and the
task list says so. A task that Windows lists but does not let you read shows an Unreadable badge.
Administrator rights are needed to change tasks of other users or of Windows, to save a task that
runs as SYSTEM or with highest privileges, to pick one particular network for a task's network
condition, to switch on the task history, and for three of the quick actions. The app says so when Windows refuses, and can restart itself as administrator.

## Where the app keeps its files

The app keeps its own files in `%LOCALAPPDATA%\TRGamer-tech\FluentTaskScheduler`: the settings
(`settings.json`), the logs, the scripts you saved in the library (`Scripts`; the built-in ones come
with the app), a script that was in the editor and not saved when the app was closed
(`unsaved-script-*.json`), the record of snoozes (`snooze.json`) and the execution history log
(`ExecutionHistory`). The Data section of the settings shows the path and opens the folder. The
environment variable `FLUENTTASKSCHEDULER_DATA` makes the app use another folder instead. The tasks
themselves live in the Task Scheduler, not in the app.

**Uninstalling leaves these files where they are**, and so does every update, so a later
installation finds your settings and scripts again. To take them off the computer as well, choose
**Delete App Data** in the Data section of the settings before you uninstall: it resumes snoozed
tasks, switches Start with Windows off, deletes the files and ends the app. A task that runs one of
your saved scripts fails once the script is gone. Deleting the folder by hand while the app is
closed does the same for the files; the portable ZIP has no uninstaller, so that is how a portable
copy is removed for good. If there is a folder `KeptBySetup` next to it, delete that one too: a
Setup that was interrupted left some of your files in it, and the next one would bring them back.
Tasks that are snoozed when the app is uninstalled are enabled by Windows when their snooze ends. If
one stays disabled, because Windows refused that to the app, enable it in the Task Scheduler of Windows.

Versions before 2.0 kept these files in `%LOCALAPPDATA%\FluentTaskScheduler`. For an installation
for you alone that is also the folder of the app itself, and uninstalling removed it with
everything in it. Version 2.0 moves the files to the new folder the first time it starts, whether
it opens a window or answers a command. The saved scripts are copied and stay in the old `Scripts`
folder as well: a task you created from a script before 2.0 runs the script from there. When you
change such a script in the editor, the app changes that copy too, and it deletes the copy with
the script. That old folder is still removed by an uninstall, so create such a task anew from the
library to make it independent of it. The Setup MSI uninstalls the version it replaces as well, but
keeps your files from that folder in `%LOCALAPPDATA%\TRGamer-tech\KeptBySetup` in the meantime and
puts them back. If it was interrupted in between, run it again before you start the app. The app
takes over only the files that its new folder does not have yet: settings you have saved there by
then stay in use, and the ones from before stay in the old folder.

2.0.0 was released more than once. The Setup MSI of the earlier builds, run over 1.9.0, could delete
your settings and scripts and leave out files that the app needs to start. If the app has not started
since, run the current Setup MSI once more: it puts the missing files back. It cannot bring back
settings and scripts that were deleted.

Logging is on by default and can be switched off in the settings. What the app does goes to
`App_Log.txt`. Its errors go to `Error_Log.txt` while the setting Separate log files is on (the
default), and to `App_Log.txt` when it is off. A crash is always written to `Crash_Log.txt`, also
with logging off. A log file that reaches 1 MB is continued in a new one, and only the two newest
files of each log are kept.

## Building from source

See [CONTRIBUTING](CONTRIBUTING.md).

## Technology

- [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) and [WinUI 3](https://learn.microsoft.com/windows/apps/winui/winui3/) (Windows App SDK)
- [TaskScheduler Managed Wrapper](https://github.com/dahall/TaskScheduler) for the Task Scheduler
- [Velopack](https://velopack.io/) for the installer and the updates
- [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) for the colored icons
  of the navigation pane, under the MIT License
- GitHub Actions builds the app for x64 and ARM64 (thanks, TalyNone), and runs the unit tests and UI
  tests that drive the built app.

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.
