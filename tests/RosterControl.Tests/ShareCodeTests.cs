using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>Share codes: the code itself, the encryption around a share, and the client for the Worker.</summary>
public class ShareCodeTests
{
    [Test]
    public void Codes_are_8_characters_without_look_alikes()
    {
        var codes = Enumerable.Range(0, 500).Select(_ => ShareCode.Generate()).ToList();
        Assert.That(codes, Has.All.Length.EqualTo(8));
        Assert.That(string.Concat(codes), Does.Not.Match("[01ILO]"));
        Assert.That(codes.Distinct().Count(), Is.EqualTo(500));
        Assert.That(ShareCode.Format("K7QM4XPA"), Is.EqualTo("K7QM-4XPA"));
        Assert.That(ShareCode.Link("K7QM4XPA"), Is.EqualTo("rostercontrol://share/K7QM4XPA"));
    }

    [TestCase("K7QM-4XPA", "K7QM4XPA")]
    [TestCase(" k7qm 4xpa ", "K7QM4XPA")]
    [TestCase("rostercontrol://share/K7QM4XPA", "K7QM4XPA")]
    [TestCase("K7QM-4XP", null)]
    [TestCase("K7QM-4XPAB", null)]
    [TestCase("K7QM-4XP0", null)]
    [TestCase("", null)]
    public void Typed_and_scanned_codes_are_normalized(string input, string? expected) =>
        Assert.That(ShareCode.Normalize(input), Is.EqualTo(expected));

    [Test]
    public void A_share_opens_only_with_its_code_and_unchanged()
    {
        var code = ShareCode.Generate();
        var content = "{\"name\":\"Mid pool\"," + string.Concat(Enumerable.Repeat("\"x\":1,", 2000)) + "\"y\":2}";
        var data = ShareCode.Seal(code, ShareCode.RosterKind, content, "1.13.0");
        Assert.That(data.Length, Is.LessThan(content.Length / 4), "compressed");
        Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(data)), Does.Not.Contain("Mid pool"), "encrypted");
        Assert.That(ShareCode.Open(code, data), Is.EqualTo((ShareCode.RosterKind, content, (string?)"1.13.0")));

        var other = code[..7] + (code[7] == 'A' ? 'B' : 'A');
        Assert.Throws<InvalidDataException>(() => ShareCode.Open(other, data), "another code");
        var bytes = Convert.FromBase64String(data);
        bytes[30] ^= 1;
        Assert.Throws<InvalidDataException>(() => ShareCode.Open(code, Convert.ToBase64String(bytes)), "changed");
        Assert.Throws<InvalidDataException>(() => ShareCode.Open(code, "not base64!"));
    }

    [Test]
    public void The_server_gets_a_hash_of_the_code_not_the_code()
    {
        var id = ShareCode.Id("K7QM4XPA");
        Assert.That(id, Does.Match("^[0-9a-f]{64}$"));
        Assert.That(id, Is.EqualTo(ShareCode.Id("K7QM4XPA")));
        Assert.That(id, Is.Not.EqualTo(ShareCode.Id("K7QM4XPB")));
        Assert.That(id, Does.Not.Contain("k7qm"));
    }

    [Test]
    public async Task The_client_uploads_and_claims_and_explains_failures()
    {
        var requests = new List<(string Path, string Body)>();
        HttpStatusCode claimStatus = HttpStatusCode.OK;
        var handler = new StubHandler(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            requests.Add((request.RequestUri!.AbsolutePath, body));
            return request.RequestUri.AbsolutePath switch
            {
                "/v1/share" when body.Contains("\"taken\"") => Reply(HttpStatusCode.Conflict, "{\"error\":\"That code is in use.\"}"),
                "/v1/share" => Reply(HttpStatusCode.Created, "{\"expiresAt\":\"2026-12-05T12:30:00.000Z\"}"),
                "/v1/share/claim" when claimStatus == HttpStatusCode.OK => Reply(HttpStatusCode.OK, "{\"data\":\"eA==\"}"),
                _ => Reply(claimStatus, claimStatus == HttpStatusCode.TooManyRequests
                    ? "{\"error\":\"Too many tries. Wait a few minutes and try again.\"}" : "{\"error\":\"gone\"}"),
            };
        });
        var client = new ShareCodeClient(new HttpClient(handler), NullLogger<ShareCodeClient>.Instance, "https://worker.test");

        Assert.That(await client.UploadAsync("abc", "eA=="), Is.EqualTo(DateTimeOffset.Parse("2026-12-05T12:30:00Z")));
        Assert.That(requests[0], Is.EqualTo(("/v1/share", "{\"id\":\"abc\",\"data\":\"eA==\"}")));
        Assert.That((await Fails(() => client.UploadAsync("taken", "eA=="))).IdTaken, Is.True);

        Assert.That(await client.ClaimAsync("abc"), Is.EqualTo("eA=="));
        claimStatus = HttpStatusCode.NotFound;
        Assert.That((await Fails(() => client.ClaimAsync("abc"))).Message, Does.Contain("expired or was already used"));
        claimStatus = HttpStatusCode.TooManyRequests;
        Assert.That((await Fails(() => client.ClaimAsync("abc"))).Message, Does.StartWith("Too many tries"));

        var offline = new ShareCodeClient(new HttpClient(new StubHandler(_ => throw new HttpRequestException("no network"))), NullLogger<ShareCodeClient>.Instance, "https://worker.test");
        Assert.That((await Fails(() => offline.ClaimAsync("abc"))).Message, Does.StartWith("Couldn't reach the share service"));
    }

    private static async Task<ShareCodeException> Fails(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ShareCodeException ex)
        {
            return ex;
        }
        Assert.Fail("Expected a ShareCodeException");
        return null!;
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}

/// <summary>The feedback client: what it posts, and what it says when the Worker refuses.</summary>
public class FeedbackClientTests
{
    [Test]
    public async Task Feedback_is_posted_and_errors_are_explained()
    {
        string? posted = null;
        var status = HttpStatusCode.Created;
        var handler = new Stub(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            return status == HttpStatusCode.Created
                ? new HttpResponseMessage(status) { Content = new StringContent("{\"issue\":42,\"url\":\"https://github.com/x/y/issues/42\"}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(status) { Content = new StringContent("{\"error\":\"That's a lot of feedback at once. Try again in an hour.\"}", Encoding.UTF8, "application/json") };
        });
        var client = new FeedbackClient(new HttpClient(handler), NullLogger<FeedbackClient>.Instance, "https://worker.test");
        var report = new FeedbackReport("bug", "T", "B", "  ", new Dictionary<string, string> { ["App version"] = "1.14.0" }, null);
        var receipt = await client.SendAsync(report);
        Assert.That(receipt, Is.EqualTo(new FeedbackReceipt(42, "https://github.com/x/y/issues/42")), "an older Worker gives no token");
        Assert.That(posted, Does.Contain("\"kind\":\"bug\"").And.Contain("\"email\":null").And.Contain("\"App version\":\"1.14.0\""));

        status = HttpStatusCode.TooManyRequests;
        try
        {
            await client.SendAsync(report);
            Assert.Fail("Expected a FeedbackException");
        }
        catch (FeedbackException ex)
        {
            Assert.That(ex.Message, Does.StartWith("That's a lot of feedback"));
        }
    }

    [Test]
    public async Task Feedback_status_is_asked_with_each_token_and_read()
    {
        string? posted = null;
        var handler = new Stub(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/v1/feedback/status"));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"items":[{"issue":42,"url":"https://github.com/x/y/issues/42","state":"closed","reason":"completed","fixedIn":"1.18.0",
                    "comments":[{"id":7,"body":"Fixed, thanks!","at":"2026-12-22T11:00:00Z"}]}]}
                    """, Encoding.UTF8, "application/json"),
            };
        });
        var client = new FeedbackClient(new HttpClient(handler), NullLogger<FeedbackClient>.Instance, "https://worker.test");
        Assert.That(await client.GetStatusAsync([]), Is.Empty, "nothing to ask: nothing sent");
        Assert.That(posted, Is.Null);
        var status = (await client.GetStatusAsync([new FeedbackFollow(42, "ab"), new FeedbackFollow(43, "cd")])).Single();
        Assert.That(posted, Is.EqualTo("{\"items\":[{\"issue\":42,\"token\":\"ab\"},{\"issue\":43,\"token\":\"cd\"}]}"));
        Assert.That((status.Issue, status.IsClosed, status.Reason, status.FixedIn), Is.EqualTo((42, true, "completed", "1.18.0")));
        Assert.That(status.Comments.Single(), Is.EqualTo(new FeedbackComment(7, "Fixed, thanks!", new DateTimeOffset(2026, 12, 22, 11, 0, 0, TimeSpan.Zero))));
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
