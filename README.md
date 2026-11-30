# Claude Usage Widget

See your Claude plan usage at a glance, right on the Windows taskbar, without opening Claude.

![Usage card open above the taskbar pill](docs/overview.png)

## What it shows

**The pill** sits in the taskbar next to the tray icons. It shows how much of your current five-hour session you have used and when it resets.

![Taskbar pill](docs/pill.png)

- The ring is clay orange and turns amber from 80%.
- Hover for a quick summary of the session and weekly figures.

**The card** opens when you click the pill. It shows:

- Current session: percentage used, a progress bar and when it resets.
- Weekly limit across all models: percentage used and the reset day and time.
- When the figures were last updated, a Refresh button and a link to your usage settings on claude.ai.

Close it with Esc, by clicking anywhere else, or by clicking the pill again.

**The tray icon** shows the same ring. Right-click it for the figures, Refresh now, Start at login and Exit.

## How it gets your usage

Everything happens on your computer, through Claude Code.

1. Every two minutes the widget runs Claude Code's built-in `/usage` command, the same one you can type in a Claude Code session.
2. `/usage` is a local command: it does not send a prompt and uses no tokens.
3. The widget reads the session and weekly figures from the result and shows them. Between checks, the reset countdown keeps ticking on its own.

The widget never asks for your password and stores no tokens, cookies or keys. Claude Code handles sign-in, as it already does. Your usage figures are not sent anywhere.

Usage on claude.ai, the desktop app and Claude Code all counts toward the same limits, so the numbers cover all of them.

If the widget can't read your usage, it says so instead of showing an old or guessed number:

| Message | What to do |
| --- | --- |
| Install Claude Code | Install Claude Code so the `claude` command is available. |
| Sign in to Claude Code | Open Claude Code and sign in with your Claude account. |
| Can't read usage | Claude Code's output changed or the check timed out; try Refresh. |

## Requirements

- Windows 11. On Windows 10 only the tray icon is shown.
- Claude Code installed and signed in with a Pro, Max or Team plan.

## Status

Early preview. Windows only for now; macOS and Linux are planned.
