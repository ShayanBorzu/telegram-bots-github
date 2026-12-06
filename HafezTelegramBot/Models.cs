public class BotOptions
{
    public string Token { get; set; } = "";
    public string ChannelId { get; set; } = "";
    public string? Footer { get; set; }                 // bottom line of every post, e.g. "📢 @your_channel"
    public int PollMinutes { get; set; } = 15;
    public int InitialPostCount { get; set; } = 3;      // on an empty database, post this many latest posts per category
    public bool DryRun { get; set; }                    // print what would be posted, send nothing, save nothing
    public bool RunOnce { get; set; }                   // one check, then exit. For a scheduled task (Plesk, cron)
    public string? TelegramProxy { get; set; }          // e.g. "socks5://127.0.0.1:1080" or "http://host:port"
    public string? TelegramApiBaseUrl { get; set; }     // address of a Telegram API relay, replaces https://api.telegram.org
    public string UserAgent { get; set; } = "Mozilla/5.0 (compatible; HafezChannelBot/1.0)";
    public string? DataFile { get; set; }               // where posts.json lives (default: project folder)
    public List<SourceOptions> Sources { get; set; } = new();
}

public class SourceOptions
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? ChannelId { get; set; }              // post this category to a different channel than Bot:ChannelId
    public string? Footer { get; set; }                 // footer line for this category (overrides Bot:Footer)

    // How posts are found. Leave all of these empty for automatic detection (recommended).
    public string? LinkPattern { get; set; }            // regex, group 1 = post id. Default: /home/(newspost|notificationpage|singleevent)/(\d+)
    public string? ItemSelector { get; set; }           // manual mode: one element per post on the list page
    public string? TitleSelector { get; set; }
    public string? LinkSelector { get; set; }
    public string? ImageSelector { get; set; }
    public string? SummarySelector { get; set; }

    // Optional overrides for the single-post page (used to fill in a missing image/summary/title)
    public string? DetailTitleSelector { get; set; }
    public string? DetailImageSelector { get; set; }
    public string? DetailSummarySelector { get; set; }

    // Telegram look, per category
    public string Emoji { get; set; } = "📰";
    public string? Label { get; set; }
    public string LinkEmoji { get; set; } = "🔗";                 // emoji on the button under the message
    public string LinkText { get; set; } = "ادامه مطلب";           // text on the button under the message
    public string? Hashtag { get; set; }
}

public record Post(string Source, string Url, string Title, string? Summary, string? ImageUrl, string? Hashtag);
