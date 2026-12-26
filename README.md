# University Telegram Bots

Two .NET 9 worker services that scrape news, announcements, and events from Iranian university websites and post formatted HTML updates to Telegram channels via GitHub Actions or standalone hosting.

## Included Bots

| Project | Target Site | Monitored Sections | Default Channel |
| :--- | :--- | :--- | :--- |
| `HafezTelegramBot` | `hafez.ac.ir` | News, Notifications, Events | `@HafezStudents` |
| `ShirazArtuTelegramBot` | `shirazartu.ac.ir` | News, Announcements, Events | `@HonarShirazStudents` |

## Features

- **Smart HTML Scraping** — Uses AngleSharp to automatically detect post cards, filter out navigation/sidebars/widgets, and handle lazy-loaded images and CSS `background-image` thumbnails. Also supports manual CSS selector overrides in `appsettings.json`.
- **Detail-Page Enrichment** — Fetches each newly discovered post's detail page to fill missing titles/summaries and upgrade images using `og:image`, `og:description`, and body paragraphs.
- **Rich Telegram Formatting** — Downloads images locally (up to 10 MB) and posts via `SendPhoto` (falling back to `SendMessage` if needed) with HTML formatting, category header, bold title, expandable blockquote summary, hashtags, footer, and an inline link button.
- **Persistent State Deduplication** — Stores seen URLs per source in JSON (capped at 500 entries per source) using atomic writes and a `bot.lock` guard to prevent overlapping runs.
- **Retry & Rate-Limit Handling** — Processes new posts oldest-first, waits 4 seconds between sends, retries on HTTP `429` (`RetryAfter`), and marks persistently failing posts as seen after 5 attempts.
- **Dry-Run Mode & Proxy Support** — Preview detected posts without a bot token or state mutations (`Bot:DryRun`), and optionally route Telegram API traffic through `Bot:TelegramProxy` or a custom `Bot:TelegramApiBaseUrl`.

## Tech Stack

- .NET 9.0 (`Microsoft.NET.Sdk.Worker`, `RollForward: LatestMajor`)
- `AngleSharp` (`1.*`)
- `Microsoft.Extensions.Hosting` (`9.*`)
- `Microsoft.Extensions.Http` (`9.*`)
- `Telegram.Bot` (`22.*`)

## GitHub Actions Setup

The workflow at `.github/workflows/telegram-bots.yml` runs both bots every **10 minutes** (`cron: "3,13,23,33,43,53 * * * *"`) and persists `hafez.json` and `artu.json` on a dedicated `state` branch.

1. Go to **Settings → Secrets and variables → Actions → New repository secret** and add:
   - `TELEGRAM_BOT_TOKEN` — Bot token from `@BotFather` (add the bot as an admin of both channels)
   - `HAFEZ_CHANNEL_ID` — Target channel for Hafez updates (e.g., `@HafezStudents`)
   - `ARTU_CHANNEL_ID` — Target channel for Shiraz University of Arts updates (e.g., `@HonarShirazStudents`)
2. Ensure **Settings → Actions → General → Workflow permissions** is set to **Read and write permissions** so the workflow can push updates to the `state` branch.
3. Update `Footer` and `UserAgent` in each project's `appsettings.json` as needed.
4. Open the **Actions** tab, select **Telegram bots**, and run **Run workflow** with `dry_run` checked (`true`) to preview detected posts without sending messages or saving state.
5. Run it with `dry_run` unchecked (`false`) to initialize the `state` branch. Because the workflow sets `Bot__InitialPostCount=0`, the initial live run records existing posts as seen without flooding your channels.

> **Note:** GitHub disables scheduled workflows on public repositories after 60 days without repository activity; re-enable the workflow in the **Actions** tab if paused.

## Running Locally

From either `HafezTelegramBot/` or `ShirazArtuTelegramBot/`:

```bash
dotnet user-secrets set "Bot:Token" "your-telegram-bot-token"
dotnet run -- --Bot:DryRun=true    # preview only (no Telegram token required)
dotnet run                         # run continuously using PollMinutes (default: 15)
```

For full per-project configuration options (custom selectors, proxy, Windows/Plesk hosting, and troubleshooting), see `HafezTelegramBot/README.md` and `ShirazArtuTelegramBot/README.md`.

## Key Environment Variables & Config (`Bot:*`)

| Setting | Env Variable | Default | Description |
| :--- | :--- | :--- | :--- |
| `Token` | `Bot__Token` | `""` | Telegram bot token from `@BotFather` |
| `ChannelId` | `Bot__ChannelId` | Project default | Target channel username or numeric chat ID |
| `DataFile` | `Bot__DataFile` | `posts.json` | Path to the JSON state file for seen URLs |
| `PollMinutes` | `Bot__PollMinutes` | `15` | Polling interval when running continuously |
| `InitialPostCount` | `Bot__InitialPostCount` | `3` (`0` in Actions) | Posts to send per source when state is empty |
| `RunOnce` | `Bot__RunOnce` | `false` (`true` in Actions) | Execute one cycle and exit |
| `DryRun` | `Bot__DryRun` | `false` | Log preview output without sending or saving |
| `TelegramProxy` | `Bot__TelegramProxy` | `""` | Optional proxy for Telegram API requests only |
| `TelegramApiBaseUrl` | `Bot__TelegramApiBaseUrl` | `""` | Optional custom Telegram Bot API base URL |
