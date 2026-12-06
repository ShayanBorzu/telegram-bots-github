# HafezTelegramBot

Watches three pages of hafez.ac.ir (news, notifications, events) and posts every new post to a Telegram
channel: picture, formatted title, summary in a quote block, hashtag, and a glass "ادامه مطلب" button that
opens the post.

Requires the .NET 9 SDK (9.0.19 or newer).

| Category | List page | Post pages look like |
|---|---|---|
| news | https://hafez.ac.ir/Home/News | /Home/NewsPost/270 |
| notifications (اطلاعیه‌ها) | https://hafez.ac.ir/Home/Notification | /Home/NotificationPage/1434 |
| events | https://hafez.ac.ir/Home/Events | /Home/SingleEvent/1122 |

## Quick start

1. Create a bot with @BotFather (`/newbot`) and copy the token.
2. Add the bot to your channel as an administrator with the "Post Messages" permission.
3. In this folder, store the token:
   `dotnet user-secrets set "Bot:Token" "123456:YOUR_TOKEN"`
4. Open `appsettings.json` and set `ChannelId` (`@yourchannel`, or the numeric `-100...` id for a private
   channel) and `Footer`. In the `UserAgent` line, put your contact email.
5. Check what the bot finds, without sending anything:
   `dotnet run -- --Bot:DryRun=true`
   It lists every post it found on the three pages and prints the exact message it would send for the latest few.
6. If the preview looks right, run it for real: `dotnet run`
   On an empty database it posts the latest 3 posts of each category, then checks every 15 minutes.

## How posts are found

Each category has its own `LinkPattern` (a regex for its post links, for example `/home/newspost/(\d+)`), so a
"latest news" box on the events page can never leak news into the events channel. The bot looks for those links
on the list page, finds the block around each one, and reads the title, picture and summary from it. For new
posts it also opens the post's own page to get a better picture or a missing summary.

If the preview shows wrong or missing details, tune the source in `appsettings.json`:

| Setting (per source) | Use it when |
|---|---|
| `LinkPattern` | post links don't match. A regex, group 1 = the id |
| `ItemSelector` + `TitleSelector`, `LinkSelector`, `ImageSelector`, `SummarySelector` | you want to choose elements yourself (CSS selectors, relative to each item) |
| `DetailImageSelector`, `DetailSummarySelector`, `DetailTitleSelector` | the post page has the picture/summary in a spot the bot misses |

## Other settings

| Setting | Meaning |
|---|---|
| `Bot:PollMinutes` | how often to check (default 15) |
| `Bot:InitialPostCount` | on an empty database, how many latest posts per category to post (0 = none) |
| `Bot:TelegramProxy` | e.g. `socks5://127.0.0.1:1080`. Only Telegram traffic uses it |
| `Bot:TelegramApiBaseUrl` | address of a Telegram API relay, for networks where Telegram is blocked |
| `Bot:RunOnce` | one check, then exit (for scheduled tasks) |
| `Bot:DataFile` | where `posts.json` (the list of already-posted links) is kept |
| `ChannelId`, `Footer` on a source | send that category to another channel / with another footer line |

## Look of the messages

Per source: `Emoji`, `Label`, `Hashtag`, and `LinkEmoji` + `LinkText` (the glass button under each message).
`Footer` is shared. The gap before the hashtag is the `HashtagGap` constant at the top of `TelegramPoster.cs`.
To add a category, copy a source block and give it a new `Name`, `Url` and `LinkPattern`.

## Running it on Windows hosting (Plesk)

The bot can run next to a website as a scheduled task: Plesk starts it every 15 minutes, it does one check and exits.

1. Publish for Windows (works from a Mac too):
   `dotnet publish -c Release -r win-x64 --self-contained true -o publish`
2. In `publish/`, copy `appsettings.Production.example.json` to `appsettings.Production.json` and fill in the token
   and channel. (It sets `"RunOnce": true`.)
3. Upload the whole `publish` folder to a folder OUTSIDE the website, e.g. `E:\vhosts\yourdomain\hafezbot\`.
4. Plesk, then Websites & Domains, then your domain, then Scheduled Tasks, then Add Task:
   type "Run a command", command `E:\vhosts\yourdomain\hafezbot\HafezTelegramBot.exe`, every 15 minutes, notifications off.
5. Click "Run Now" and read `hafezbot\logs\bot-<date>.log`.

`Cannot reach Telegram` in the log means the server can't connect to Telegram: use `TelegramProxy`
or `TelegramApiBaseUrl` (a relay outside the blocked network).

## Troubleshooting

* `no posts found` - open the page URL in a browser, check it really lists posts, then see "How posts are found".
* `401 Unauthorized` - wrong token. `400 chat not found` / `403` - wrong ChannelId, or the bot isn't a channel admin.
* Posts without pictures - run the dry run and look at the `Image:` line, then set `ImageSelector` or `DetailImageSelector`.
* Telegram unreachable - set `TelegramProxy` or `TelegramApiBaseUrl`.
* Old `posts.json` from the previous Hafez layout: delete it, the post addresses changed.
