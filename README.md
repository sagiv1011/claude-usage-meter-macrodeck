<p align="center">
  <img src="assets/icon.png" alt="Usage Meter for Claude icon" width="128" height="128">
</p>

<h1 align="center">Usage Meter for Claude</h1>

<p align="center">
  A Macro Deck 3 plugin that shows your Claude usage limits and the context of your current conversation on a deck tile.
</p>

<p align="center">
  <a href="https://macro-deck.app/store/com.sagiv1011.claude-usage-meter">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://assets.macro-deck.app/branding/Open%20in%20the%20Macro%20Deck%20Store%20Badge%20Dark.png">
      <img alt="Open in the Macro Deck Store" src="https://assets.macro-deck.app/branding/Open%20in%20the%20Macro%20Deck%20Store%20Badge%20Light.png" height="56">
    </picture>
  </a>
</p>

> This is a community plugin. It is not made, maintained or endorsed by Anthropic or by Macro Deck.

## Features

- **Usage tile** with up to three meters: the **5-hour** limit, the **weekly** limit and the **context** of the Claude Code conversation you are in.
- **Rings or bars**, with **color thresholds** you set yourself (default: green, yellow from 70%, red from 90%).
- **Layout that follows the tile**: side by side on square and wide tiles, stacked on tall tiles, or fixed by you.
- **Reset times** under each limit, token count under the context meter, and a "last updated" line.
- **Per-text styling**: size, color and font for every title, percentage and detail line.
- **Press to refresh**: the default short-press action fetches fresh usage. You can replace it in the tile's actions.
- **Automatic refresh** while a tile is on screen (off, 30 seconds, 2, 5, 10, 15 or 30 minutes; default 5).
- Old readings are marked: the "updated" line turns orange and the meters dim when data is more than 10 minutes old.
- **Variables** for your own buttons and automations.

## Requirements

- Macro Deck 3.0.0 or later on **Windows** (x64) or **Linux** (x64).
- The **Claude desktop app**, signed in with a Claude subscription (Pro, Max or Team/Enterprise seat with usage limits).
- Open the **Code** tab in the Claude desktop app at least once. The app then installs the Claude Code engine this plugin uses to fetch usage.

On Windows no separate Claude Code install, terminal or settings change is needed.

### Linux: sign in once

On Linux the engine the desktop app installs is not signed in when the plugin runs it, so the usage limits show `--` until you sign it in once. Run this in a terminal and finish the sign-in in the browser that opens:

```bash
"$(find ~/.config/Claude/claude-code -type f -name claude | sort -V | tail -1)" auth login
```

Then press the tile. The context meter works without this step.

## Installation

1. Open Macro Deck and go to **Store**.
2. Search for **Usage Meter for Claude** and install it.
3. On a deck, add a tile and choose the **Claude usage** widget.

## Usage

- The tile shows your current limits. Press it to refresh; the bottom line shows "Refreshing..." for a few seconds.
- Edit the tile to change its look:
  - **General**: style (ring or bar), layout (auto, side by side, stacked), which meters to show, which texts to show, color thresholds, background and border.
  - **Texts**: one entry per text that is on the tile. Open an entry to change its size, color and font.
  - **Updates**: automatic refresh interval and the context window size (auto, 200k or 1M).
- The small reset icon next to a group or entry appears when something there differs from the default. Press it to go back to the default.

### Actions

| Action | What it does |
| --- | --- |
| Refresh Claude usage | Fetches your current usage limits through the Claude desktop app. Takes a few seconds and uses no tokens. |
| Open Claude | Opens the Claude desktop app. |

### Variables

| Variable | Type | Value |
| --- | --- | --- |
| `claude_five_hour_percent` | Number | 5-hour limit used, 0-100 |
| `claude_seven_day_percent` | Number | Weekly limit used, 0-100 |
| `claude_five_hour_resets_in` | Text | Time until the 5-hour limit resets, for example `2h 30m` |
| `claude_seven_day_resets_in` | Text | Time until the weekly limit resets, for example `3d 4h` |
| `claude_context_percent` | Number | Context window used by the latest conversation, 0-100 |
| `claude_model` | Text | Model of the latest conversation, for example `Opus 4.5` |
| `claude_project` | Text | Folder of the latest conversation |
| `claude_usage_age_minutes` | Number | Minutes since the usage limits were fetched |
| `claude_usage_is_current` | Boolean | `true` when the usage limits are less than 10 minutes old |

## How it works and privacy

The plugin only reads data that Claude Code already keeps on your computer, and it never changes Claude settings.

- **Usage limits** come from the usage cache Claude Code keeps in `.claude.json` in your home folder (read only).
- **Refreshing** runs the Claude Code engine that ships with the Claude desktop app with its `/usage` command (`claude -p /usage`). Claude Code fetches your usage with your own sign-in. This uses no tokens and costs nothing. The plugin itself does not read, store or send your Claude credentials.
- **Context, model and project** come from the Claude Code conversation file in `.claude/projects` in your home folder (the Code tab of the desktop app writes these). Only the token counts, model name and folder of the last answer are read. Message text is not used.
- **Which conversation** is shown: the one you last had open in the Claude desktop app, or a newer terminal one. The plugin reads the session id, model, folder, last-viewed time and archived flag from the app's conversation records.
- **Context window size**: the auto-compact window you set in Claude Code (`/autocompact`, read from your Claude settings files). On auto it is 400k for 1M models and the model's own window for older ones.
- The plugin makes **no network requests** of its own and sends no data anywhere.
- If `CLAUDE_CONFIG_DIR` is set, the plugin reads from that folder instead.

## Known limitations

- **Windows and Linux (x64)**. On Linux the Claude desktop app is a beta for Ubuntu 22.04+ and Debian 12+.
- The usage cache and conversation files are internal Claude Code files, not a documented interface. A future Claude Code update could change them; the tile then shows `--` until the plugin is updated.
- Usage limits are as current as the last refresh (automatic, or when you press the tile).
- The context meter covers conversations in Claude Code (the Code tab or a terminal), not chats in the regular chat view.
- The context window size is detected automatically. You can fix it at 200k or 1M on the Updates tab.
- Switching conversations shows on the tile within a few seconds. With two conversations side by side, the one you focused last is shown.

## Building from source

Requirements: .NET SDK 10.0 and the Macro Deck plugin CLI (`dotnet tool install --global MacroDeck.Plugin.Cli`).

```bash
dotnet build
dotnet test
macrodeck-plugin build --source src/UsageMeter --output ./artifacts
```

The packed `.macroDeckPlugin` file in `artifacts/` can be installed in Macro Deck for testing.

## AI disclosure

This plugin does not use AI features at runtime. Parts of its code, texts and its icon were created with AI assistance and reviewed and tested by the publisher. This is declared in the plugin manifest.

## License

[MIT](LICENSE)
