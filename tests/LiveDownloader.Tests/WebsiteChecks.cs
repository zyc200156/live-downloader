using System.Text;
using LiveDownloader.App;
using LiveDownloader.Core.Accounts;

namespace LiveDownloader.Tests;

internal static partial class WebsiteChecks
{
    private const string Header = AccountChecks.FileHeader;

    private static string Row(string domain, string expiry = "0") =>
        $".{domain}\tTRUE\t/\tTRUE\t{expiry}\tFake\t{AccountChecks.Dummy}\n";

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException e)
        {
            Assert.True(!e.Message.Contains(AccountChecks.Dummy), "errors have no field values");
            return;
        }
        throw new InvalidOperationException("unexpectedly accepted account");
    }

    internal static async Task RunAsync(string root, string? snapshots)
    {
        foreach (var (host, expected) in new (string, string)[]
        {
            ("Live.Twitch.TV", "twitch.tv"), ("douyu.com", "douyu.com"), ("www.huya.com", "huya.com"),
            ("www.tiktok.com", "tiktok.com"), ("live.nicovideo.jp", "nicovideo.jp"), ("news.example.co.uk", "example.co.uk"),
            ("one.github.io", "one.github.io"), ("a.city.kawasaki.jp", "city.kawasaki.jp"), ("x.www.ck", "www.ck"),
            ("a.b.ck", "a.b.ck"), ("例子.中国", "xn--fsqu00a.xn--fiqs8s"), ("notyoutube.com", "notyoutube.com")
        })
        {
            var account = AccountImport.FromText(Header + Row(host));
            Assert.True(account.Site == AccountSite.Website && account.Platform.Contains(expected) &&
                account.Data.SiteKey == expected && account.Review?.Accepted == 1, "single site " + host);
        }
        foreach (string host in new[] { "com", "co.uk", "github.io", "b.ck", "a.kawasaki.jp", "localhost",
            "127.0.0.1", "[::1]", "twitch.tv.invalid", "example.test", "xn--.com", "a_aa.tv", "a-.com",
            "a.tv.", ".a.tv", "x..tv", "x.tv:443", "bad@x.tv", new string('x', 64) + ".com" })
            Reject(() => AccountImport.FromText(Header + Row(host)));
        Reject(() => AccountImport.FromText(Header + Row("one.github.io") + Row("two.github.io")));
        Reject(() => AccountImport.FromText(Header + Row("a.co.uk", "1") + Row("b.co.uk")));
        Reject(() => AccountImport.FromText(Header + Row("huya.com") + Row("douyu.com", "1")));
        Reject(() => SiteCookies.Parse(AccountSite.Website, Encoding.UTF8.GetBytes(Header + Row("douyin.com"))));
        Console.WriteLine("PASS website inference with IDN, wildcard and exception rules, shared domains and expired cross-site rows");

        var folder = Path.Combine(root, "single-site");
        var file = Path.Combine(root, "test-site.json");
        File.WriteAllText(file, """
            [{"domain":".twitch.tv","name":"Fake","path":"/","value":"synthetic","hostOnly":false,"session":true},
             {"domain":"www.twitch.tv","name":"Here","path":"/room","value":"local","hostOnly":true,"session":true}]
            """);
        using var store = new AccountStore(folder, new WindowsAccountProtection());
        var twitch = store.Import(AccountImport.FromFile(file), true);
        store.Load();
        var saved = store.Items.Single();
        Assert.True(saved.ToString() == "Twitch · twitch.tv" && saved.Remembered && twitch.Revoked, "encrypted restart");
        var link = new Uri("https://www.twitch.tv/room/1");
        Assert.True(saved.Accepts(link) && saved.Read()!.ForRequest(link, link) == "Here=local; Fake=synthetic" &&
            saved.Read()!.ForRequest(link, new("https://m.twitch.tv/room")) == "Fake=synthetic", "original scope retained");
        foreach (var url in new[] { "https://bad-twitch.tv/", "https://www.twitch.tv.example.org/", "http://twitch.tv/",
            "https://twitch.tv:444/", "https://other@twitch.tv/", "https://douyu.com/", "https://example.com/" })
        {
            var other = new Uri(url);
            Assert.True(!saved.Accepts(other) && saved.Read()!.ForRequest(link, other) == null &&
                saved.Read()!.ForRequest(other, link) == null, "account scope retained");
        }
        Reject(() => store.Import(AccountImport.FromText(Header + Row("douyu.com")), false, saved));
        Assert.True(saved.Available && store.Items.Single() == saved, "cross-site replacement is atomic");
        var replacement = store.Import(AccountImport.FromText(Header + Row("twitch.tv")), false, saved);
        Assert.True(replacement.Available && !replacement.Remembered && saved.Revoked, "matching replacement");
        Console.WriteLine("PASS website JSON file, protected restore, host-only path, port, origin and replacement checks");
        await CardsAsync(root, snapshots);
    }
}
