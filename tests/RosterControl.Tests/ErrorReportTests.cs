using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>Opt-in error reports: what's taken out, which errors count, what's posted; and the app's User-Agent.</summary>
public class ErrorReportTests
{
    [Test]
    public void Folders_emails_and_riot_ids_are_taken_out()
    {
        Assert.That(ErrorReports.Scrub(@"at X in C:\Users\ana\src\Foo.cs:line 12"), Is.EqualTo(@"at X in …\Foo.cs:line 12"));
        Assert.That(ErrorReports.Scrub("/Users/ana/Library/Roster/roster.db is locked"), Is.EqualTo("…/roster.db is locked"));
        Assert.That(ErrorReports.Scrub("mail ana.b+x@example.co.uk now"), Is.EqualTo("mail <email> now"));
        Assert.That(ErrorReports.Scrub("No games for Faker#KR1 yet"), Is.EqualTo("No games for <riot id> yet"));
        Assert.That(ErrorReports.Scrub("Index 3 was out of range"), Is.EqualTo("Index 3 was out of range"));
        Assert.That(ErrorReports.Scrub(null), Is.Empty);
    }

    [Test]
    public void Only_bugs_are_reportable()
    {
        Assert.That(ErrorReports.IsReportable(new InvalidOperationException()), Is.True);
        Assert.That(ErrorReports.IsReportable(new NullReferenceException()), Is.True);
        Assert.That(ErrorReports.IsReportable(new HttpRequestException()), Is.False);
        Assert.That(ErrorReports.IsReportable(new System.Net.Sockets.SocketException()), Is.False);
        Assert.That(ErrorReports.IsReportable(new TaskCanceledException()), Is.False);
        Assert.That(ErrorReports.IsReportable(new IOException("in use")), Is.False);
        Assert.That(ErrorReports.IsReportable(new Exception("wrapped", new TimeoutException())), Is.False);
        Assert.That(ErrorReports.IsReportable(new AggregateException(new HttpRequestException(), new OperationCanceledException())), Is.False);
        Assert.That(ErrorReports.IsReportable(new AggregateException(new HttpRequestException(), new ArgumentException())), Is.True);
        Assert.That(ErrorReports.IsReportable(new ShareCodeException("expired")), Is.False, "the app's messages for the user");
        Assert.That(ErrorReports.IsReportable(new GameDataUnavailableException("offline")), Is.False);
    }

    [Test]
    public void A_report_has_the_type_message_and_stack()
    {
        Exception thrown;
        try
        {
            try { throw new FormatException(@"Bad number in C:\Users\ana\x.csv"); }
            catch (Exception inner) { throw new InvalidOperationException("Import failed", inner); }
        }
        catch (Exception e) { thrown = e; }
        var parts = ErrorReports.Describe(thrown);
        Assert.That(parts.Type, Is.EqualTo("System.InvalidOperationException"));
        Assert.That(parts.Message, Is.EqualTo("Import failed"));
        Assert.That(parts.Stack, Does.Contain("A_report_has_the_type_message_and_stack").And.Contain(@"--- System.FormatException: Bad number in …\x.csv"));
        Assert.That(parts.Stack, Does.Not.Contain(@"\Users\"));
        Assert.That(ErrorReports.Describe(new Exception(new string('x', 5000))).Message, Has.Length.EqualTo(ErrorReports.MaxMessage));
        Assert.That(ErrorReports.WhereOf("RosterControl.UI.ViewModels.DraftViewModel"), Is.EqualTo("DraftViewModel"));
        Assert.That(ErrorReports.WhereOf("\"Some.Context\""), Is.EqualTo("Context"));
        Assert.That(ErrorReports.WhereOf(null), Is.Empty);
    }

    [Test]
    public async Task Reports_are_posted_with_the_version_and_platform()
    {
        string? posted = null;
        Uri? url = null;
        var status = HttpStatusCode.Accepted;
        var handler = new Stub(async request =>
        {
            url = request.RequestUri;
            posted = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(status);
        });
        var client = new ErrorReportClient(new HttpClient(handler), NullLogger<ErrorReportClient>.Instance, "https://worker.test");
        var report = new ErrorReport("System.InvalidOperationException", "boom", "at A.B()", "DraftViewModel");
        Assert.That(await client.SendAsync(report), Is.True);
        Assert.That(url, Is.EqualTo(new Uri("https://worker.test/v1/errors")));
        using var json = JsonDocument.Parse(posted!);
        var root = json.RootElement;
        Assert.That(root.GetProperty("type").GetString(), Is.EqualTo("System.InvalidOperationException"));
        Assert.That(root.GetProperty("where").GetString(), Is.EqualTo("DraftViewModel"));
        Assert.That(root.GetProperty("version").GetString(), Is.EqualTo(ClientIdentity.Version));
        Assert.That(root.GetProperty("platform").GetString(), Is.EqualTo(ClientIdentity.Platform));
        Assert.That(root.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[] { "version", "platform", "os", "type", "message", "stack", "where" }));

        status = HttpStatusCode.TooManyRequests;
        Assert.That(await client.SendAsync(report), Is.False);
        var offline = new ErrorReportClient(new HttpClient(new Stub(_ => throw new HttpRequestException("offline"))), NullLogger<ErrorReportClient>.Instance, "https://worker.test");
        Assert.That(await offline.SendAsync(report), Is.False, "never throws");
    }

    [Test]
    public void The_app_names_its_version_and_platform_to_the_worker()
    {
        Assert.That(ClientIdentity.UserAgent, Does.Match(@"^RosterControl/\d+\.\d+\.\d+ \((Windows|iPhone|iPad|Android|macOS|Linux); [\d.]+\)$"));
        Assert.That(ClientIdentity.Version, Is.EqualTo(typeof(ClientIdentity).Assembly.GetName().Version!.ToString(3)));
        // It must parse as a User-Agent header.
        var request = new HttpRequestMessage();
        Assert.That(request.Headers.UserAgent.TryParseAdd(ClientIdentity.UserAgent), Is.True);
        Assert.That(ClientIdentity.PlainUserAgent, Is.EqualTo("RosterControl/1.0"), "outside services get the name only");
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
