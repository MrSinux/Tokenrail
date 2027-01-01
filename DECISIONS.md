# Decisions

The main choices behind Tokenrail, what they cost, and the ones made when it was published.
Each entry is short on purpose: the context, the decision, and the consequence.
Tokenrail 2.0 grew out of Claude Usage Meter 1.0; entries that date from 1.0 are marked.

## Reading plan limits

### 1. Plan limits only through the official CLIs, never tokens (1.0, widened in 2.0)
**Context.** Plan limits live behind the user's sign-in. Some community widgets read the OAuth token from
`~/.claude/.credentials.json` (or Codex's `auth.json`) and call private usage endpoints directly.
**Decision.** For the Claude plan, Tokenrail runs exactly one command,
`claude -p /usage --output-format text --no-session-persistence`, and parses its text. For the ChatGPT plan it asks
the Codex CLI's own `app-server` for `account/rateLimits/read`. It never reads credential files or tokens, never uses
OAuth, cookies or claude.ai, and never sends a message to a model.
**Consequence.** Tokenrail stays inside what the two CLIs themselves do and needs no plan secrets of its own.
Anthropic's Consumer Terms don't allow subscription tokens to be used by other tools, and a model call would spend the
very usage being measured. The price is a dependency on each CLI being installed and signed in, and on the shape of
what it prints.

### 2. Verify that a read costs nothing before polling it (1.0)
**Context.** Something that polls every few minutes must not use up the plan it measures.
**Decision.** Before any polling code was written, `/usage` was run by hand with JSON output and checked: 0 turns,
0 input and output tokens, $0. The Codex exchange was probed the same way: an answer in about 2 seconds and no model
turn.
**Consequence.** Polling is free. If a future CLI ever made either read start a model turn, that would be a reason to
stop polling, not to work around it.

### 3. A generic parser instead of a fixed list of limits (1.0)
**Context.** Limit names change: weekly limits are per model, and model names change.
**Decision.** Any line shaped `<label>: <n>% used · resets <when>` is a limit. Reset times are parsed from the forms
the CLI prints (month and day, 12 or 24 hour time, an IANA zone in brackets, or relative "in 2h 14m"). When a reset
time can't be parsed, the raw text is shown instead of a countdown. Codex windows are named by their length
(300 minutes is the 5-hour limit, 10,080 the weekly one), not by their slot.
**Consequence.** A renamed or new limit appears without an update. Lines in the CLI's "What's contributing to your
usage?" section (`83%  Start fresh...`) don't match, because they have no `label:` and no `used`; a test covers that.

### 4. Keep background polls out of running Claude Code sessions (1.0)
**Context.** A process started from inside a Claude Code session inherits that session's identity and IPC handles
through environment variables (session id, messaging socket, IDE port). An early manual test showed that a `/usage`
run with those inherited can coincide with the parent session being interrupted. A plain run also fires the user's
hooks and connects their MCP servers.
**Decision.** Both CLIs are started with a clean environment: every `CLAUDE*`, `ANTHROPIC_*`, `VSCODE_*`, `MCP_*`,
`ELECTRON_*`, `TERM_PROGRAM*` and `GIT_ASKPASS` variable is removed unless the user set it persistently in Windows.
Claude Code also gets `--safe-mode`, so hooks, MCP servers, plugins and `CLAUDE.md` stay off; if a CLI version
rejects the flag, it is dropped automatically.
**Consequence.** Polls ran next to two sessions that were mid-turn without disturbing either, and got faster
(about 7 s down to about 2 s). User configuration such as `CLAUDE_CONFIG_DIR` still reaches the CLI.

### 5. Don't set `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC` (1.0)
**Context.** The first version set it for the child process to keep polls quiet. With it, `/usage` doesn't fetch the
limits itself: it prints them only if a normal Claude Code run fetched them a few minutes earlier, and otherwise
prints the panel without the limit lines. The numbers appeared while the user was active in Claude Code and
disappeared when they weren't.
**Decision.** Set the narrower `DISABLE_TELEMETRY`, `DISABLE_ERROR_REPORTING` and `DISABLE_AUTOUPDATER` instead.
A read that still comes back without limits is classified as **Incomplete**: one quiet retry after 3 seconds, then
the last numbers stay, dimmed.
**Consequence.** Reliable numbers without telemetry or update traffic from the polls.

### 6. The ChatGPT ring shows Codex limits, and says so
**Context.** ChatGPT's chat message limits have no API and no CLI. The Codex CLI, which comes with a ChatGPT plan,
can report that plan's Codex 5-hour and weekly limits through its `app-server`, which OpenAI marks experimental.
**Decision.** Build the ChatGPT ring on those Codex limits and label the card "Plus · Codex limits" (with the plan
name it reports). The ring appears only when a Codex CLI is found, including the copy bundled with OpenAI's VS Code
extension, and can be turned off in Settings.
**Consequence.** A real, honest number for the ChatGPT plan, with no scraping. If the experimental interface changes,
the ring shows `--` with a reason rather than a guess.

## Reading API spend

### 7. API spend from the providers' own reports, with Admin keys the user adds
**Context.** 1.0 promised never to call Anthropic's API. 2.0 was asked to show API usage and cost too, and the only
official source for both providers is their organization usage and cost reports, which need an **Admin key**. Neither
provider offers a read-only Admin key: whoever holds one can manage the organization.
**Decision.** Read-only `GET` requests to `api.anthropic.com` (`/v1/organizations/analytics/cost` and `/usage`) and
`api.openai.com` (`/v1/organization/costs` and `/usage/completions`), and nothing else. Nothing is switched on until
the user pastes a key in the app. Keys go only to Windows Credential Manager, are never shown back, and are checked
before they are stored (a regular API key, an OAuth token or the other provider's key is refused with a reason). The
key screen says in amber that Admin keys are not read-only. Error messages never include response bodies for
rejected keys, and anything shaped like a key is masked.
**Consequence.** Real spend numbers, at the cost of asking for a powerful key. The README lists exactly which hosts
are called, and with no key stored the app makes no network calls at all.

### 8. "Left" is measured against the user's own budget
**Context.** Pay-as-you-go APIs have no plan limit to fill up, and the providers' spend limits aren't readable with
the same keys.
**Decision.** The user sets a budget per provider; the ring shows the share of it spent this month (or today) and the
card shows what is left. Without a budget the card shows what was spent and the ring shows no share, never a made-up
one. Amounts are in US dollars, with an optional ringgit amount at a fixed rate the user types in.
**Consequence.** A ring that means something for API spend, and alerts at 80% and 95% of the budget. The ringgit rate
is never fetched, so it adds no network call, and the settings panel says it is a fixed rate.

### 9. No Gemini until there is something honest to read
**Context.** The user also has Gemini. The Gemini app has no usage API, Gemini CLI quota can't be read headless, and
Gemini API spend is only in Google Cloud billing exports.
**Decision.** Leave Gemini out of 2.0 rather than estimate it.
**Consequence.** One service fewer, and no ring that could be wrong.

## Showing it

### 10. Honest states over pretty numbers (1.0)
**Context.** A meter that shows stale or invented numbers is worse than none.
**Decision.** Short failures (timeout, offline, slowed down, an incomplete read) keep the last good numbers, visibly
dimmed with "Couldn't refresh": up to 10 minutes for plan limits and 2 hours for spend, whose reports change slowly.
After that, or immediately when a CLI is signed out or missing or a key is rejected, the ring shows `--` with a reason
and an action (Sign in, Open settings, Change key, Try again).
**Consequence.** What you see is always either fresh, clearly marked as old, or clearly missing.

### 11. A screen-edge sidebar instead of a popup and a taskbar strip
**Context.** 1.0 showed a tray popup and a strip over the taskbar. 2.0 was asked to live at the edge of the screen,
fluid in motion, and to show several services. The strip also had a known cost: on recent Windows 11 builds the
taskbar's app buttons draw above any other window, so it could only live on empty taskbar space.
**Decision.** One transparent, topmost, non-activating window at the edge of the screen: a pill of rings that tucks
into a slim tab and slides out on hover, with a card per ring and the settings panel growing out of the same shape.
The popup, the strip and the separate Settings window were retired; the tray icon stays for the ring, the menu and
notifications. The window becomes activatable only while the settings panel is open, so typing works there and
nowhere else steals focus.
**Consequence.** Room for every provider, nothing fighting the shell, and nothing injected into Explorer. The window
covers only a strip of the screen edge, and clicks pass through everywhere except the shape.

**Since 2.0.1.** The sidebar checks its own position every second instead of trusting the last place it chose, because
Windows moves windows when displays come back from sleep. And only a card's pin keeps it open: a click on a ring used
to pin too, which read as a sidebar that was stuck.

### 12. The liquid shape is a signed distance field, drawn on the CPU
**Context.** The card should grow out of the pill as one shape, with smooth necks where they meet and a flare where
the pill meets the screen edge. WPF geometry can union shapes, but not with rounded joins that move.
**Decision.** Pill, card and screen edge are signed distance fields joined with a rounded union. The result is drawn
into a `WriteableBitmap` with antialiasing, a rim light and a soft shadow from the same distances, in parallel, only
over the band that changed and only while something moves. Every movement is a damped spring on one frame loop, so
it can be interrupted at any point; with Windows animation effects off, it jumps to the end.
**Consequence.** One coherent liquid shape in any position, and no work at all when nothing moves. A few
milliseconds of CPU per frame while it does.

### 13. Real provider logos, credited
**Context.** 1.0 used no Anthropic or Claude artwork, to avoid looking official. 2.0 shows four services side by
side, and its first build used original monograms; the user asked for the real marks, which are openly licensed and
widely used.
**Decision.** Draw the providers' logos from [Lobe Icons](https://github.com/lobehub/lobe-icons) (MIT), as vector
paths. The README credits Lobe Icons and says the marks belong to their owners and that Tokenrail is not affiliated
with or endorsed by Anthropic, OpenAI or Google. The app's own icon stays an original teal ring.
**Consequence.** Rings you can read at a glance, with the unofficial status stated wherever the logos appear in the
docs.

### 14. .NET 8 WPF, with its own thin Windows wrappers (1.0)
**Context.** The app is on screen all day, so it must be light and feel native. Tauri (web UI) was the other
candidate.
**Decision.** WPF on .NET 8, with small P/Invoke wrappers for the tray icon (`Shell_NotifyIcon` v4, no WinForms),
window styles and Credential Manager. Alerts use the tray balloon, which Windows 11 shows as a native toast, instead
of the WinRT toast API.
**Consequence.** Native behaviour, no WebView, and no Windows SDK projection (about 25 MB saved).

### 15. Footprint over a smaller download (1.0)
**Context.** The target is under 60 MB of RAM and near-zero CPU between refreshes.
**Decision.** Software rendering by default, a working-set trim after reads and when windows close, and a single-file
publish **without** compression.
**Consequence.** About 50 MB of private memory idle. The exe is larger (single-file compression would unpack every
assembly into memory and roughly double the RAM).

### 19. Light, dark, or whichever Windows is in (2.1)
**Context.** Up to 2.0 the sidebar was dark glass whatever Windows looked like, which stood out on a light desktop.
**Decision.** A setting with three choices: Auto, Light and Dark. Auto is the default, and follows Windows' mode for
apps while it runs. The look shows as soon as you pick it, the only setting that does, because it can only be judged by
looking; closing without saving puts the old one back. Light is not the dark look turned over: each ring has a deeper
colour for white, amber words are darker than amber bars, and the shape keeps a thin dark rim, so it still has an
outline on a white page. The tray ring goes by the taskbar, whatever you choose, because that is what it sits on.
**Consequence.** Somebody whose Windows is light sees the sidebar turn light with this update; one click on Dark brings
the old look back. The dark look itself didn't change by a pixel, compared on the rendered pictures of 2.0.1. Every
colour now exists twice and has to be checked twice.

## Publishing it

### 16. Unofficial, and says so (1.0)
**Context.** The app shows Claude, ChatGPT and API numbers with the providers' logos, but it is not their product.
**Decision.** The README, the About window and the release notes say that Tokenrail is not affiliated with or
endorsed by Anthropic, OpenAI or Google, and that the names and marks belong to their owners. The ChatGPT ring is
labelled as Codex limits so it isn't mistaken for something OpenAI doesn't publish.
**Consequence.** The names describe what the app works with; nothing implies an official tool.

### 17. Made-up data in tests, screenshots and the GIF (1.0)
**Context.** Real CLI output and real usage reports contain a person's usage, spend, time zone, account ids and the
tools they use.
**Decision.** Test fixtures use made-up numbers and example names, with account ids removed. Screenshots and the GIF
come from the app's demo mode, which never runs a CLI, never calls an API and keeps made-up keys in memory only. They
are rendered by the app itself (`--docs`) with a fixed animation clock, so nothing on the screen is captured, and
`tools/make-docs.py` composes them.
**Consequence.** Nothing personal is in the repository, and the visuals are reproducible on any PC.

### 18. 1.0 as one clean commit, 2.0 one commit per milestone
**Context.** The working repository's early history contained early names, an earlier logo and real CLI output.
**Decision.** 1.0 was published as a single commit in a new repository, after a scan for secrets, email addresses and
local paths. 2.0 is published on top of it as one commit per milestone (the sidebar, the data layer, the settings
panel, alerts and the rename, the docs), with their real dates, after the same scan.
**Consequence.** Nothing from the private history can leak, and the public history still shows how 2.0 was built.
