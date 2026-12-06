using System.Net;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

public class TelegramPoster
{
    // Blank space before the hashtag. The middle line holds an invisible character (Braille blank),
    // because Telegram collapses plain empty lines. Add or remove "\u2800\n" pairs to change the gap.
    private const string HashtagGap = "\n\n\u2800\n";

    private const int MaxPhotoBytes = 10_000_000; // Telegram's limit for photos

    private readonly BotOptions _opts;
    private readonly HttpClient _http;       // used to download pictures from the site
    private readonly ILogger<TelegramPoster> _log;
    private readonly Lazy<TelegramBotClient> _bot;

    public TelegramPoster(IOptions<BotOptions> opts, HttpClient http, ILogger<TelegramPoster> log)
    {
        _opts = opts.Value;
        _http = http;
        _log = log;

        // Created on first use, so a dry run works without a token
        _bot = new Lazy<TelegramBotClient>(() => CreateClient(_opts));
    }

    private static TelegramBotClient CreateClient(BotOptions o)
    {
        HttpClient? api = null;
        if (!string.IsNullOrWhiteSpace(o.TelegramProxy))
        {
            // Only Telegram traffic goes through the proxy; the website is fetched directly
            api = new HttpClient(new SocketsHttpHandler
            {
                Proxy = new WebProxy(o.TelegramProxy),
                UseProxy = true,
                ConnectTimeout = TimeSpan.FromSeconds(30)
            })
            { Timeout = TimeSpan.FromSeconds(100) };
        }
        var options = string.IsNullOrWhiteSpace(o.TelegramApiBaseUrl)
            ? new TelegramBotClientOptions(o.Token)
            : new TelegramBotClientOptions(o.Token, o.TelegramApiBaseUrl.TrimEnd('/'));
        return new TelegramBotClient(options, api);
    }

    /// <summary>Checks the token and that Telegram is reachable. Returns the bot's username.</summary>
    public async Task<string> CheckAsync(CancellationToken ct)
    {
        var me = await _bot.Value.GetMe(ct);
        return me.Username ?? me.FirstName;
    }

    public async Task PostAsync(Post p, CancellationToken ct)
    {
        var chat = ChatFor(p);
        var keyboard = Keyboard(p);

        if (p.ImageUrl is not null)
        {
            try
            {
                // Download it ourselves so Telegram doesn't need to reach the site
                var bytes = await _http.GetByteArrayAsync(p.ImageUrl, ct);
                if (bytes.Length is > 0 and <= MaxPhotoBytes)
                {
                    using var ms = new MemoryStream(bytes);
                    await _bot.Value.SendPhoto(chat, InputFile.FromStream(ms, "image.jpg"),
                        caption: Render(p, 1024), parseMode: ParseMode.Html,
                        replyMarkup: keyboard, cancellationToken: ct);
                    return;
                }
                _log.LogWarning("Image empty or too large for {Url}, sending text only", p.Url);
            }
            catch (Exception ex) when ((ex is HttpRequestException or ApiRequestException or TaskCanceledException)
                                       && !ct.IsCancellationRequested)
            {
                _log.LogWarning("Photo failed for {Url} ({Message}), sending text only", p.Url, ex.Message);
            }
        }

        await _bot.Value.SendMessage(chat, Render(p, 4096), parseMode: ParseMode.Html,
            linkPreviewOptions: new LinkPreviewOptions { IsDisabled = true },
            replyMarkup: keyboard, cancellationToken: ct);
    }

    // The channel for this category: its own ChannelId if set, otherwise the shared one
    private ChatId ChatFor(Post p)
    {
        var id = SourceOf(p).ChannelId;
        if (string.IsNullOrWhiteSpace(id)) id = _opts.ChannelId;
        return long.TryParse(id, out var n) ? new ChatId(n) : new ChatId(id);
    }

    // The glass button under the message
    private InlineKeyboardMarkup Keyboard(Post p) =>
        new(InlineKeyboardButton.WithUrl(ButtonText(p), p.Url));

    public string ButtonText(Post p)
    {
        var src = SourceOf(p);
        return $"{src.LinkEmoji} {src.LinkText}".Trim();
    }

    /// <summary>The exact Telegram HTML for a post. Photo captions max out at 1024 chars, text messages at 4096.</summary>
    public string Render(Post p, int limit)
    {
        var src = SourceOf(p);

        // Top: category header + title
        var header = string.IsNullOrWhiteSpace(src.Label)
            ? src.Emoji
            : $"{src.Emoji} <b>{E(src.Label)}</b>";
        var before = $"{header}\n\n<b>{E(p.Title)}</b>";

        // Bottom: hashtag + channel footer, set apart by extra space
        var footer = string.IsNullOrWhiteSpace(src.Footer) ? _opts.Footer : src.Footer;
        var tags = string.Join("\n",
            new[] { src.Hashtag, footer }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => E(x!)));
        var after = tags.Length > 0 ? HashtagGap + tags : "";

        // Middle: summary as a quote block, trimmed to whatever room is left
        var room = limit - before.Length - after.Length - 2 - "<blockquote expandable></blockquote>".Length - 40;
        var quote = "";
        if (!string.IsNullOrWhiteSpace(p.Summary) && p.Summary != p.Title && room > 30)
        {
            var s = p.Summary;
            if (s.Length > room)
            {
                s = s[..room];
                if (char.IsHighSurrogate(s[^1])) s = s[..^1]; // don't cut an emoji in half
                s = s.TrimEnd() + "…";
            }
            quote = $"\n\n<blockquote expandable>{E(s)}</blockquote>";
        }

        return $"{before}{quote}{after}";
    }

    private SourceOptions SourceOf(Post p) =>
        _opts.Sources.FirstOrDefault(s => s.Name == p.Source) ?? new SourceOptions();

    private static string E(string s) => WebUtility.HtmlEncode(s);
}
