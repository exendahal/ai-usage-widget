# AI Usage Widget

See your Claude and Codex usage at a glance, on your taskbar or menu bar, without opening either. Runs on Windows, macOS and Linux.

![Usage card with Claude and Codex session and weekly limits](docs/overview.png)

## What it shows

The widget shows the plan limits of **Claude** (through Claude Code) and **Codex** (through the Codex CLI): how much of the current five-hour session and of the week you have used, and when each resets. It shows each tool you have installed; you can also choose to show only one.

**The pill** (Windows 11) sits in the taskbar next to the tray icons, with one ring per tool showing how much of its current session you have used and when it resets.

![Taskbar pill with Claude and Codex](docs/pill.png)

- Claude's ring is clay orange and Codex's is indigo; either turns amber from 80%.
- Hover for a quick summary of the session and weekly figures.
- Right-click it for Refresh now and Quit.

**The notch widget** (MacBooks with a notch) leaves the notch untouched until you ask, and opens in two steps so
neither arrives by accident.

<img src="docs/macos-notch.png" width="560" alt="Notch panel showing Claude's session and weekly usage">

- Rest the pointer on the notch, and a slim gauge per tool hangs from its bottom edge, in the dead space under the
  camera housing.
- Move down onto that gauge, and the panel drops with each tool's session and weekly figures and when they reset.
  Move away and it folds back up.
- Walking the pointer up to the menu bar passes through the gauge's strip without opening anything: only the notch
  itself brings the gauge out.
- It opens on its own for a couple of seconds only when something is worth seeing: a session passing 80%, or one
  that has just reset.
- The panel's ··· menu opens the full usage card, refreshes the figures, chooses which tools to show, and quits.
- **Show gauge under the notch**, in that menu, keeps the gauge hanging there at all times. Either way nothing but
  the open panel takes a click, so what it covers is never harder to reach.
- **Show in menu bar**, also there, turns the menu bar figure off when the notch is the only place you want it.
- It gets out of the way with the menu bar, so full-screen apps, games and presentations are left alone.

**The card** opens when you click the pill, the tray icon on Windows or the menu bar icon on macOS. For each tool it shows:

- Current session: percentage used, a progress bar and when it resets.
- Weekly limit: percentage used and the reset day and time.
- A link to that tool's usage page: claude.ai for Claude, chatgpt.com for Codex.

At the bottom it says when the figures were last updated, and the top has a Refresh button. Close it with Esc, by clicking anywhere else, or by clicking the pill again. To quit the widget completely, choose Quit from the card's ··· menu.

**The tray, menu bar or panel icon** shows the session percentage of whichever tool is closest to its limit: a ring with the figure inside it on Windows and Linux, and on macOS the figure itself over a thin bar, in black and white so it sits with the other menu bar items. A Mac gives a status item a square slot and shrinks the icon to fit, which left the figure inside the ring too small to read. Its menu lists each tool's session and weekly figures, with Open usage card, Refresh now, a link to each usage page, which tools to show and Quit — plus Start at login on Windows, and the notch choices on a Mac that has a notch.

<img src="docs/macos-menu-bar.png" width="441" alt="Session percentage in the macOS menu bar">

<img src="docs/macos-menu.png" width="322" alt="The menu bar icon's menu on macOS">

**When something needs your attention**, such as Codex not being signed in, that tool's ring changes to an amber warning triangle. The card and the menu say what is wrong and what to do, with a button to copy the command and a Check now button.

### Show Claude, Codex or both

Tick or untick **Show Claude** and **Show Codex** in the card's ··· menu, in the status icon's menu, or in the notch panel's ··· menu. At least one stays shown. A hidden tool is not checked at all, and the widget remembers your choice. A tool that is not installed is left out on its own.

## Platforms

| Platform | What you get |
| --- | --- |
| Windows 11 | Taskbar pill, usage card, tray icon and Start at login |
| Windows 10 | Tray icon and usage card |
| macOS | Notch widget, menu bar icon and usage card |
| Linux | Panel status icon with the figures in its menu |

On Linux the icon needs a panel that shows status icons. KDE Plasma and most desktops do; on GNOME, turn on the AppIndicator extension (Ubuntu has it on by default).

The notch widget needs a MacBook with a notch; other Macs get the menu bar icon and card. Linux builds are new and not yet tested on real machines. Please open an issue if something doesn't look right.

## How it gets your usage

The widget asks the tools you already have installed, on your computer. Every two minutes:

- **Claude:** it runs Claude Code's built-in `/usage` command, the same one you can type in a Claude Code session. `/usage` does not send a prompt and uses no tokens.
- **Codex:** it starts the Codex CLI's local app server (`codex app-server`) and asks it for your account's rate limits, the figures Codex shows under `/status`. This sends no prompt and uses none of your limits.

It reads the session and weekly figures from the answers and shows them. Between checks, the reset countdowns keep ticking on their own.

The widget never asks for your password and stores no tokens, cookies or keys. Claude Code and Codex handle sign-in, as they already do. Your usage figures are not sent anywhere.

Twice a day it also asks GitHub whether a newer release is out. That request carries nothing about you or your usage. When there is one, a dot appears on the pill, and the card and menu offer to update. Update downloads the release's file for your computer, checks it against the SHA-256 checksum GitHub publishes for it, replaces the program and restarts it. Nothing installs without that click. If the update can't be installed in place, it opens the release page instead.

Usage on claude.ai, the desktop app and Claude Code all counts toward the same Claude limits, and Codex in the terminal, your editor and the cloud toward the same Codex limits, so the numbers cover all of them.

If the widget can't read a tool's usage, it says so instead of showing an old or guessed number:

| Message | What to do |
| --- | --- |
| Claude Code not found | Install Claude Code so the `claude` command is available, or hide Claude. |
| Codex not found | Install the Codex CLI so the `codex` command is available, or hide Codex. |
| Not signed in (Claude) | In a terminal, run `claude`, then type `/login` and sign in with your Claude account. Press Check now when done. |
| Not signed in (Codex) | In a terminal, run `codex login` and sign in with your ChatGPT account. Press Check now when done. |
| Can't read usage | The tool's answer changed or the check timed out; try Refresh. |

## Requirements

- Windows 10 or 11, macOS, or Linux (x64; Windows and macOS also on Arm).
- At least one of:
  - Claude Code, signed in with a Claude Pro, Max or Team plan.
  - The Codex CLI, signed in with a ChatGPT plan that includes Codex. Signing in with an API key has no plan limits to show.

## Install

On macOS and Linux you can install it with Homebrew; see your system's section below. Otherwise, download the file for your computer from the [Releases](https://github.com/exendahal/ai-usage-widget/releases) page:

| Computer | File |
| --- | --- |
| Windows, most PCs | `AiUsageWidget-windows-x64-<version>.zip` |
| Windows on Arm | `AiUsageWidget-windows-arm64-<version>.zip` |
| Mac with Apple silicon (M1 and later) | `AiUsageWidget-macos-arm64-<version>.tar.gz` |
| Mac with Intel | `AiUsageWidget-macos-x64-<version>.tar.gz` |
| Linux | `AiUsageWidget-linux-x64-<version>.tar.gz` |

The macOS download holds `AiUsageWidget.app`; the others hold an `AiUsageWidget` folder with a single program inside, `AiUsageWidget.exe` on Windows and `AiUsageWidget` on Linux. Nothing else needs installing: .NET is built in.

The builds are not signed yet, so each system asks you to confirm the first time you run it.

### Windows

1. Extract the zip and move the `AiUsageWidget` folder to a place you will keep, such as `%LOCALAPPDATA%`.
2. Double-click `AiUsageWidget.exe`.
3. If Windows says "Windows protected your PC", choose **More info**, then **Run anyway**.
4. To start it with Windows, right-click the tray icon and choose **Start at login**. Move the folder first if you want it somewhere else; Start at login remembers where the program is.

To remove it, turn off Start at login, choose Quit and delete the folder.

### macOS

With [Homebrew](https://brew.sh):

```sh
brew install --cask exendahal/tap/ai-usage-widget
```

This puts `AiUsageWidget.app` in your Applications folder and clears the "downloaded from the internet" flag for you, so go straight to step 3 below. The app updates itself as usual; to remove it, quit it and run `brew uninstall --cask ai-usage-widget`.

Without Homebrew:

1. Double-click the `.tar.gz` to extract it, and drag `AiUsageWidget.app` to your Applications folder.
2. In Terminal, clear the "downloaded from the internet" flag, which would make macOS refuse to open it:

   ```sh
   xattr -dr com.apple.quarantine /Applications/AiUsageWidget.app
   ```

   Instead of `xattr`, you can try to open it once and then choose **Open Anyway** in System Settings › Privacy & Security.
3. Double-click the app. It has no Dock icon and no window: the figure appears in the menu bar, and on a MacBook
   with a notch you can rest the pointer on the notch for the figures. Click it for its menu, which has Open usage
   card and Quit.

Starting at login is not built in yet on macOS. To remove it, quit and delete the folder.

### Linux

With [Homebrew](https://brew.sh) on x64:

```sh
brew install exendahal/tap/ai-usage-widget
nohup ai-usage-widget >/dev/null 2>&1 &
```

Update it with `brew upgrade ai-usage-widget` rather than from the widget, so Homebrew keeps track of the version. To start it at login, use the `.desktop` file below with `Exec` set to the output of `echo $(brew --prefix)/bin/ai-usage-widget`. To remove it, choose Quit from its menu and run `brew uninstall ai-usage-widget`.

Without Homebrew:

1. Extract it into `~/.local/share`:

   ```sh
   tar -xzf AiUsageWidget-linux-x64-*.tar.gz -C ~/.local/share
   nohup ~/.local/share/AiUsageWidget/AiUsageWidget >/dev/null 2>&1 &
   ```

2. The ring appears in the panel. If it doesn't, your desktop needs status icon support; on GNOME, turn on the AppIndicator extension.

To start it at login, save this as `~/.config/autostart/ai-usage-widget.desktop`, with your user name in `Exec`:

```ini
[Desktop Entry]
Type=Application
Name=AI Usage Widget
Exec=/home/YOU/.local/share/AiUsageWidget/AiUsageWidget
X-GNOME-Autostart-enabled=true
```

To remove it, choose Quit from its menu, then delete the folder and the `.desktop` file.

### Build it yourself

With the .NET 10 SDK installed, run `dotnet run --project spikes/Hosts` from the repository. A program you build on your own computer is not marked as downloaded, so macOS runs it without the steps above.

## Status

Early preview. Windows has the taskbar pill, card, tray icon and Start at login. macOS has the notch widget, menu bar icon and card. Linux has the panel icon and menu. A signed macOS app and Start at login on macOS and Linux are planned.
