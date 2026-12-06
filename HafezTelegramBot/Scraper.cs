using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

/// <summary>
/// Finds posts on a list page and fills in missing details from each post's own page.
/// Automatic mode needs no CSS selectors: it looks for links that carry a post id (like /Home/NewsPost/270),
/// works out which element is the "card" around each one, and reads the title, image and summary from it.
/// </summary>
public class Scraper(HttpClient http, ILogger<Scraper> log)
{
    // hafez.ac.ir post pages: /Home/NewsPost/270, /Home/NotificationPage/1434, /Home/SingleEvent/1122
    private const string DefaultLinkPattern = @"/home/(?:newspost|notificationpage|singleevent)/(\d+)";

    private static readonly Regex BadImage = new(
        @"logo|icon|avatar|sprite|banner|pixel|blank|loading|placeholder|\.svg(\?|$)|\.gif(\?|$)",
        RegexOptions.IgnoreCase);
    private static readonly Regex Thumb = new(@"-\d{2,4}x\d{2,4}\.(?:jpe?g|png|webp)(?:\?|$)|thumb", RegexOptions.IgnoreCase);
    private static readonly Regex CssUrl = new(@"url\(\s*['""]?([^'"")]+)['""]?\s*\)", RegexOptions.IgnoreCase);
    private static readonly Regex Spaces = new(@"\s+");
    private static readonly Regex ReadMore = new(@"^(ادامه|بیشتر|مشاهده|جزئیات|more|read)", RegexOptions.IgnoreCase);
    // CSS classes that differ from post to post and say nothing about the layout (WordPress adds many)
    private static readonly Regex ClassNoise = new(@"^(category|tag|post|has|status|format|type|first|last|odd|even|active|sticky|nth)", RegexOptions.IgnoreCase);
    private static readonly string[] ImageAttrs = { "data-src", "data-original", "data-lazy-src", "src" };

    // ------------------------------------------------------------------ list page

    /// <summary>Returns the posts found on the list page, in page order (newest first on most sites).</summary>
    public async Task<List<Post>> FetchAsync(SourceOptions s, CancellationToken ct)
    {
        var doc = await LoadAsync(s.Url, ct);
        var baseUri = new Uri(s.Url);
        return string.IsNullOrWhiteSpace(s.ItemSelector)
            ? AutoDetect(doc, baseUri, s)
            : FromSelectors(doc, baseUri, s);
    }

    private async Task<IDocument> LoadAsync(string url, CancellationToken ct)
    {
        var html = await http.GetStringAsync(url, ct);
        return await new HtmlParser().ParseDocumentAsync(html, ct);
    }

    private List<Post> AutoDetect(IDocument doc, Uri baseUri, SourceOptions s)
    {
        var pattern = new Regex(
            string.IsNullOrWhiteSpace(s.LinkPattern) ? DefaultLinkPattern : s.LinkPattern,
            RegexOptions.IgnoreCase);

        // 1. Every link that points at a post of this site (menus, sidebars and footers are ignored)
        var links = new List<(IElement Anchor, string Id, string Url)>();
        foreach (var a in doc.QuerySelectorAll("a[href]"))
        {
            if (IsPageChrome(a)) continue;
            var href = a.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(baseUri, href.Trim(), out var uri)) continue;
            if (!SameSite(uri, baseUri)) continue;

            string url;
            var m = pattern.Match(uri.AbsolutePath);
            if (m.Success)
            {
                url = StripQuery(uri.AbsoluteUri);                       // id in the path: /Home/NewsPost/263
            }
            else
            {
                m = pattern.Match(uri.Query);
                if (!m.Success) continue;                                  // id in the query: /?p=263
                url = $"{uri.GetLeftPart(UriPartial.Path)}?{m.Value.TrimStart('?', '&')}";
            }
            links.Add((a, m.Groups[1].Value, url));
        }
        if (links.Count == 0) return new List<Post>();

        var idOf = links.ToDictionary(l => l.Anchor, l => l.Id);

        // 2. A post can be linked several times (slider, list, ...). For every link find its "card":
        //    the biggest element around it that contains no other post.
        var candidates = links.GroupBy(l => l.Id)   // one group per post, in page order
            .Select(g => (Id: g.Key,
                          Url: g.First().Url,
                          Cards: g.Select(l => FindCard(l.Anchor, g.Key, idOf)).Distinct().ToList()))
            .ToList();

        // 3. If posts are also listed elsewhere (sidebar, "most visited"...), keep only the main list:
        //    the biggest group of look-alike cards decides where the main list is.
        var biggest = candidates
            .SelectMany(c => c.Cards.Select(card => (c.Id, Card: card)))
            .GroupBy(x => Signature(x.Card))
            .Select(g => g.GroupBy(x => x.Id).Select(x => x.First()).ToList())   // one card per post
            .OrderByDescending(l => l.Count)
            .First();

        IElement? region = null;
        if (biggest.Count >= 3 && biggest.Count < candidates.Count)
            region = CommonAncestor(biggest.Select(x => x.Card));

        // 4. Read title, image and summary from each post's card
        var posts = new List<Post>();
        foreach (var c in candidates)
        {
            var card = region == null ? c.Cards[0] : c.Cards.FirstOrDefault(x => region.Contains(x));
            if (card == null) continue;

            var title = FindTitle(card, c.Id, idOf);
            posts.Add(new Post(s.Name, c.Url, title, FindSummary(card, title), ImageFrom(card, baseUri), s.Hashtag));
        }
        return posts;
    }

    // Menus, sidebars, widgets and footers are not part of the list. A <header> counts as page chrome
    // unless it sits inside a post (WordPress puts the post title in <header class="entry-header">).
    private static bool IsPageChrome(IElement e)
    {
        if (e.Closest("nav, footer, aside, .widget, .widget-area, .sidebar, #sidebar, #secondary, .site-header, #masthead, .site-footer, .menu") != null)
            return true;
        var header = e.Closest("header");
        return header != null && header.ParentElement?.Closest("article, li, .post, .hentry") == null;
    }

    private static bool SameSite(Uri a, Uri b) =>
        string.Equals(NoWww(a.Host), NoWww(b.Host), StringComparison.OrdinalIgnoreCase);

    private static string NoWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    private static IElement FindCard(IElement start, string id, Dictionary<IElement, string> idOf)
    {
        var card = start;
        while (card.ParentElement is { } parent
               && parent.LocalName is not ("body" or "html" or "main" or "form")
               && !parent.QuerySelectorAll("a[href]").Any(a => idOf.TryGetValue(a, out var other) && other != id))
        {
            card = parent;
        }
        return card;
    }

    private static string Signature(IElement e) =>
        e.LocalName + "." + string.Join(".",
            e.ClassList.Where(c => !ClassNoise.IsMatch(c) && !c.Any(char.IsDigit)).OrderBy(c => c));

    private static IElement CommonAncestor(IEnumerable<IElement> elements)
    {
        IElement? common = null;
        foreach (var e in elements)
        {
            if (common == null) { common = e; continue; }
            var chain = new HashSet<IElement>(SelfAndAncestors(common));
            var cur = e;
            while (cur != null && !chain.Contains(cur)) cur = cur.ParentElement;
            common = cur ?? common;
        }
        return common!;
    }

    private static IEnumerable<IElement> SelfAndAncestors(IElement e)
    {
        for (var c = e; c != null; c = c.ParentElement) yield return c;
    }

    private static string FindTitle(IElement card, string id, Dictionary<IElement, string> idOf)
    {
        foreach (var h in card.QuerySelectorAll("h1,h2,h3,h4,h5,h6"))
        {
            var t = Clean(h.TextContent);
            if (t.Length >= 3) return t;
        }

        var fromLinks = card.QuerySelectorAll("a[href]")
            .Where(a => idOf.TryGetValue(a, out var other) && other == id)
            .Select(LinkText)
            .Where(t => t.Length >= 4 && !ReadMore.IsMatch(t))
            .OrderByDescending(t => t.Length)
            .FirstOrDefault();
        if (fromLinks != null) return fromLinks;

        return Clean(card.QuerySelector("img")?.GetAttribute("alt"));
    }

    private static string LinkText(IElement a)
    {
        var raw = a.GetAttribute("title");
        if (string.IsNullOrWhiteSpace(raw)) raw = a.TextContent;
        var all = Clean(raw);
        if (all.Length <= 160) return all;
        var firstLine = raw.Split('\n').Select(Clean).FirstOrDefault(l => l.Length > 3);
        return firstLine ?? all[..160];
    }

    private static string? FindSummary(IElement card, string title)
    {
        return card.QuerySelectorAll("p, [class*='summary'], [class*='desc'], [class*='lead'], [class*='excerpt']")
            .Select(e => Clean(e.TextContent))
            .Where(t => t.Length >= 30 && t != title
                        && (title.Length == 0 || !t.StartsWith(title, StringComparison.Ordinal)))
            .OrderByDescending(t => t.Length)
            .FirstOrDefault();
    }

    // Manual mode: the CSS selectors from appsettings.json decide everything
    private List<Post> FromSelectors(IDocument doc, Uri baseUri, SourceOptions s)
    {
        var posts = new List<Post>();
        foreach (var item in doc.QuerySelectorAll(s.ItemSelector!))
        {
            var linkEl = string.IsNullOrWhiteSpace(s.LinkSelector) ? item : item.QuerySelector(s.LinkSelector);
            var href = linkEl?.GetAttribute("href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(baseUri, href.Trim(), out var uri)) continue;

            var title = string.IsNullOrWhiteSpace(s.TitleSelector)
                ? Clean(linkEl!.TextContent)
                : Clean(item.QuerySelector(s.TitleSelector)?.TextContent);

            string? summary = null;
            if (!string.IsNullOrWhiteSpace(s.SummarySelector))
            {
                summary = Clean(item.QuerySelector(s.SummarySelector)?.TextContent);
                if (summary.Length == 0) summary = null;
            }

            IElement? imgScope = string.IsNullOrWhiteSpace(s.ImageSelector) ? item : item.QuerySelector(s.ImageSelector);
            var url = uri.AbsoluteUri;
            var cut = url.IndexOf('#');
            if (cut > 0) url = url[..cut];
            posts.Add(new Post(s.Name, url, title, summary, ImageFrom(imgScope, baseUri), s.Hashtag));
        }
        return posts;
    }

    // ------------------------------------------------------------------ single post page

    /// <summary>
    /// Opens the post's own page to fill in what the list page lacked (image, summary, title).
    /// Never throws: if the page can't be read, the post is returned unchanged.
    /// </summary>
    public async Task<Post> EnrichAsync(SourceOptions s, Post p, CancellationToken ct)
    {
        try
        {
            var doc = await LoadAsync(p.Url, ct);
            var baseUri = new Uri(p.Url);

            var title = p.Title;
            if (string.IsNullOrWhiteSpace(title))
                title = TextOf(doc, s.DetailTitleSelector) ?? Meta(doc, "og:title")
                        ?? TextOf(doc, "h1") ?? Clean(doc.Title);

            // Picture: the list picture, unless it's a small thumbnail and the post page has a better one
            string? image = null;
            if (!string.IsNullOrWhiteSpace(s.DetailImageSelector))
                image = ImageFrom(doc.QuerySelector(s.DetailImageSelector), baseUri);
            if (image == null)
            {
                var og = Abs(baseUri, Meta(doc, "og:image"));
                if (og != null && BadImage.IsMatch(og)) og = null;

                if (p.ImageUrl != null && !(Thumb.IsMatch(p.ImageUrl) && og != null))
                    image = p.ImageUrl;
                else
                    image = og ?? ContentImage(doc, baseUri);
            }

            var summary = p.Summary;
            if (string.IsNullOrWhiteSpace(summary))
                summary = TextOf(doc, s.DetailSummarySelector) ?? BodyParagraphs(doc) ?? Meta(doc, "og:description");

            return p with { Title = title, ImageUrl = image, Summary = summary };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Could not read the post page {Url}: {Message}", p.Url, ex.Message);
            return p;
        }
    }

    private static string? BodyParagraphs(IDocument doc)
    {
        foreach (var sel in new[] { ".entry-content p", ".post-content p", "article p", "main p",
                                    "[class*='content'] p", "[class*='news'] p", "[class*='post'] p", "[class*='detail'] p" })
        {
            var paragraphs = doc.QuerySelectorAll(sel)
                .Where(p => !IsPageChrome(p))
                .Select(p => Clean(p.TextContent))
                .Where(t => t.Length >= 40)
                .Take(4)
                .ToList();
            if (paragraphs.Count > 0) return string.Join("\n\n", paragraphs);
        }
        return null;
    }

    private static string? ContentImage(IDocument doc, Uri baseUri)
    {
        foreach (var sel in new[] { ".wp-post-image", ".attachment-post-thumbnail", ".post-thumbnail", ".entry-content",
                                    "article", "main", "[class*='content']", "[class*='news']", "[class*='post']", "[class*='detail']" })
        {
            foreach (var root in doc.QuerySelectorAll(sel))
            {
                if (IsPageChrome(root)) continue;
                var img = ImageFrom(root, baseUri);
                if (img != null) return img;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ helpers

    // First usable picture inside an element: <img> (including lazy-loaded) or a CSS background-image
    private static string? ImageFrom(IElement? scope, Uri baseUri)
    {
        if (scope == null) return null;

        var images = scope.LocalName == "img" ? new[] { scope } : scope.QuerySelectorAll("img").ToArray();
        foreach (var img in images)
        {
            var src = ImageSource(img);
            if (src == null || BadImage.IsMatch(src)) continue;
            if (IsTiny(img.GetAttribute("width")) || IsTiny(img.GetAttribute("height"))) continue;
            var abs = Abs(baseUri, src);
            if (abs != null) return abs;
        }

        foreach (var el in new[] { scope }.Concat(scope.QuerySelectorAll("[style*='url(']")))
        {
            var m = CssUrl.Match(el.GetAttribute("style") ?? "");
            if (!m.Success) continue;
            var abs = Abs(baseUri, m.Groups[1].Value);
            if (abs != null && !BadImage.IsMatch(abs)) return abs;
        }
        return null;
    }

    private static string? ImageSource(IElement img)
    {
        foreach (var name in ImageAttrs)
        {
            var v = img.GetAttribute(name);
            if (!string.IsNullOrWhiteSpace(v) && !v.StartsWith("data:")) return v;
        }
        var set = img.GetAttribute("data-srcset") ?? img.GetAttribute("srcset");
        if (!string.IsNullOrWhiteSpace(set))
            return set.Split(',')[0].Trim().Split(' ')[0];
        return null;
    }

    private static bool IsTiny(string? size) => int.TryParse(size, out var n) && n > 0 && n <= 64;

    private static string? Abs(Uri baseUri, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Uri.TryCreate(baseUri, value.Trim(), out var u) && u.Scheme is "http" or "https" ? u.AbsoluteUri : null;
    }

    private static string StripQuery(string url)
    {
        var cut = url.IndexOfAny(new[] { '?', '#' });
        return cut > 0 ? url[..cut] : url;
    }

    private static string? Meta(IDocument doc, string key)
    {
        var el = doc.QuerySelector($"meta[property='{key}']") ?? doc.QuerySelector($"meta[name='{key}']");
        var v = Clean(el?.GetAttribute("content"));
        return v.Length > 0 ? v : null;
    }

    private static string? TextOf(IDocument doc, string? selector)
    {
        if (string.IsNullOrWhiteSpace(selector)) return null;
        var v = Clean(doc.QuerySelector(selector)?.TextContent);
        return v.Length > 0 ? v : null;
    }

    private static string Clean(string? t) => Spaces.Replace(t ?? "", " ").Trim();
}
