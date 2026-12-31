# Contributing to FluentTaskScheduler

First off, thank you for considering contributing to FluentTaskScheduler! It is people like you that make this tool actually useful.

Before you submit a pull request or open an issue asking why the project will not compile, please review the following guidelines.

## What you need

- **The .NET 10 SDK.** That is all it takes to build the app and run the tests from the command line. `global.json` keeps the build on it when a newer SDK is installed as well, since the libraries treat warnings as errors and every SDK brings new ones.
- **Windows 10 1809 or later** to run the app and the tests that need it. The larger part of the tests runs on any system the SDK runs on, a Mac included.
- **Visual Studio 2026** with the "WinUI application development" workload, if you want a debugger and a XAML editor. Open `FluentTaskScheduler.sln`. Visual Studio 2022 cannot build for .NET 10.

## Where things are

| Folder | What lives there |
|--------|------------------|
| `src/FluentTaskScheduler.Core` | Everything that does not need a window: reading and writing tasks, history, snoozing, settings, the command line and the view models. No WinUI, so it builds and is tested anywhere. |
| `src/FluentTaskScheduler` | The app: window, pages, dialogs, controls, and what talks to Windows on behalf of the UI (notification area icon, notifications, file dialogs). |
| `src/FluentTaskScheduler.SetupHelper` | A small program inside the installer. When a newer version replaces an older one, it ends the running app and keeps the user's files safe while the older version uninstalls itself. It is built for .NET Framework 4.7.2, which every supported Windows has. |
| `tests/FluentTaskScheduler.Tests` | Tests of Core and of the installer's helper. Most are plain unit tests. Those that register tasks in the real Task Scheduler or read the event log are skipped where that is not possible. |
| `tests/FluentTaskScheduler.UITests` | Tests that start the built app and drive it through UI Automation. |
| `packaging/` | Manifests for winget, Scoop and Chocolatey, the script that writes a release into them, and the script that completes the installer. |
| `website/` | The website. It reads templates, shortcuts, commands and pictures from this repository when it is built. See its [README](website/README.md). |
| `Assets/` | Images for the README, the installer and the package managers, and in `Assets/Source` the drawings the app's icon is made from. The app's own assets are in `src/FluentTaskScheduler/Assets`. |

The app's icon exists in several files, and a new drawing has to reach all of them: `src/FluentTaskScheduler/Assets/AppIcon.ico` for the app, its window and the notification area, `Assets/AppIcon.png` for Chocolatey, `Assets/Logo.png` and `Assets/Logo-dark.png` for the README, and `Assets/MSI-Logo.bmp` and `Assets/MSI-Banner.bmp` for the installer. The notification area icon is drawn from the image that `AppIcon.ico` has of its size, so the file needs one for 16, 20, 24 and 32 pixels at least: the small icon at a display scaling of 100, 125, 150 and 200 %. The images of 16, 20 and 24 pixels are made from `Assets/Source/AppIcon-small.svg`, which leaves out the calendar's day cells that would only blur at that size; the larger images, and the icon in the other files, from `Assets/Source/AppIcon.svg`. The installer takes `MSI-Logo.bmp` at 493 by 58 pixels and `MSI-Banner.bmp` at 493 by 312, both as 24-bit bitmaps.

## Building and testing

```powershell
# The tests of Core. On Windows, run them from an elevated terminal to include the ones
# that register tasks for other accounts; everything they create is in folders named FtsTests_*.
dotnet test tests/FluentTaskScheduler.Tests

# The app, the way a release builds it: compiled for the processor, so it starts faster than
# what "dotnet build" makes.
dotnet publish src/FluentTaskScheduler -c Release -p:Platform=x64 -o publish

# The UI tests, against that build. They need an elevated terminal and take over mouse and
# keyboard while they run. Whatever they create in Task Scheduler is in a folder, or under
# a name, that begins with FtsUiTests_, with the one exception described below.
$env:FTS_APP_EXE = "$PWD\publish\FluentTaskScheduler.exe"
dotnet test tests/FluentTaskScheduler.UITests
```

Every push to `main` and every pull request runs all of this on Windows (`.github/workflows/build.yml`): the tests of Core on x64, the app and its UI tests on x64 and ARM64. The UI tests leave screenshots of what they saw as an artifact of the run, which is the quickest way to find out why one of them failed.

GitHub hosts no Windows 10. The nearest thing is Windows Server 2022, which is built on it: the older taskbar and menus, no Mica, and Segoe MDL2 Assets where Windows 11 has Segoe Fluent Icons. To see the app there, start the workflow by hand ("Run workflow") with `x64-runner` set to `windows-2022`: the x64 UI tests then run on that machine, and their screenshots show what a user of Windows 10 gets.

The screenshots in the README are taken by the UI tests as well, but only on request: when `FTS_README_SCREENSHOTS` is `1`, as it is for the x64 build of the workflow. They need a display at a scale of 100 % with room for a window of 1280 by 800 pixels. For these the tests fill a task folder `\Housekeeping` with tasks that look like a user's own, which is the exception to the rule about names, and remove the folder again afterwards. On a machine that already has a task folder of that name they take no pictures. The pictures are in the folder `readme` of the artifact `ui-artifacts-win-x64`, under the names they have in `Assets/`: look them over, then copy them there.

Two more kinds of UI test are worth knowing before you change a page:

- **Accessibility.** `PageAccessibilityTests` and `DialogAccessibilityTests` scan every page and dialog with [Axe.Windows](https://github.com/microsoft/axe-windows), the engine of Accessibility Insights for Windows, and `KeyboardTests` walk each page with the Tab key. A failing scan names the rule, the element and where it is, and leaves an `.a11ytest` file in the artifacts that Accessibility Insights opens. Fix what the app gets wrong (a control without a name, two neighbours with the same one). Only a finding inside one of WinUI's own controls goes on the list in `AcceptedViolations.cs`, for that rule in that control, with the reason.
- **Display scaling.** `DisplayScalingTests` change the scaling of the main display while the app runs and put it back afterwards. They move every window on the desktop, so they only run when `FTS_UI_CHANGE_DISPLAY_SCALING` is `1`, as it is for the x64 build of the workflow.

## How to contribute

1. **Fork the repository** to your own GitHub account.
2. **Clone the project** to your local machine.
3. **Create a new branch** for your feature or bug fix (`git checkout -b feature/my-brilliant-idea`).
4. **Write your code** and make sure it actually compiles.
5. **Test your changes.** If you add a feature that runs tasks as SYSTEM, please make sure it does not destroy your own OS first.
6. **Commit your changes** with messages that say what changes for the user and why. "Fixed stuff" is not a descriptive message.
7. **Push to your fork** and submit a Pull Request against the `main` branch.

## How the code is put together

- **Logic goes into Core, with a test.** A page or dialog binds to a view model and does little else. If you find yourself writing an `if` in a code-behind file, it probably belongs in the view model.
- **Nothing is looked up, everything is handed in.** Classes get what they need through their constructor. `App.xaml.cs` is the one place that decides which services exist.
- **Every text the user sees is in `src/FluentTaskScheduler/Strings/<language>/Resources.resw`, in all four languages.** Code reads it with `Loc.Get("Some.Key")`, XAML with `{x:Bind l:Loc.Get('Some.Key')}`. The dots in a key are a path: next to `Some.Key` there can be no `Some.Key.More`, or the app stops building on Windows. The tests check the four files against each other, so run them after adding texts.
- **A switch, check box or list in a list row is bound both ways to its row**, never handled through an event that looks up "the current row". Lists reuse their rows, and an event raised while a row changes hands ends up changing the wrong item.
- **Formatting and naming** are described in `.editorconfig`; your editor applies most of it by itself.

## Bug Reports and Feature Requests

Please use the provided GitHub Issue templates. Fill them out completely. We cannot fix a bug if your entire report is "it crashed".

## Publishing a release

This project uses [Velopack](https://velopack.io/) for installers and auto-updates. `.github/workflows/release.yml` does everything up to a **draft** GitHub Release, which you review and publish.

**To release:**

1. Set `<Version>` in `src/FluentTaskScheduler/FluentTaskScheduler.csproj`. The workflow builds with the version of the tag whatever that file says, but a build on your own machine calls itself what is written there.
2. Write the release notes as `.github/release-notes/V2.X.X.md`, named exactly like the tag. A first line like `# V2.X.X - The "..." Update` becomes the title of the release. Without that file the draft gets GitHub's list of the merged pull requests instead, and the tag as its title.
3. Push the tag `V2.X.X`. Or start the workflow by hand ("Run workflow") on the branch you release from, type the version and tick **draft**: publishing that draft creates the tag on the commit the workflow ran on. (That new tag starts the workflow once more; it sees that the release is published and does nothing.)

The workflow builds both architectures with that version and packs them. Before it makes the draft, it checks on fresh machines that:

- **the installer works the way winget and Chocolatey run it.** The x64 MSI installs silently, the installed app answers `--list`, and uninstalling removes the app. The user's files in `%LOCALAPPDATA%\TRGamer-tech\FluentTaskScheduler` stay. Files that an interrupted installer had put aside for the user come back. An app that started with Windows no longer does after the uninstall, and does again after a reinstallation: that is how a newer installer replaces this one, and it shows that the app does its part when the installer starts it for a moment.
- **the installer can take the place of an older version.** That is what `winget upgrade`, Chocolatey and everyone with a downloaded MSI do. 1.9.0 and the latest release are installed for all users and for one user, on x64 and ARM64, and are left running while the new MSI is installed over them. Afterwards every file of the app has to be there, the app has to open its window, and the user's settings and scripts have to be in place.
- **an installed 1.9.0 gets to the new version.** Both update feeds name exactly the package that is attached, with its size and hashes. Then 1.9.0 is installed, once for one user and once for all users, with settings and a script where it keeps them, and the new package is applied the way its updater does it. The new app has to have the new version and answer `--list`, Windows has to list that version as installed, the files have to be in the new place and nothing of the installer with them, the script has to be in the old place as well (tasks created with 1.9.0 run it from there), and uninstalling has to leave the files in the new place. For all users the package is applied once more from the user's profile, where the app downloads it to if it may not change its own folder, as it does since 2.0. Every file of the app has to have the access rights afterwards that the installer gives it, so that only administrators can change it. And once the updated app runs, it has to delete the package it was updated with.

Only if all of that works does it create the draft and attach the files.

The notes of the draft end with a table, "Artifacts and Hashes", of the SHA-256 of the four downloads. The workflow writes it from the very files it attaches, so leave it out of your notes file.

> **Never edit that table by hand, and never replace a file of a release by hand.** That is how the V1.9.0 notes came to advertise hashes that matched none of the downloads. Change what has to change in the repository and run the workflow again for the same version: as long as the release is a draft, it replaces every file and rewrites the notes and the table. The title comes from the first line of the notes file; a draft whose notes file has no such line keeps the title it has. A published release it refuses to touch. Its files are what people have downloaded and what the package managers have hashed, so a fix for it is a new version.

The draft contains, and has to keep, exactly these files:

| File | What it is for |
|------|----------------|
| `Setup-x64.msi`, `Setup-arm64.msi` | The installers. The user chooses between "per user" and "machine-wide" when installing. |
| `Portable-x64.zip`, `Portable-arm64.zip` | The app without an installer. |
| `releases.win-x64.json`, `releases.win-arm64.json` | Tell an installed app that there is an update. |
| `FluentTaskScheduler-2.X.X-win-x64-full.nupkg`, `...-win-arm64-full.nupkg` | What an installed app downloads to update itself. |

Without the last two kinds, auto-update silently does nothing. The names matter too: the package managers and the README link to the installers and zips by name, and the updater looks for the other files under the names Velopack gave them.

**One thing is left to try by hand after publishing.** An installed app only finds releases that are published and not marked as a pre-release, so no check before that can make an older version download anything. Install the version before this one, let it find the update, and see it arrive: once installed for you alone and once for all users, where Windows has to ask for administrator rights. (Versions before 2.0 and the earlier builds of 2.0.0 cannot ask. Installed for all users, they only find the update when you start them as administrator.) For the same reason, publish as a normal release: the updater passes over a pre-release.

What else the checks leave open: the app's own way of updating is only tried with the x64 files. Of the ARM64 files the checks compare the feed with its package.

To try the packaging out without releasing anything, start the workflow by hand and leave **draft** unticked. It runs the same checks and keeps the files as artifacts of the run.

Three things the workflow settles that are easy to get wrong by hand:

- It completes the installer after packing it, with `packaging/Complete-Setup.ps1`. The MSI as Velopack's command line tool leaves it loses files of the app and of the user when it replaces an older version. The script says how that comes about, and what it changes.
- It pins the version of Velopack's command line tool (`VPK_VERSION` in the workflow). Change it together with the `Velopack` package the app references.
- It builds both architectures on an x64 machine. The tools Velopack uses to build the MSI are x64 programs and do not start on ARM64.

---

## Publishing to package managers

The manifests for winget, Scoop and Chocolatey live in the `packaging/` folder. Each names the version, links to the release and carries the SHA-256 of what it downloads. winget also wants the product code of each installer, and every build of an MSI gets a new one.

**None of that is typed in by hand.** `packaging/Update-Manifests.ps1` puts all of it into the manifests and leaves the rest of every file as it is. The release workflow runs it on the files it has built, makes no draft if that fails, and keeps the result as the artifact `package-manifests`. So, after publishing a release:

1. Download `package-manifests` from the workflow run that last wrote the draft you published. Every run builds anew, and with that the hashes and product codes change.
2. Put its content over `packaging/`, commit it, and follow the steps below.

The script also runs by hand, on the files of the published release. It needs Windows, because that is where the product codes can be read:

```powershell
gh release download V2.X.X --dir downloads --pattern "Setup-*.msi" --pattern "Portable-*.zip"
.\packaging\Update-Manifests.ps1 -Version 2.X.X -Downloads downloads
```

---

### winget (Windows Package Manager)

**Manifests location:** `packaging/winget/`

The three files follow the [winget multi-file manifest schema 1.12](https://github.com/microsoft/winget-pkgs):

| File | Purpose |
|------|---------|
| `TRGamer-tech.FluentTaskScheduler.yaml` | Version manifest |
| `TRGamer-tech.FluentTaskScheduler.locale.en-US.yaml` | Localised metadata |
| `TRGamer-tech.FluentTaskScheduler.installer.yaml` | Installer URLs, hashes and product codes |

Two things in the installer manifest look superfluous and are not:

- **Each MSI is in it twice, once per scope.** Told nothing, the MSI installs for the current user, and an app that is installed for all users would get a second copy next to it. winget upgrades with the entry of the scope it finds. (The Chocolatey script looks for itself whom the app is installed for.)
- **`AppsAndFeaturesEntries` names the entry under which Windows lists the app.** winget recognizes an installed app by it. The product codes alone do not help, because the entry they belong to is hidden: up to 1.9.0 the manifest had nothing else, and `winget upgrade` did not find an app that had been installed with the Setup.

**Submission steps:**

1. Validate locally. An older winget warns about the schema header, which does no harm.

   ```powershell
   winget validate packaging\winget\
   ```

2. Submit the three files with Microsoft's tool. It asks you to sign in to GitHub, puts them into `manifests/t/TRGamer-tech/FluentTaskScheduler/<version>/` of your fork of [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) and opens the pull request:

   ```powershell
   winget install -e --id Microsoft.WingetCreate
   wingetcreate submit --prtitle "New version: TRGamer-tech.FluentTaskScheduler version 2.X.X" "$PWD\packaging\winget"
   ```

   If it cannot synchronize your fork because of a merge conflict, the fork's `master` branch has commits of its own from an earlier submission. Check that no pull request of yours is open there, then choose **Sync fork** and **Discard commits** on the page of your fork and submit again.

3. Automated validation runs on the pull request. Once it passes, a maintainer merges it.

---

### Scoop

**Manifest location:** `packaging/scoop/fluenttaskscheduler.json`

Scoop uses the **portable zips** (no installer required).

**Submission steps:**

1. Test locally:

   ```powershell
   scoop install packaging\scoop\fluenttaskscheduler.json
   ```

2. The published manifest lives in [ScoopInstaller/Extras](https://github.com/ScoopInstaller/Extras) as `bucket/fluenttaskscheduler.json`. Its `checkver` and `autoupdate` sections let the bucket pick up a new release by itself, with new URLs and hashes. Anything else that changes in the manifest here needs a pull request to that bucket.

3. Only if a published release was replaced under the same version number: the bucket goes by the number, so it keeps the hashes of the old files, and every installation fails. Open a bug report there with the title `fluenttaskscheduler@2.X.X: hash check failed`. A bot then compares the hashes and corrects them. For 2.0.0 that took a few minutes.

> **`bin` names the app in `current`, not the `FluentTaskScheduler.exe` at the top of the zip.** That one is Velopack's launcher. Through it, the answer to a command such as `FluentTaskScheduler --list` comes mixed with the launcher's own log lines, and the exit code is 0 even when the command failed. The shortcut keeps pointing at the launcher, which is the right thing to start the window with.

---

### Chocolatey

**Package location:** `packaging/chocolatey/`

| File | Purpose |
|------|---------|
| `fluenttaskscheduler.nuspec` | Package metadata |
| `tools/chocolateyInstall.ps1` | Silent install script |

The install script picks the x64 or the ARM64 installer itself, so it carries the hashes of both.

`iconUrl` has to lead to a CDN. The reviewers turn down `raw.githubusercontent.com`, which is why 2.0.0 was never approved.

**Submission steps:**

1. Build the package and test it locally. Leave out the test on a computer where you use the app yourself: the package upgrades the installation it finds there, and the cleanup then uninstalls it.

   ```powershell
   cd packaging\chocolatey
   choco pack                           # creates fluenttaskscheduler.<version>.nupkg
   choco install fluenttaskscheduler --source . -y   # local install test
   choco uninstall fluenttaskscheduler -y            # cleanup
   ```

2. Submit to the [Chocolatey Community Repository](https://community.chocolatey.org/packages/upload). The API key is on [your account page](https://push.chocolatey.org/account):

   ```powershell
   choco push fluenttaskscheduler.<version>.nupkg --source https://push.chocolatey.org/ --api-key <YOUR_API_KEY>
   ```

   The package enters a moderation queue. Automated virus scanning and a human review must pass before it goes live (usually 1 to 3 business days).
