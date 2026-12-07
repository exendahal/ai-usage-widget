# Claude Usage Widget

See your Claude plan usage at a glance, on your taskbar or menu bar, without opening Claude. Runs on Windows, macOS and Linux.

![Usage card with session and weekly limits](docs/overview.png)

## What it shows

**The pill** (Windows 11) sits in the taskbar next to the tray icons. It shows how much of your current five-hour session you have used and when it resets.

![Taskbar pill](docs/pill.png)

- The ring is clay orange and turns amber from 80%.
- Hover for a quick summary of the session and weekly figures.
- Right-click it for Refresh now and Quit.

**The card** opens when you click the pill, the tray icon on Windows or the menu bar icon on macOS. It shows:

- Current session: percentage used, a progress bar and when it resets.
- Weekly limit across all models: percentage used and the reset day and time.
- When the figures were last updated, a Refresh button and a link to your usage settings on claude.ai.

Close it with Esc, by clicking anywhere else, or by clicking the pill again. To quit the widget completely, choose Quit from the card's ··· menu.

**The tray, menu bar or panel icon** shows the same ring with the session percentage inside. On macOS it is black and white so it fits the menu bar; click it for the card, and use the card's ··· menu to quit. On Windows and Linux its menu lists the session and weekly figures, with Refresh now, Open usage settings and Quit (plus Start at login on Windows).

**When something needs your attention**, such as Claude Code not being signed in, the ring changes to an amber warning triangle. The card and the menu say what is wrong and what to do, with a button to copy the command and a Check now button.

## Platforms

| Platform | What you get |
| --- | --- |
| Windows 11 | Taskbar pill, usage card, tray icon and Start at login |
| Windows 10 | Tray icon and usage card |
| macOS | Menu bar icon and usage card |
| Linux | Panel status icon with the figures in its menu |

On Linux the icon needs a panel that shows status icons. KDE Plasma and most desktops do; on GNOME, turn on the AppIndicator extension (Ubuntu has it on by default).

macOS and Linux builds are new and not yet tested on real machines. Please open an issue if something doesn't look right.

## How it gets your usage

Everything happens on your computer, through Claude Code.

1. Every two minutes the widget runs Claude Code's built-in `/usage` command, the same one you can type in a Claude Code session.
2. `/usage` is a local command: it does not send a prompt and uses no tokens.
3. The widget reads the session and weekly figures from the result and shows them. Between checks, the reset countdown keeps ticking on its own.

The widget never asks for your password and stores no tokens, cookies or keys. Claude Code handles sign-in, as it already does. Your usage figures are not sent anywhere.

Twice a day it also asks GitHub whether a newer release is out. That request carries nothing about you or your usage. When there is one, a dot appears on the pill, and the card and menu offer to update. Update downloads the release's file for your computer, checks it against the SHA-256 checksum GitHub publishes for it, replaces the program and restarts it. Nothing installs without that click. If the update can't be installed in place, it opens the release page instead.

Usage on claude.ai, the desktop app and Claude Code all counts toward the same limits, so the numbers cover all of them.

If the widget can't read your usage, it says so instead of showing an old or guessed number:

| Message | What to do |
| --- | --- |
| Install Claude Code | Install Claude Code so the `claude` command is available. |
| Not signed in | In a terminal, run `claude`, then type `/login` and sign in with your Claude account. Press Check now when done. |
| Can't read usage | Claude Code's output changed or the check timed out; try Refresh. |

## Requirements

- Windows 10 or 11, macOS, or Linux (x64; Windows and macOS also on Arm).
- Claude Code installed and signed in with a Pro, Max or Team plan.

## Install

Download the file for your computer from the [Releases](https://github.com/exendahal/claude-usage-widget/releases) page:

| Computer | File |
| --- | --- |
| Windows, most PCs | `ClaudeUsageWidget-windows-x64-<version>.zip` |
| Windows on Arm | `ClaudeUsageWidget-windows-arm64-<version>.zip` |
| Mac with Apple silicon (M1 and later) | `ClaudeUsageWidget-macos-arm64-<version>.tar.gz` |
| Mac with Intel | `ClaudeUsageWidget-macos-x64-<version>.tar.gz` |
| Linux | `ClaudeUsageWidget-linux-x64-<version>.tar.gz` |

Each one holds a `ClaudeUsageWidget` folder with a single program inside: `ClaudeUsageWidget.exe` on Windows, `ClaudeUsageWidget` on macOS and Linux. Nothing else needs installing: .NET is built in.

The builds are not signed yet, so each system asks you to confirm the first time you run it.

### Windows

1. Extract the zip and move the `ClaudeUsageWidget` folder to a place you will keep, such as `%LOCALAPPDATA%`.
2. Double-click `ClaudeUsageWidget.exe`.
3. If Windows says "Windows protected your PC", choose **More info**, then **Run anyway**.
4. To start it with Windows, right-click the tray icon and choose **Start at login**. Move the folder first if you want it somewhere else; Start at login remembers where the program is.

To remove it, turn off Start at login, choose Quit and delete the folder.

### macOS

1. Double-click the `.tar.gz` to extract it, and move the `ClaudeUsageWidget` folder to your home folder.
2. In Terminal, clear the "downloaded from the internet" flag, which would make macOS refuse to open it, and start it:

   ```sh
   cd ~/ClaudeUsageWidget
   xattr -d com.apple.quarantine ClaudeUsageWidget
   nohup ./ClaudeUsageWidget >/dev/null 2>&1 &
   ```

   `nohup` keeps it running after you close Terminal. Instead of `xattr`, you can try to open it once and then choose **Open Anyway** in System Settings › Privacy & Security.
3. The ring appears in the menu bar. Click it for the card; use the card's ··· menu to quit.

Starting at login is not built in yet on macOS. To remove it, quit and delete the folder.

### Linux

1. Extract it into `~/.local/share`:

   ```sh
   tar -xzf ClaudeUsageWidget-linux-x64-*.tar.gz -C ~/.local/share
   nohup ~/.local/share/ClaudeUsageWidget/ClaudeUsageWidget >/dev/null 2>&1 &
   ```

2. The ring appears in the panel. If it doesn't, your desktop needs status icon support; on GNOME, turn on the AppIndicator extension.

To start it at login, save this as `~/.config/autostart/claude-usage-widget.desktop`, with your user name in `Exec`:

```ini
[Desktop Entry]
Type=Application
Name=Claude Usage Widget
Exec=/home/YOU/.local/share/ClaudeUsageWidget/ClaudeUsageWidget
X-GNOME-Autostart-enabled=true
```

To remove it, choose Quit from its menu, then delete the folder and the `.desktop` file.

### Build it yourself

With the .NET 10 SDK installed, run `dotnet run --project spikes/Hosts` from the repository. A program you build on your own computer is not marked as downloaded, so macOS runs it without the steps above.

## Status

Early preview. Windows has the full experience. macOS has the menu bar icon and card; Linux has the panel icon and menu. A signed macOS app and Start at login on macOS and Linux are planned.
