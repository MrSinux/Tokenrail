<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/hero-dark.png">
    <img src="docs/hero.png" width="100%" alt="Tokenrail: your AI limits and spend, one hover away. A Windows 11 desktop with a pill of four usage rings docked to its right edge: Claude plan 67%, ChatGPT plan 41%, Anthropic API 73% of budget in amber, OpenAI API 21%. A card has grown out of the pill as one liquid shape, showing the Claude plan's session at 34%, week at 67% in amber and Fable at 12%, each with a reset countdown.">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/MrSinux/Tokenrail/actions/workflows/ci.yml"><img src="https://github.com/MrSinux/Tokenrail/actions/workflows/ci.yml/badge.svg" alt="CI status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="License: MIT"></a>
  <a href="https://github.com/MrSinux/Tokenrail/releases/latest"><img src="https://img.shields.io/badge/release-v2.1.0-teal" alt="Release v2.1.0"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011-0078D4" alt="Platform: Windows 11">
  <img src="https://img.shields.io/badge/status-unofficial%20%C2%B7%20community%20tool-lightgrey" alt="Status: unofficial community tool">
</p>

**Tokenrail** keeps your AI usage at the edge of the Windows 11 screen, so you never have to open a usage page.\
A pill of rings, light or dark, tucks into a slim tab on the screen edge. Point at it and it slides out; hover a ring and a card grows out of the pill with the details: your **Claude plan** limits, your **ChatGPT plan's** Codex limits, and what the **Anthropic and OpenAI APIs** cost you this month against budgets you set.\
Plan limits come from the official Claude Code and Codex command-line tools, never from your sign-in tokens. API spend comes from the providers' read-only usage and cost reports, with Admin keys you add yourself and that are kept in Windows Credential Manager.\
Built with .NET 8 and WPF. One self-contained exe, about 50 MB of RAM, near-zero CPU between refreshes.

> [!NOTE]
> **Unofficial.** Tokenrail is an independent open-source project. It is not affiliated with, endorsed by or supported by Anthropic, OpenAI or Google. Claude, Claude Code, ChatGPT, Codex and the provider logos are trademarks of their owners and are used here only to show which service a number belongs to.

## How it works

Tokenrail has three kinds of source. The Claude plan ring is always there; the others appear once their source is found or their key is stored.

1. **Claude plan.** Every 2 minutes (1 to 15 in Settings), on a tray click (at most every 30 s) and after the PC wakes from sleep, Tokenrail runs one command as a hidden child process:

   ```text
   claude -p /usage --output-format text --no-session-persistence --safe-mode
   ```

   `/usage` is a local Claude Code command. It prints your plan's usage panel and **does not start a model turn**, so it uses none of the usage it measures. Every `<label>: <n>% used · resets <when>` line becomes a limit, so a renamed or new limit shows up without an update.
2. **ChatGPT plan (Codex limits).** If the Codex CLI is installed (on its own, or bundled with OpenAI's ChatGPT extension for VS Code), Tokenrail starts `codex app-server` and asks it one question over JSON-RPC: `account/rateLimits/read`. The answer holds your plan's Codex 5-hour and weekly limits. It is read every 5 minutes (on a tray click, at most every 2), and no model turn is started. These are Codex limits: ChatGPT's chat message limits have no API, and Tokenrail never pretends to show them.
3. **API spend.** For each provider you add an Admin key for, Tokenrail reads that organization's cost and token usage for this month (or today) every 15 minutes, with read-only `GET` requests:

   | Provider | Host | Requests |
   | --- | --- | --- |
   | Anthropic API | `api.anthropic.com` | `GET /v1/organizations/analytics/cost`, `GET /v1/organizations/analytics/usage` |
   | OpenAI API | `api.openai.com` | `GET /v1/organization/costs`, `GET /v1/organization/usage/completions` |

   **These are the only hosts Tokenrail itself ever calls**, and only after you have stored that provider's key. With no key stored, it makes no network calls at all.
4. Each limit gets a ring arc and a colour: calm under 60%, amber from 60 to 85%, red above 85%. The Claude plan's ring has one arc per limit (up to three); its number is the highest one. An API ring shows the share of your budget spent, and its card shows spent, left and tokens, with an optional ringgit amount at a fixed rate you set.
5. Optional Windows notifications fire at 80% and 95% (you can change both): once per limit per reset for the plans, and once per budget period for API spend.
6. If a read fails, Tokenrail says so: plan limits stay **dimmed** for up to 10 minutes and spend for up to 2 hours, then the ring shows `--` with a short reason and what to do about it. It never shows a made-up number.

## Download and install

Requires **Windows 11** (Windows 10 1903 or later works). Each source is optional:

- **Claude plan:** [Claude Code](https://docs.claude.com/en/docs/claude-code) installed and signed in with a Claude subscription. The CLI on your `PATH` works, and so does the copy bundled with the Claude Code extension for VS Code, Cursor or Windsurf.
- **ChatGPT plan:** the Codex CLI, or OpenAI's ChatGPT extension for VS Code (which bundles it), signed in with a ChatGPT plan.
- **API spend:** an Admin key for each provider (see step 6).

1. Open the [latest release](https://github.com/MrSinux/Tokenrail/releases/latest) and download **`Tokenrail.exe`** (self-contained, no .NET needed). If you already have the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0), the much smaller `Tokenrail-framework-dependent.zip` does the same job.
2. Put it anywhere you like, for example `%LOCALAPPDATA%\Programs\Tokenrail\`, and run it. There is no installer.
3. **Windows SmartScreen will probably warn you**, because the exe is not code-signed: "Windows protected your PC". Choose **More info**, then **Run anyway**. Only do this if you downloaded it from this repository's Releases page. You can check the download against the SHA-256 listed in the release notes:

   ```powershell
   Get-FileHash .\Tokenrail.exe -Algorithm SHA256
   ```

4. A slim tab appears on the right edge of your main display. Point at it and the pill slides out. Windows 11 puts new tray icons in the overflow menu (^); to keep Tokenrail's ring in view, open **Settings > Personalization > Taskbar > Other system tray icons** and turn on **Tokenrail**.
5. Optional: open Settings (the gear at the bottom of the pill) and turn on **Start with Windows**. This adds a per-user entry (`HKCU\...\Run`), so no admin rights are needed. If you later move the exe or replace it with a newer copy somewhere else, the entry follows it the next time you start it.
6. Optional, for API spend: create an **Admin key** (Anthropic: [platform.claude.com/keys/admin-keys](https://platform.claude.com/keys/admin-keys), which needs an organization; OpenAI: [platform.openai.com/settings/organization/admin-keys](https://platform.openai.com/settings/organization/admin-keys)). In Tokenrail, open the gear > **Token costs**, paste the key, set a monthly budget and choose **Save changes**.

> [!WARNING]
> **Admin keys are not read-only.** Neither provider offers a read-only key for these reports: anyone who has an Admin key can manage your organization. Tokenrail only reads with it, keeps it in Windows Credential Manager and never shows it back, but treat it like a password. You can give the key an expiry date when you create it, and remove it from Tokenrail at any time.

**Coming from Claude Usage Meter 1.x?** Quit it and start Tokenrail. Your settings are imported once (1.x's own file is left untouched), and the first plain start moves 1.x's Start with Windows entry over to Tokenrail, so only one of them starts.

**Uninstall:** turn off Start with Windows, remove your keys (Token costs > Remove), choose **Quit** from the tray menu and delete the exe. Optionally delete `%APPDATA%\Tokenrail` (settings) and `%LOCALAPPDATA%\Tokenrail` (empty working folders for the two CLIs).

## See it in motion

<p align="center">
  <img src="docs/sidebar-in-motion.gif" width="402" alt="Animated: a slim tab on the right edge of a blue desktop. The pointer touches it and a dark pill of four rings slides out. Hovering each ring grows a card out of the pill as one liquid shape: Claude plan (session 34%, week 67%, Fable 12%), ChatGPT plan (5-hour limit 41%, weekly 18%), Anthropic API ($14.60 spent, $5.40 left of $20) and OpenAI API ($4.20 spent, $15.80 left). The gear opens the settings panel, which flows out of the pill the same way; the Token costs tab is chosen, then the panel closes, the pointer leaves and the pill tucks back into the tab.">
</p>

Recorded from the real app in its demo mode, which shows made-up numbers and never runs a CLI or calls an API. The frames are rendered by the app itself with a fixed animation clock (`--docs`), and [`tools/make-docs.py`](tools/make-docs.py) adds the desktop and the pointer.

## Screenshots

| | |
| --- | --- |
| <img src="docs/screenshots/claude-plan.png" width="360" alt="The Claude plan card: session 34% (resets in 2h 14m), week 67% in amber (resets in 3d 5h), Fable 12% (resets in 3d 5h), updated just now. The pill beside it shows four rings."> | <img src="docs/screenshots/chatgpt-plan.png" width="360" alt="The ChatGPT plan card, labelled Plus, Codex limits: 5-hour limit 41% (resets in 3h 12m), weekly limit 18% (resets in 4d 9h)."> |
| **Claude plan**: every limit `/usage` reports, with live countdowns | **ChatGPT plan**: the plan's Codex limits, labelled as such |
| <img src="docs/screenshots/anthropic-api.png" width="360" alt="The Anthropic API card for this month: $14.60 spent, $5.40 left, an amber bar at 73%, 1.42M tokens, budget $20.00, updated just now, data as of a time 38 minutes earlier."> | <img src="docs/screenshots/openai-api.png" width="360" alt="The OpenAI API card for this month: $4.20 spent, $15.80 left, a purple bar at 21%, 386k tokens, budget $20.00."> |
| **Anthropic API**: spent, left, tokens, and how fresh the report is | **OpenAI API**: the same, against its own budget |
| <img src="docs/screenshots/settings-sidebar.png" width="360" alt="The settings panel, Sidebar tab: edge left or right, screen, appearance auto, light or dark, tuck into a slim tab, ChatGPT plan ring, check Claude plan every 2 min, usage alerts at 80% and 95%, start with Windows, Claude Code and Codex found, Save changes."> | <img src="docs/screenshots/settings-token-costs.png" width="360" alt="The settings panel, Token costs tab: an amber warning that Admin keys are not read-only, a saved key and a $20 monthly budget for each of Anthropic API and OpenAI API, count spend for this month or today, and an optional ringgit rate."> |
| **Settings, Sidebar**: edge, screen, light or dark, tuck, refresh, alerts, paths | **Settings, Token costs**: keys, budgets, period, ringgit |
| <img src="docs/screenshots/key-rejected.png" width="360" alt="The Anthropic API card in a problem state: Key rejected. Anthropic rejected the key. Check it in Settings. A Change key button. The ring shows -- instead of a number."> | <img src="docs/screenshots/settings-checks.png" width="360" alt="The Token costs tab with two errors under their fields: That's a regular API key. Spend needs an Admin key, which starts with sk-ant-admin. And under a budget of lots: Type a number, like 20 or 20.50."> |
| **Honest states**: `--` with the reason and a way to fix it | **Checks before saving**: the wrong kind of key never gets stored |
| <img src="docs/screenshots/tucked.png" width="80" alt="Tucked: a slim tab on the screen edge with one coloured dot per ring."> &nbsp; <img src="docs/screenshots/pill.png" width="80" alt="Out: the pill of four rings with their numbers and the gear."> | <img src="docs/screenshots/tray-icons.png" width="360" alt="Every state of the tray ring at 16, 20, 24 and 32 pixels on a dark and a light taskbar: 8%, 42%, 74% in amber, 91% and 100% in red, a dimmed 74%, an exclamation mark for a problem and a dash for no data."> |
| **Tucked and out**: a tab with one dot per ring, then the pill | **Tray ring**: the Claude session at real tray sizes (`--icon-sheet`) |

<p align="center">
  <img src="docs/screenshots/light-and-dark.png" width="760" alt="The same Claude plan card and pill twice, side by side: in the light look, paper white with dark text and deeper ring colours, and in the dark look, graphite with white text. Both show session 34%, week 67% in amber and Fable 12%."><br>
  <b>Light, dark, or whichever Windows is in</b>: you choose under Appearance, and see it before you save
</p>

All screenshots come from the app's demo mode with made-up numbers and keys.

## Features

**The sidebar**
- A pill of rings on the left or right edge of any display. It tucks into a slim tab with one coloured dot per ring and slides out when you point at the edge.
- Hover a ring and its card grows out of the pill as **one liquid shape**; move to the next ring and the card flows along. It tucks away when the mouse leaves, unless you click the card's pin.
- Drag the pill along the edge to where you want it; it remembers the spot. It stays on top, steps aside for full-screen apps, and goes back to its edge by itself if displays waking from sleep leave it elsewhere.
- Light, dark, or **Auto**: with Auto it follows Windows and changes with it, without a restart. A limit in amber or red stays easy to read in both.
- The gear grows the settings panel out of the pill the same way. Right-click the pill or the tray icon for the menu.
- Every movement is a damped spring, so it can be interrupted at any point and never jumps. With Windows animation effects turned off, it moves straight to the end.

**At a glance**
- Claude plan: every limit that `claude /usage` reports (session, week for all models, per-model weeks) with % used and a live countdown.
- ChatGPT plan: the Codex 5-hour and weekly limits, with the plan name.
- API spend: spent, left of your budget, tokens, and "data as of" when a provider's report runs behind. This month or today, in dollars, with an optional ringgit amount.
- "Updated just now" / "Updated 3 min ago", and a refresh button on every card.

**Honest states**
- Fresh numbers, dimmed numbers after a failed refresh, or `--` with a reason: Claude Code or Codex not found, signed out, offline, a key rejected or without access to the reports, or output that couldn't be read.
- The fix is one click away: **Sign in** (opens `claude auth login` with the CLI Tokenrail found), **Open settings**, **Change key** (opens Token costs) or **Try again**.

**Alerts**
- Windows notifications at two thresholds (80% and 95% by default): once per limit per reset for the plans, once per budget period for spend, remembered across restarts. They follow Focus and Do Not Disturb.

**Light on the machine**
- About 50 MB of private memory and near-zero CPU while idle (measured with the self-contained exe on Windows 11).
- The liquid shape is drawn only while something moves, and only the part that changed.
- One read per source at a time, with timeouts (45 s for Claude Code, 25 s for Codex); a CLI that runs over is ended with its whole process tree.

**Privacy**
- Network: only the read-only `GET` requests listed above, only to `api.anthropic.com` and `api.openai.com`, and only for a provider whose key you stored. No telemetry or analytics, and no auto-updater: "Check for a new version" only opens the Releases page.
- Keys live only in Windows Credential Manager (`Tokenrail:anthropic-admin-key`, `Tokenrail:openai-admin-key`), never in the settings file. The app never shows a stored key back, and error messages never contain one.
- Never reads `~/.claude/.credentials.json`, Codex's `auth.json` or any other token, never uses OAuth, cookies or claude.ai, and never sends a message to a model. The two CLIs use their own sign-ins.

## Tech stack

| Layer | Technology | Version |
| --- | --- | --- |
| Runtime | [.NET](https://dotnet.microsoft.com) (`net8.0-windows` app, `net8.0` core library) | 8.0, built with SDK 8.0.428 |
| UI | WPF (Windows Presentation Foundation), XAML, C# 12 | .NET 8 |
| Liquid shape | Signed distance fields (rounded boxes and the screen edge, joined with a rounded union) drawn on the CPU into a `WriteableBitmap`, with antialiasing, a rim light and a soft shadow | Own code |
| Motion | Damped springs on one frame loop that runs only while something moves | Own code |
| Window | Transparent, topmost, non-activating tool window; clicks pass through everywhere but the shape | Windows API |
| Tray icon | Own `Shell_NotifyIcon` (v4) wrapper over P/Invoke, no WinForms | Windows API |
| Notifications | Tray balloon (`NIF_INFO`), shown by Windows 11 as a native toast | Windows API |
| Key storage | Windows Credential Manager, generic credentials (`CredWrite`, `CredRead`) | Windows API |
| Plan sources | [Claude Code](https://docs.claude.com/en/docs/claude-code) CLI (`claude -p /usage`), Codex CLI (`codex app-server`, JSON-RPC over stdio) | Claude Code 2.1.x, Codex 0.178 |
| Spend sources | Anthropic Admin API (usage and cost analytics), OpenAI Admin API (costs, usage) | `HttpClient`, GET only |
| Provider logos | [Lobe Icons](https://github.com/lobehub/lobe-icons) (`@lobehub/icons-static-svg`), drawn from their SVG paths | 1.107.0, MIT |
| Settings | `System.Text.Json` file in `%APPDATA%` | .NET 8 |
| Tests | [xUnit](https://xunit.net), Microsoft.NET.Test.Sdk | 2.5.3, 17.8.0 |
| Docs pictures | The app's own renderer (`--docs`), [Pillow](https://python-pillow.org) and NumPy | Python 3 |
| Packaging | `dotnet publish`: self-contained single file (win-x64), and framework-dependent | .NET 8 |
| CI | GitHub Actions: build and test on `windows-latest`, and a [gitleaks](https://github.com/gitleaks/gitleaks) scan of every commit | gitleaks 8.30.1 |

## Architecture

Tokenrail has no server. Plan limits come from two local command-line tools; spend comes from two read-only reports, and only when you have stored a key.

```mermaid
flowchart LR
    subgraph pc["On your PC"]
        claude["claude.exe -p /usage<br/>--safe-mode · clean environment"]
        codex["codex app-server<br/>account/rateLimits/read"]
        creds[("Credential Manager<br/>Admin keys")]
    end
    subgraph web["Only once you store a key"]
        anth["api.anthropic.com<br/>GET analytics/cost, usage"]
        oai["api.openai.com<br/>GET organization/costs, usage"]
    end
    subgraph app["Tokenrail (WPF, one process)"]
        plans["UsageService x2<br/>Claude every 2 min · Codex every 5 min<br/>tray click · wake"]
        spend["SpendService x2<br/>every 15 min · this month or today"]
        rail["RailViewModel<br/>rings · cards · budgets"]
        side["Sidebar<br/>liquid shape · springs"]
        alerts["AlertService<br/>80% / 95%"]
    end
    toast["Windows notification"]

    claude -- "child process, 45 s timeout:<br/>usage panel (text)" --> plans
    codex -- "child process, 25 s timeout:<br/>rate limits (JSON)" --> plans
    creds -. "key" .-> spend
    anth -- "HTTPS GET: cost · tokens" --> spend
    oai -- "HTTPS GET: cost · tokens" --> spend
    plans --> rail
    spend --> rail
    rail --> side
    plans --> alerts
    spend --> alerts
    alerts --> toast
```

One spend read, and what happens when the key is missing or turned down:

```mermaid
sequenceDiagram
    participant T as Timer / tray click
    participant S as SpendService
    participant K as Credential Manager
    participant A as api.anthropic.com

    T->>S: RefreshAsync()
    alt a read is already running
        S-->>T: share the read in progress
    else
        S->>K: read Tokenrail:anthropic-admin-key
        alt no key stored
            K-->>S: nothing
            S-->>T: NoKey (no request is made, the ring stays hidden)
        else
            K-->>S: key
            S->>A: GET /v1/organizations/analytics/cost (this month)
            A-->>S: cost in cents, or 401 / 403 / 429 / error
            opt the cost was read
                S->>A: GET /v1/organizations/analytics/usage
                A-->>S: token totals (if this fails, spend shows without tokens)
            end
            S->>S: classify (Ok · Unauthorized · Forbidden · RateLimited · Offline · Timeout · FormatChanged)
            S-->>T: SpendState for the ring and the card
        end
    end
```

What a ring shows after each read:

```mermaid
stateDiagram-v2
    direction LR
    state "Fresh: numbers, arcs, countdowns" as Fresh
    state "Dimmed: last good numbers, Couldn't refresh" as Dimmed
    state "No data: -- with a reason and an action" as NoData
    [*] --> Fresh: read ok
    Fresh --> Dimmed: timeout, offline, slowed down, error
    Dimmed --> Fresh: read ok
    Dimmed --> NoData: still failing (10 min for plans, 2 h for spend)
    Fresh --> NoData: signed out, CLI not found, key rejected or removed
    Dimmed --> NoData: signed out, key rejected
    NoData --> Fresh: read ok
```

Signed out, a missing CLI and a rejected key clear the numbers at once: Tokenrail never shows numbers it can't vouch for.

**Keeping polls out of your Claude Code sessions.** A process started from inside a running Claude Code session (in VS Code, a terminal or Remote Control) inherits that session's identity and IPC handles through environment variables. Tokenrail therefore starts both CLIs with a clean environment: it drops every `CLAUDE*`, `ANTHROPIC_*`, `VSCODE_*`, `MCP_*`, `ELECTRON_*` and `TERM_PROGRAM*` variable unless you set it yourself in your Windows environment, so settings like `CLAUDE_CONFIG_DIR` still apply. It also adds `--safe-mode` for Claude Code (dropped automatically for a CLI that doesn't know it), so a poll never runs your hooks, never connects your MCP servers or plugins, and doesn't load `CLAUDE.md`. [`IsolationTests`](tests/Tokenrail.Tests/IsolationTests.cs) checks this with a stand-in `claude.cmd`.

## Configuration

Everything is in the settings panel (the gear, or **Settings** in the menu). Nothing is kept until you choose **Save changes**; Esc or the X closes without saving. Settings are kept in `%APPDATA%\Tokenrail\settings.json`; keys never are.

**Sidebar tab**

| Setting | Default | Notes |
| --- | --- | --- |
| Edge | Right | Left or right edge of the screen. |
| Screen | Main display | Shown when there is more than one display. |
| Appearance | Auto | **Auto** follows Windows' mode for apps; **Light** and **Dark** stay as they are. Shows as soon as you pick it; closing without saving puts the old one back. The tray ring always matches the taskbar. |
| Tuck into a slim tab | On | Off keeps the pill out all the time. |
| ChatGPT plan ring | On | Shows only when Codex is found; the panel says when it isn't. |
| Check Claude plan every | 2 min | 1, 2, 3, 5, 10 or 15 minutes. Codex is checked at most every 5 minutes, spend every 15. |
| Usage alerts | On, 80% and 95% | Two thresholds, 50 to 100%. |
| Start with Windows | Off | Per-user Run entry, no admin rights. Follows the exe if you move or update it. |
| Claude Code, Codex | Found automatically | **Change** to pick `claude.exe` / `codex.exe` (or a `.cmd`), **Auto** to go back to detection. |

**Token costs tab**

| Setting | Default | Notes |
| --- | --- | --- |
| Anthropic API key | None | An Admin key (`sk-ant-admin...`). Other kinds of key are refused with a reason. Saved to Credential Manager. |
| OpenAI API key | None | An Admin key (`sk-admin-...`). Same rules. |
| Budget | None | Per provider, in dollars. Without a budget the card shows what was spent and no share. |
| Count spend for | This month | Or today, both from local midnight. |
| Also show ringgit | Off | A fixed rate (RM per $1) that you type in; it is never fetched. |

Command-line switches, mainly for development and documentation:

| Switch | What it does |
| --- | --- |
| `--demo` | Made-up numbers for every ring; no CLI is run, no API is called and no alerts fire. |
| `--demo-cycle` | Like `--demo`, with a new made-up Claude reading every 4 s. |
| `--settings`, `--token-costs`, `--about` | Open that panel, tab or window at start. |
| `--light`, `--dark` | Force the light or the dark look, whatever Settings and Windows say. |
| `--test-alert` | Show a sample notification. |
| `--docs <folder>` | Render the README's stills and motion frames (demo data, a fixed animation clock, nothing captured from the screen), then exit. Add `--light` for the light look, `--stills` to skip the motion frames. |
| `--snap-settings <folder>` | Render the settings panel's states to PNGs, then exit. |
| `--check <file>` | Play displays waking in the wrong order, clicks on rings and pins, and changes between light and dark, on the real window (invisible, demo data), write the results, then exit with 1 if anything failed. |
| `--icon-sheet <file.png>` | Render every tray ring state to a PNG and exit. |
| `--ring-png <file.png> <size> <percent> <dark\|light>` | Render one tray ring and exit. |
| `--gpu` | Use hardware rendering (software rendering is the default because it saves memory). |

## Build from source

Requires Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/MrSinux/Tokenrail.git
cd Tokenrail
dotnet test                                   # parsers, both APIs and Codex on saved fixtures, alerts, keys, CLI isolation
dotnet run --project src/Tokenrail -- --demo

# Optional: real reads through your own Claude Code and Codex (no model turn, no API calls)
$env:TOKENRAIL_LIVE = "1"; dotnet test --filter LiveTests

# Release builds
dotnet publish src/Tokenrail -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish/self-contained
dotnet publish src/Tokenrail -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -o publish/framework-dependent

# The README pictures (Pillow and NumPy)
dotnet run --project src/Tokenrail -- --docs "$env:TEMP\tokenrail-docs"
python tools/make-docs.py "$env:TEMP\tokenrail-docs"
```

Don't add `EnableCompressionInSingleFile`: the exe gets smaller, but every assembly is then unpacked into private memory, which roughly doubles the RAM.

## Project structure

```text
.
├── Tokenrail.sln
├── src/
│   ├── Tokenrail.Core/                # net8.0, no UI
│   │   ├── CliLocator.cs              # Finds claude.exe: settings, PATH, install folders, editor extensions
│   │   ├── ClaudeCli.cs               # Runs the one /usage command (timeout, tree kill, --safe-mode fallback)
│   │   ├── ChildEnvironment.cs        # Clean environment for both CLIs
│   │   ├── UsageReader.cs             # Locate, run, retry once, classify into a snapshot
│   │   ├── UsageParser.cs             # Generic "<label>: <n>% used · resets <when>" parser
│   │   ├── ResetTimeParser.cs         # "Nov 12, 1am (Europe/Berlin)", "9pm", "in 2h 14m", IANA zones
│   │   ├── Codex/                     # Codex locator, the app-server exchange, rate limits as plan limits
│   │   ├── Spend/                     # Anthropic and OpenAI spend sources, periods, honest error reasons
│   │   ├── Secrets/                   # Credential Manager store, Admin key checks
│   │   ├── Alerts.cs                  # Once-per-limit-per-reset thresholds and alert text, for every provider
│   │   ├── AmountInput.cs             # "20", "$20.50", "RM 4.70", "1,000"
│   │   ├── AutostartEntry.cs          # Start with Windows rules, and the move from 1.x's entry
│   │   ├── Docking.cs                 # Where the sidebar belongs, when to put it back, what keeps a card open
│   │   ├── SvgPath.cs                 # SVG path data to WPF geometry (provider logos)
│   │   └── Models.cs, Countdown.cs    # Limits, snapshots, levels, "resets in 2h 14m"
│   └── Tokenrail/                     # net8.0-windows, WPF
│       ├── App.xaml(.cs)              # Startup, single instance, tray, menu, sources, alerts, switches
│       ├── Views/                     # SidebarWindow (+ .Snap, .Docs, .Check), SettingsPanel, RingControl, About
│       ├── Rendering/                 # LiquidSurface (the shape), Motion (springs), ProviderLogos, tray ring
│       ├── ViewModels/                # RailViewModel (rings and cards), MeterViewModel (plan limits)
│       ├── Services/                  # UsageService, SpendService, settings, theme, startup, sign-in
│       ├── Native/                    # Win32 P/Invoke, tray icon, window styles
│       ├── Themes/                    # Colours and control styles
│       └── Assets/                    # App icon (the teal ring)
├── tests/Tokenrail.Tests/             # xUnit; fixtures are made-up CLI and API output
├── tools/
│   ├── make-docs.py                   # Builds the hero, GIF, screenshots and social preview from --docs
│   └── make-icon.ps1                  # Renders the app icon
├── docs/                              # Hero, GIF, screenshots, social preview
├── .github/workflows/ci.yml           # Build and test on Windows, secret scan of the full history
├── CHANGELOG.md                       # What changed in each version
├── DECISIONS.md                       # Why it is built the way it is
└── LICENSE
```

## Limitations

- **It depends on two CLIs.** The Claude parser is generic, but if a future `claude /usage` prints a very different shape, the ring shows "Couldn't read usage" until Tokenrail is updated. Codex's `app-server` is marked experimental by OpenAI and may change.
- **The ChatGPT ring shows Codex limits**, not ChatGPT's chat message limits, which have no API.
- **Spend needs Admin keys**, which are not read-only (see the warning above). Anthropic's Admin keys need a Console organization; an individual account can't create one.
- **Spend runs behind.** Providers update these reports minutes to hours later; the Anthropic card says how old its data is.
- **No Gemini yet.** Neither the Gemini app nor Gemini API keys have a usage or cost report that Tokenrail could read.
- **Windows only**, and Windows 11 for the full look. **Not code-signed**, so SmartScreen warns on first run.
- **New tray icons start in the overflow (^) menu**, a Windows rule an app can't change. See step 4 of the install.
- **Sign-ins belong to Claude Code and Codex.** If one is signed out, its ring says so, and for Claude Code it opens `claude auth login` for you; Tokenrail can't sign in by itself.
- Notifications follow Windows Focus and Do Not Disturb: while those are on, alerts go quietly to the notification centre.

## Decisions

The main design choices and their trade-offs are written up in [DECISIONS.md](DECISIONS.md).

## Credits

Designed and built by **[Lohan Ramachandran](https://lohansinux.com)**.

Provider logos are from [Lobe Icons](https://github.com/lobehub/lobe-icons) (MIT). The marks belong to their owners: Claude and Anthropic to Anthropic, PBC; ChatGPT, Codex and OpenAI to OpenAI. Tokenrail is not affiliated with or endorsed by Anthropic, OpenAI or Google. The app icon (a teal progress ring) and the other artwork here are original.

The sidebar's look was inspired by a concept animation by b.zehrfeldt.

## License

[MIT](LICENSE) © 2026 Lohan Ramachandran
