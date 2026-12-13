namespace Zest.Markup.Tests

open System
open System.IO
open Xunit
open Zest.Markup
open Zest.Tests.TestSupport

module SeoAndFeedsTests =

    [<Fact>]
    let MetaTags_ContainTitleDescriptionAndCanonical () =
        let tags = Seo.metaTags "Hello" "Desc" "https://x/" "https://x/i.png" "Site"
        let joined = String.concat "\n" tags
        Assert.Contains("<title>Hello</title>", joined)
        Assert.Contains("name=\"description\" content=\"Desc\"", joined)
        Assert.Contains("rel=\"canonical\"", joined)

    [<Fact>]
    let OpenGraphTags_IncludeSecureImageUrl () =
        let tags = Seo.openGraphTags "T" "D" "https://x/" "https://x/i.png" "article"
        let joined = String.concat "\n" tags
        Assert.Contains("og:title", joined)
        Assert.Contains("og:image:secure_url", joined)

    [<Fact>]
    let TwitterCardTags_AreGenerated () =
        let tags = Seo.twitterCardTags "summary" "T" "D" "https://x/i.png" "@site"
        Assert.Contains("twitter:card", String.concat "\n" tags)

    [<Fact>]
    let RssXml_EscapesTextAndUsesHttpsLinks () =
        let item: Feeds.FeedItem = { url = "/a"; title = "A & B"; date = "2026-08-02"; description = "<d>" }
        let items = [| item |]
        let xml = Feeds.rssXml "/feed.xml" "en" "Site" "https://x/" "Desc" items
        Assert.Contains("<rss version=\"2.0\"", xml)
        Assert.Contains("A &amp; B", xml)
        Assert.Contains("https://x/feed.xml", xml)

    [<Fact>]
    let RssXml_EmitsLfOnly () =
        let item: Feeds.FeedItem = { url = "/a"; title = "A"; date = "2026-08-02"; description = "d" }
        let xml = Feeds.rssXml "/feed.xml" "en" "Site" "https://x/" "Desc" [| item |]
        Assert.Contains("<channel>\n", xml)
        Assert.DoesNotContain("\r", xml)

    [<Fact>]
    let RssXml_AbsoluteUpstreamUrl_IsRebasedOntoSite () =
        let item: Feeds.FeedItem = { url = "https://legacy.example/p/hello?x=1"; title = "T"; date = "2026-08-02"; description = "d" }
        let xml = Feeds.rssXml "/rss.xml" "en" "Site" "https://zest.example" "Desc" [| item |]
        Assert.Contains("<link>https://zest.example/p/hello?x=1</link>", xml)
        Assert.DoesNotContain("legacy.example", xml)

    [<Fact>]
    let AtomXml_AbsoluteUpstreamUrl_IsRebasedOntoSite () =
        let item: Feeds.FeedItem = { url = "https://legacy.example/p/hello"; title = "T"; date = "2026-08-02"; description = "d" }
        let xml = Feeds.atomXml "/atom.xml" "en" "Site" "https://zest.example" "Desc" "A" [| item |]
        Assert.Contains("href=\"https://zest.example/p/hello\"", xml)
        Assert.DoesNotContain("legacy.example", xml)

    [<Fact>]
    let SitemapXml_AbsoluteUpstreamUrl_IsRebasedOntoSite () =
        let item: Feeds.SitemapItem = { url = "https://legacy.example/p/hello"; date = "2026-08-02"; priority = 0.5 }
        let xml = Feeds.sitemapXml "https://zest.example" [| item |]
        Assert.Contains("<loc>https://zest.example/p/hello</loc>", xml)
        Assert.DoesNotContain("legacy.example", xml)

    [<Fact>]
    let SitemapXml_ContainsUrlAndPriority () =
        let item: Feeds.SitemapItem = { url = "/a"; date = "2026-08-02"; priority = 0.8 }
        let items = [| item |]
        let xml = Feeds.sitemapXml "https://x" items
        Assert.Contains("<loc>https://x/a</loc>", xml)
        Assert.Contains("0.8", xml)
