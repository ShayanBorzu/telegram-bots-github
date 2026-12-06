using Microsoft.Extensions.Options;
using Telegram.Bot.Exceptions;

public class Worker(IOptions<BotOptions> opts, Scraper scraper, JsonPostStore store, TelegramPoster poster,
                    IHostApplicationLifetime lifetime, ILogger<Worker> log) : BackgroundService
{
    private const int MaxAttempts = 5;
    private readonly Dictionary<string, int> _failures = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var o = opts.Value;
        var once = o.DryRun || o.RunOnce; // one pass, then exit (dry run, or started by a scheduler)

        if (o.Sources.Count == 0)
        {
            log.LogCritical("No sources configured (Bot:Sources in appsettings.json)");
            lifetime.StopApplication();
            return;
        }

        if (o.DryRun)
        {
            log.LogWarning("DRY RUN: nothing will be posted to Telegram or saved");
        }
        else if (string.IsNullOrWhiteSpace(o.Token)
                 || o.Sources.Any(s => string.IsNullOrWhiteSpace(s.ChannelId) && string.IsNullOrWhiteSpace(o.ChannelId)))
        {
            log.LogCritical("Bot:Token and a channel (Bot:ChannelId, or ChannelId on every source) must be set (see README.md)");
            lifetime.StopApplication();
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, o.PollMinutes)));
        try
        {
            if (!o.DryRun)
            {
                try
                {
                    log.LogInformation("Connected to Telegram as @{Bot}", await poster.CheckAsync(ct));
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogError("Cannot reach Telegram: {Message}. Check Bot:Token, and set Bot:TelegramProxy or " +
                                 "Bot:TelegramApiBaseUrl if Telegram is blocked on this network", ex.Message);
                    if (once)
                    {
                        lifetime.StopApplication();
                        return;
                    }
                }
            }

            do
            {
                foreach (var source in o.Sources)
                    await RunSourceAsync(source, ct);

                if (once)
                {
                    lifetime.StopApplication();
                    return;
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    private async Task RunSourceAsync(SourceOptions source, CancellationToken ct)
    {
        try
        {
            var posts = await scraper.FetchAsync(source, ct); // page order, newest first
            if (posts.Count == 0)
            {
                log.LogWarning("{Source}: no posts found on {Url}. If the page really has posts, " +
                               "set LinkPattern or the selectors for this source (see README.md)", source.Name, source.Url);
                return;
            }

            if (opts.Value.DryRun)
            {
                await PreviewAsync(source, posts, ct);
                return;
            }

            // Empty database for this category: post the latest N, just remember the older ones
            if (!store.HasSource(source.Name))
            {
                var initial = Math.Clamp(opts.Value.InitialPostCount, 0, posts.Count);
                store.MarkMany(source.Name, posts.Skip(initial).Select(p => p.Url));
                log.LogInformation("{Source}: empty database, posting the latest {Initial} of {Total} posts",
                    source.Name, initial, posts.Count);
            }

            // Everything on the page we haven't posted yet, oldest first
            var fresh = posts.Where(p => !store.Seen(source.Name, p.Url)).Reverse().ToList();
            if (fresh.Count == 0) return;

            log.LogInformation("{Source}: {Count} new post(s)", source.Name, fresh.Count);

            foreach (var item in fresh)
            {
                try
                {
                    var post = await scraper.EnrichAsync(source, item, ct); // fills in image/summary from the post page
                    if (string.IsNullOrWhiteSpace(post.Title))
                        throw new InvalidOperationException("could not determine the post title");

                    await PostWithRetryAsync(post, ct);
                    store.Mark(source.Name, item.Url); // saved after every post, so a crash loses nothing
                    _failures.Remove(item.Url);
                    log.LogInformation("{Source}: posted {Title}", source.Name, post.Title);
                    await Task.Delay(TimeSpan.FromSeconds(4), ct); // Telegram channel rate limit
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    var n = _failures.GetValueOrDefault(item.Url) + 1;
                    _failures[item.Url] = n;

                    if (n >= MaxAttempts)
                    {
                        store.Mark(source.Name, item.Url); // don't retry forever
                        _failures.Remove(item.Url);
                        log.LogError(ex, "{Source}: giving up on {Url} after {N} attempts", source.Name, item.Url, n);
                    }
                    else
                    {
                        log.LogWarning(ex, "{Source}: failed to post {Url} (attempt {N}), will retry next cycle",
                            source.Name, item.Url, n);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            log.LogError(ex, "{Source} failed", source.Name);
        }
    }

    // Dry run: show what was found and exactly what would be sent
    private async Task PreviewAsync(SourceOptions source, List<Post> posts, CancellationToken ct)
    {
        log.LogInformation("{Source}: found {Count} posts on the list page (newest first):", source.Name, posts.Count);
        foreach (var p in posts)
            log.LogInformation("   {Url}   {Title}", p.Url, p.Title);

        foreach (var item in posts.Take(Math.Max(1, opts.Value.InitialPostCount)))
        {
            var p = await scraper.EnrichAsync(source, item, ct);
            log.LogInformation(
                "\n----- PREVIEW ({Source}) -----\nURL:     {Url}\nTitle:   {Title}\nImage:   {Image}\nSummary: {Summary}\n\nTelegram message:\n{Html}\n\nButton:  {Button}\n",
                source.Name, p.Url, p.Title, p.ImageUrl ?? "(none)", p.Summary ?? "(none)", poster.Render(p, p.ImageUrl is null ? 4096 : 1024), poster.ButtonText(p));
        }
    }

    // If Telegram says "slow down" (429), wait as long as it asks and try once more
    private async Task PostWithRetryAsync(Post p, CancellationToken ct)
    {
        try
        {
            await poster.PostAsync(p, ct);
        }
        catch (ApiRequestException ex) when (ex.Parameters?.RetryAfter is int seconds)
        {
            log.LogWarning("Rate limited, waiting {Seconds}s", seconds);
            await Task.Delay(TimeSpan.FromSeconds(seconds + 1), ct);
            await poster.PostAsync(p, ct);
        }
    }
}
