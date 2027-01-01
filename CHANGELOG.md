# Changelog

What changed in each version of Tokenrail, newest first. The reasons behind the bigger choices are in [DECISIONS.md](DECISIONS.md).

## [2.1.0] - 2027-01-01

Light, dark, or whichever Windows is in: the sidebar was always dark until now.

- New: Settings > Sidebar > Appearance, with Auto, Light and Dark. It covers the pill, the cards, the settings, the menu and the About window.
- New: a light look with its own colours for the rings, the bars, and amber and red, chosen to stay readable on white.
- Changed: the default is Auto, which follows Windows while it runs. If your Windows is light, the sidebar turns light with this version; pick Dark to keep it as it was.
- You see a look as soon as you pick it. Closing without saving puts the old one back.
- Fixed: the README's directions to Anthropic's Admin keys page were out of date. It links straight to both providers' pages now.

## [2.0.1] - 2026-12-26

Two fixes to the sidebar: it stays at its edge when the displays wake, and a card goes away when you do.

- Fixed: after the displays woke from sleep, the sidebar could sit in the middle of the main screen for a minute or so. Displays wake one at a time, so it docked to the first one, and it only noticed a changed display, not a window in the wrong place. It now checks where it really is every second and goes back.
- Changed: clicking a ring opens its card without pinning it, so the card tucks away once the mouse leaves. Only the pin on the card keeps it open. Clicking the ring of a pinned card still unpins it.
- Fixed: a card could stay open if the sidebar moved out from under the mouse.
- New for development: `--check <file>` plays a wake in the wrong order, and clicks on rings and pins, on the real window without showing anything.

## [2.0.0] - 2026-12-17

Claude Usage Meter became Tokenrail. This entry and the one below were written afterwards.

- New: a sidebar at the edge of the screen, with a ring for each service and a card that grows out of it.
- New: the ChatGPT plan's Codex limits, and Anthropic and OpenAI API spend against a budget you set.
- New: settings inside the sidebar, API keys in Windows Credential Manager, and alerts for every ring.
- Gone: the taskbar strip, the tray popup and the separate Settings window. The tray icon stays.

## [1.0.0] - 2026-11-17

The first public version, as Claude Usage Meter.

- Claude plan limits in the tray and on the taskbar, read through Claude Code's own `/usage`.
- Alerts at 80% and 95%, and Start with Windows.
