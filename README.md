# Telegram bots (Hafez + Shiraz Artu) on GitHub Actions

GitHub runs both bots every 15 minutes for free (public repository). There is no server to look after.

```
.github/workflows/telegram-bots.yml   the schedule
HafezTelegramBot/                     bot for hafez.ac.ir
ShirazArtuTelegramBot/                bot for shirazartu.ac.ir
```

## Set up

1. Create a new **public** GitHub repository and push the contents of this folder to it.
   (Private repositories only get about 2,000 free minutes a month, which is not enough for a 15-minute schedule.
   The bot token and channel ids are kept in Secrets, so a public repository does not expose them.)
2. Repository, Settings, Secrets and variables, Actions, New repository secret. Add three secrets:
   * `TELEGRAM_BOT_TOKEN`: the token from @BotFather
   * `HAFEZ_CHANNEL_ID`: channel for the Hafez bot, `@channelname` or the numeric `-100...` id
   * `ARTU_CHANNEL_ID`: channel for the Shiraz Artu bot (can be the same channel)
3. Make the bot an administrator of both channels, with the "Post Messages" permission.
4. In each project's `appsettings.json`, set `Footer` (the line shown on every post) and put your email in `UserAgent`.
5. Actions tab, "Telegram bots", "Run workflow". Leave **dry_run** ticked. Open the run and read the log of
   the "Hafez bot" and "Shiraz Artu bot" steps: they list every post found on each page and show the exact message
   that would be posted.
6. If the previews look right, run the workflow again with **dry_run** unticked. It posts the latest 3 posts of
   each category and saves what it posted. After that the schedule takes over.

## Good to know

* GitHub does not start scheduled runs at the exact minute, delays of a few minutes are normal.
* The list of already-posted links is kept on a branch called `state` (files `hafez.json` and `artu.json`).
  Deleting a file there makes that bot treat its category as empty and post the latest 3 again.
* In a public repository GitHub switches scheduled workflows off after 60 days without repository activity.
  If that ever happens, open the Actions tab and click "Enable workflow".
* To pause everything: Actions tab, "Telegram bots", "..." menu, "Disable workflow".
