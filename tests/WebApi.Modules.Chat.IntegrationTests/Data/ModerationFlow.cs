using Mediator;
using Ardalis.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>T6 on a real database: reports, legal holds freezing erasure, removal and retention, the audit log.</summary>
public sealed class ModerationFlow : IDisposable
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly ChatDatabase _database = new();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static IAccessScopes As(string user)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(user);
        return access;
    }

    private ChatLive Live => new(new ServiceCollection().BuildServiceProvider());

    /// <summary>A channel owned by "a" with "b" joined; a wrote seq 1 and 2, b wrote seq 3.</summary>
    private async Task<int> SeedAsync()
    {
        await using var context = _database.For("acme");
        var chat = Conversation.CreateChannel("a", "News", _clock.Now);
        chat.Join("b", _clock.Now);
        var id = (await new EfRepository<Conversation>(context).AddAsync(chat, Ct)).Id;
        var messages = new EfRepository<Message>(context);
        await messages.AddAsync(chat.Post("a", "first", _clock.Now), Ct);
        await messages.AddAsync(chat.Post("a", "second", _clock.Now), Ct);
        await messages.AddAsync(chat.Post("b", "reply", _clock.Now), Ct);
        await new EfRepository<Conversation>(context).UpdateAsync(chat, Ct);
        return id;
    }

    [Fact]
    public async Task AReportKeepsTheTextAndIsOneForEachPersonAndMessage()
    {
        var id = await SeedAsync();
        await using var context = _database.For("acme");
        var handler = new ReportMessageHandler(new EfRepository<Conversation>(context), new EfRepository<Message>(context), new EfRepository<MessageReport>(context), As("b"), _clock, Options.Create(new ChatOptions()));

        (await handler.Handle(new ReportMessageCommand(id, 1, "abuse", "rude"), Ct)).IsSuccess.ShouldBeTrue();
        (await handler.Handle(new ReportMessageCommand(id, 1, "abuse", "again"), Ct)).IsSuccess.ShouldBeTrue(); // same answer, no second row
        (await handler.Handle(new ReportMessageCommand(id, 3, "abuse", null), Ct)).Status.ShouldBe(ResultStatus.Invalid); // your own message
        (await handler.Handle(new ReportMessageCommand(id, 1, "nonsense", null), Ct)).Status.ShouldBe(ResultStatus.Invalid);

        var reports = await new EfRepository<MessageReport>(context).ListAsync(new ReportsSpec("open", 10), Ct);
        reports.Count.ShouldBe(1);
        (reports[0].TextCopy, reports[0].SenderId, reports[0].ReporterId).ShouldBe(("first", "a", "b"));
    }

    [Fact]
    public async Task ALegalHoldStopsRemovalErasureAndRetentionUntilItIsReleased()
    {
        var id = await SeedAsync();
        await using var context = _database.For("acme");
        var chats = new EfRepository<Conversation>(context);
        var messages = new EfRepository<Message>(context);
        var reports = new EfRepository<MessageReport>(context);
        var holds = new EfRepository<LegalHold>(context);
        var requests = new EfRepository<EraseRequest>(context);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("mod"), _clock);
        var guard = new HoldGuard(holds);
        var eraser = new MessageEraser(messages, chats, guard, _clock, Live);

        await new ReportMessageHandler(chats, messages, reports, As("b"), _clock, Options.Create(new ChatOptions())).Handle(new ReportMessageCommand(id, 1, "spam", null), Ct);
        var reportId = (await reports.ListAsync(new ReportsSpec("open", 1), Ct)).Single().Id;
        var holdId = (await new CreateHoldHandler(holds, chats, audit, As("mod"), _clock).Handle(new CreateHoldCommand("conversation", id.ToString(), "case 12"), Ct)).Value;

        // a moderator cannot remove under the hold
        var resolve = new ResolveReportHandler(reports, chats, messages, guard, audit, As("mod"), Live, _clock);
        (await resolve.Handle(new ResolveReportCommand(reportId, "remove", "x"), Ct)).Status.ShouldBe(ResultStatus.Conflict);

        // erasure waits
        var erase = new EraseMyMessagesHandler(eraser, requests, audit, As("a"), _clock);
        (await erase.Handle(new EraseMyMessagesCommand(), Ct)).Value.ShouldBe(new EraseResultDto(0, true));
        (await messages.ListAsync(new MessagesOfSenderSpec("a", [], 10), Ct)).Count.ShouldBe(2);

        // retention skips it (SQLite cannot compare dates in a query, so the specification is evaluated in memory over the stored messages)
        _clock.Now = _clock.Now.AddDays(40);
        var cutoff = _clock.Now.AddDays(-30);
        var everything = await messages.ListAsync(Ct);
        var (heldChats, heldUsers) = await guard.ActiveAsync(Ct);
        new MessagesToPurgeSpec(cutoff, 500, heldChats, heldUsers).Evaluate(everything).ShouldBeEmpty();

        // release: the waiting request finishes, then retention can work
        await new ReleaseHoldHandler(holds, audit, As("mod"), _clock).Handle(new ReleaseHoldCommand(holdId), Ct);
        (await new RunPendingErasuresHandler(eraser, requests, audit, _clock).Handle(new RunPendingErasuresCommand(), Ct)).Value.ShouldBe(1);
        (await messages.ListAsync(new MessagesOfSenderSpec("a", [], 10), Ct)).ShouldBeEmpty();
        (heldChats, heldUsers) = await guard.ActiveAsync(Ct);
        new MessagesToPurgeSpec(cutoff, 500, heldChats, heldUsers).Evaluate(await messages.ListAsync(Ct)).Select(m => m.SenderId).ShouldBe(["b"]); // b's reply, now that nothing is held

        // everything was audited
        var again = await new ReportMessageHandler(chats, messages, reports, As("b"), _clock, Options.Create(new ChatOptions())).Handle(new ReportMessageCommand(id, 3, "spam", null), Ct);
        again.Status.ShouldBe(ResultStatus.Invalid); // b cannot report b
        var audits = await new EfRepository<AuditEntry>(context).ListAsync(new AuditSpec(50), Ct);
        audits.Select(a => a.Action).ShouldBe(["erase.done", "hold.release", "erase.pending", "hold.create"], ignoreOrder: true);
    }

    [Fact]
    public async Task AModeratorRemovalWithoutAHoldTombstonesTheMessageAndAReadOfTheSurroundingsNeedsAReason()
    {
        var id = await SeedAsync();
        await using var context = _database.For("acme");
        var chats = new EfRepository<Conversation>(context);
        var messages = new EfRepository<Message>(context);
        var reports = new EfRepository<MessageReport>(context);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("mod"), _clock);
        await new ReportMessageHandler(chats, messages, reports, As("b"), _clock, Options.Create(new ChatOptions())).Handle(new ReportMessageCommand(id, 2, "illegal", null), Ct);
        var reportId = (await reports.ListAsync(new ReportsSpec("open", 1), Ct)).Single().Id;

        var read = new ReadContextHandler(reports, messages, audit);
        (await read.Handle(new ReadContextCommand(reportId, " "), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await read.Handle(new ReadContextCommand(reportId, "check"), Ct)).Value.Select(m => m.Seq).ShouldBe([1L, 2L, 3L]);

        var resolve = new ResolveReportHandler(reports, chats, messages, new HoldGuard(new EfRepository<LegalHold>(context)), audit, As("mod"), Live, _clock);
        (await resolve.Handle(new ResolveReportCommand(reportId, "remove", "gone"), Ct)).IsSuccess.ShouldBeTrue();
        (await resolve.Handle(new ResolveReportCommand(reportId, "dismiss", null), Ct)).Status.ShouldBe(ResultStatus.Conflict); // already resolved

        (await messages.FirstOrDefaultAsync(new MessageBySeqSpec(id, 2), Ct))!.IsDeleted.ShouldBeTrue();
        (await reports.ListAsync(new ReportsSpec("removed", 5), Ct)).Single().TextCopy.ShouldBe("second"); // the copy survives
        (await new EfRepository<AuditEntry>(context).ListAsync(new AuditSpec(10), Ct)).Select(a => a.Action).ShouldBe(["report.remove", "report.read-context"], ignoreOrder: true);
    }

    [Fact]
    public async Task ReportsAreLimitedForEachPersonEachHourAndTheReporterSeesWhatBecameOfThem()
    {
        var id = await SeedAsync();
        await using var context = _database.For("acme");
        var chats = new EfRepository<Conversation>(context);
        var messages = new EfRepository<Message>(context);
        var reports = new EfRepository<MessageReport>(context);
        var options = Options.Create(new ChatOptions { MaxReportsPerHour = 1 });
        var report = new ReportMessageHandler(chats, messages, reports, As("b"), _clock, options);

        (await report.Handle(new ReportMessageCommand(id, 1, "spam", null), Ct)).IsSuccess.ShouldBeTrue();
        (await report.Handle(new ReportMessageCommand(id, 1, "spam", null), Ct)).IsSuccess.ShouldBeTrue(); // the same report again: same answer, not counted
        (await report.Handle(new ReportMessageCommand(id, 2, "spam", null), Ct)).Status.ShouldBe(ResultStatus.Conflict); // a second one within the hour
        (await new ReportMessageHandler(chats, messages, reports, As("a"), _clock, options).Handle(new ReportMessageCommand(id, 3, "spam", null), Ct)).IsSuccess.ShouldBeTrue(); // the limit is for each person
        _clock.Now = _clock.Now.AddMinutes(61);
        (await report.Handle(new ReportMessageCommand(id, 2, "abuse", null), Ct)).IsSuccess.ShouldBeTrue(); // an hour later b can report again

        // the reporter lists their own reports, with the status
        var reportId = (await reports.ListAsync(new ReportsSpec("open", 10), Ct)).First(r => r.ReporterId == "b" && r.Seq == 1).Id;
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("mod"), _clock);
        await new ResolveReportHandler(reports, chats, messages, new HoldGuard(new EfRepository<LegalHold>(context)), audit, As("mod"), Live, _clock)
            .Handle(new ResolveReportCommand(reportId, "dismiss", "fine"), Ct);
        var mine = (await new ListMyReportsHandler(reports, As("b"), options).Handle(new ListMyReportsQuery(), Ct)).Value;
        mine.Select(r => (r.Seq, r.Status)).ShouldBe([(1L, "dismissed"), (2L, "open")], ignoreOrder: true);
        (await new ListMyReportsHandler(reports, As("a"), options).Handle(new ListMyReportsQuery(), Ct)).Value.Select(r => r.Seq).ShouldBe([3L]);
    }

    [Fact]
    public async Task AHeldChatCanBeExportedWithAReasonAndTheExportIsAudited()
    {
        var id = await SeedAsync();
        await using var context = _database.For("acme");
        var chats = new EfRepository<Conversation>(context);
        var holds = new EfRepository<LegalHold>(context);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("mod"), _clock);
        var userNames = Substitute.For<IUserNames>();
        userNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns<Task<IReadOnlyList<UserDisplayName>>>(_ => throw new UserNamesUnavailableException("down"));
        var names = new ChatNames(userNames);
        var export = new ExportHeldChatHandler(holds, chats, new EfRepository<Message>(context), names, audit, As("mod"), _clock);
        var holdId = (await new CreateHoldHandler(holds, chats, audit, As("mod"), _clock).Handle(new CreateHoldCommand("conversation", id.ToString(), "case 12"), Ct)).Value;
        var userHold = (await new CreateHoldHandler(holds, chats, audit, As("mod"), _clock).Handle(new CreateHoldCommand("user", "a", "case 13"), Ct)).Value;

        (await export.Handle(new ExportHeldChatCommand(holdId, " "), Ct)).Status.ShouldBe(ResultStatus.Invalid); // a reason is needed
        (await export.Handle(new ExportHeldChatCommand(userHold, "legal"), Ct)).Status.ShouldBe(ResultStatus.Invalid); // only a chat hold
        (await export.Handle(new ExportHeldChatCommand(9999, "legal"), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        var exported = (await export.Handle(new ExportHeldChatCommand(holdId, "court order 4"), Ct)).Value;
        exported.Messages.Select(m => (m.Seq, m.Text)).ShouldBe([(1L, "first"), (2L, "second"), (3L, "reply")]);
        (exported.ConversationId, exported.ExportedBy, exported.Reason, exported.Truncated).ShouldBe((id, "mod", "court order 4", false));
        (await new EfRepository<AuditEntry>(context).ListAsync(new AuditSpec(10), Ct)).Select(a => a.Action).ShouldContain("hold.export");

        await new ReleaseHoldHandler(holds, audit, As("mod"), _clock).Handle(new ReleaseHoldCommand(holdId), Ct);
        (await export.Handle(new ExportHeldChatCommand(holdId, "court order 4"), Ct)).Status.ShouldBe(ResultStatus.Conflict); // released: no longer exportable
    }

    [Fact]
    public async Task AReportOfTheOtherOrganisationsMessageReachesItsModeratorsWithoutNamingTheReporter()
    {
        const string pair = "pair77";
        long peerSeq, ownSeq;
        string externalId;
        // acme's copy of the chat: "a" talks to "g1" of globex, who wrote one message
        await using (var acme = _database.For("acme"))
        {
            var chat = Conversation.StartExternal("a", pair, "globex", "g1", "Gina", _clock.Now);
            await new EfRepository<Conversation>(acme).AddAsync(chat, Ct);
            var message = chat.ReceiveExternal(null, "ext-1", "rude words", false, _clock.Now, _clock.Now);
            await new EfRepository<Message>(acme).AddAsync(message, Ct);
            await new EfRepository<Conversation>(acme).UpdateAsync(chat, Ct);
            peerSeq = message.Seq;
        }
        // globex's copy: "g1" talks to "a" of acme; g1's message has the id acme knows it by
        await using (var globex = _database.For("globex"))
        {
            var chat = Conversation.StartExternal("g1", pair, "acme", "a", "Ann", _clock.Now);
            await new EfRepository<Conversation>(globex).AddAsync(chat, Ct);
            var own = chat.Post("g1", "rude words", _clock.Now);
            await new EfRepository<Message>(globex).AddAsync(own, Ct);
            await new EfRepository<Conversation>(globex).UpdateAsync(chat, Ct);
            ownSeq = own.Seq;
            externalId = own.ExternalId;
        }

        // the reporting side sends the report across the one door
        ReceiveExternalReportCommand? sent = null;
        var peers = Substitute.For<IExternalPeers>();
        peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>())
            .Returns(call => { sent = call.ArgAt<ICommand<Result<Result>>>(1) as ReceiveExternalReportCommand; return Result.Success(); });
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("acme");
        await using (var acme = _database.For("acme"))
        {
            var chats = new EfRepository<Conversation>(acme);
            var chat = (await chats.ListAsync(Ct)).Single(c => c.Kind == ConversationKind.External);
            var report = new ReportMessageHandler(chats, new EfRepository<Message>(acme), new EfRepository<MessageReport>(acme), As("a"), _clock, Options.Create(new ChatOptions()), peers, tenant);
            (await report.Handle(new ReportMessageCommand(chat.Id, peerSeq, "abuse", "very rude"), Ct)).IsSuccess.ShouldBeTrue();
        }
        await peers.Received(1).SendAsync("globex", Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>());
        sent.ShouldNotBeNull();
        (sent.PairId, sent.FromTenant, sent.FromUser).ShouldBe((pair, "acme", "a"));

        // the other side (globex's scope) takes it: the text is from its own copy; the reporter is only "external:acme"
        await using (var globex = _database.For("globex"))
        {
            var reports = new EfRepository<MessageReport>(globex);
            var receive = new ReceiveExternalReportHandler(new EfRepository<Conversation>(globex), new EfRepository<Message>(globex), reports, _clock, Options.Create(new ChatOptions()));
            (await receive.Handle(sent with { ExternalId = "nope" }, Ct)).Status.ShouldBe(ResultStatus.NotFound);
            (await receive.Handle(sent with { FromTenant = "initech" }, Ct)).Status.ShouldBe(ResultStatus.NotFound); // not the recorded peer
            (await receive.Handle(sent with { ExternalId = externalId }, Ct)).IsSuccess.ShouldBeTrue();
            (await receive.Handle(sent with { ExternalId = externalId }, Ct)).IsSuccess.ShouldBeTrue(); // again: no second row
            var stored = (await reports.ListAsync(new ReportsSpec("open", 10), Ct)).Single();
            (stored.ReporterId, stored.SenderId, stored.TextCopy, stored.Seq, stored.Reason, stored.Note).ShouldBe(("external:acme", "g1", "rude words", ownSeq, "abuse", "very rude"));
        }

        // acme's own message cannot be reported by globex's side through acme's scope when it is the peer's: the other direction is refused
        await using (var acme = _database.For("acme"))
        {
            var receive = new ReceiveExternalReportHandler(new EfRepository<Conversation>(acme), new EfRepository<Message>(acme), new EfRepository<MessageReport>(acme), _clock, Options.Create(new ChatOptions()));
            // "ext-1" is globex's message in acme's copy: acme is not the owner, so globex cannot report it to acme
            (await receive.Handle(new ReceiveExternalReportCommand(pair, "globex", "g1", "ext-1", "spam", null), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        }
    }

    [Fact]
    public async Task WhatTheOtherOrganisationDecidedIsToldBackAndKeptOnTheReportersReport()
    {
        const string pair = "pair88";
        string externalId;
        int acmeChat;
        await using (var globex = _database.For("globex"))
        {
            var chat = Conversation.StartExternal("g1", pair, "acme", "a", "Ann", _clock.Now);
            await new EfRepository<Conversation>(globex).AddAsync(chat, Ct);
            var own = chat.Post("g1", "rude", _clock.Now);
            await new EfRepository<Message>(globex).AddAsync(own, Ct);
            await new EfRepository<Conversation>(globex).UpdateAsync(chat, Ct);
            externalId = own.ExternalId;
        }
        await using (var acme = _database.For("acme"))
        {
            var chat = Conversation.StartExternal("a", pair, "globex", "g1", "Gina", _clock.Now);
            await new EfRepository<Conversation>(acme).AddAsync(chat, Ct);
            acmeChat = chat.Id;
            await new EfRepository<Message>(acme).AddAsync(chat.ReceiveExternal(null, externalId, "rude", false, _clock.Now, _clock.Now), Ct);
            await new EfRepository<Conversation>(acme).UpdateAsync(chat, Ct);
        }
        // acme's person reported it (the local report), and globex holds the report from "external:acme"
        await using (var acme = _database.For("acme"))
            await new ReportMessageHandler(new EfRepository<Conversation>(acme), new EfRepository<Message>(acme), new EfRepository<MessageReport>(acme), As("a"), _clock, Options.Create(new ChatOptions()))
                .Handle(new ReportMessageCommand(acmeChat, 1, "abuse", null), Ct);
        int globexReport;
        await using (var globex = _database.For("globex"))
        {
            await new ReceiveExternalReportHandler(new EfRepository<Conversation>(globex), new EfRepository<Message>(globex), new EfRepository<MessageReport>(globex), _clock, Options.Create(new ChatOptions()))
                .Handle(new ReceiveExternalReportCommand(pair, "acme", "a", externalId, "abuse", null), Ct);
            globexReport = (await new EfRepository<MessageReport>(globex).ListAsync(Ct)).Single().Id;
        }

        // globex's moderator removes the message: globex sends the outcome through the door
        ReceiveExternalReportOutcomeCommand? sent = null;
        var peers = Substitute.For<IExternalPeers>();
        peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>())
            .Returns(call => { sent = call.ArgAt<ICommand<Result<Result>>>(1) as ReceiveExternalReportOutcomeCommand; return Result.Success(); });
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("globex");
        await using (var globex = _database.For("globex"))
        {
            var audit = new AuditWriter(new EfRepository<AuditEntry>(globex), As("gmod"), _clock);
            var resolve = new ResolveReportHandler(new EfRepository<MessageReport>(globex), new EfRepository<Conversation>(globex), new EfRepository<Message>(globex),
                new HoldGuard(new EfRepository<LegalHold>(globex)), audit, As("gmod"), Live, _clock, peers, tenant);
            (await resolve.Handle(new ResolveReportCommand(globexReport, "remove", "gone"), Ct)).IsSuccess.ShouldBeTrue();
        }
        sent.ShouldNotBeNull();
        (sent.PairId, sent.FromTenant, sent.ExternalId, sent.Outcome).ShouldBe((pair, "globex", externalId, "removed"));

        // acme takes it: the reporter's report keeps the outcome, repeated or from a wrong tenant changes nothing
        await using (var acme = _database.For("acme"))
        {
            var reports = new EfRepository<MessageReport>(acme);
            var receive = new ReceiveExternalReportOutcomeHandler(new EfRepository<Conversation>(acme), new EfRepository<Message>(acme), reports, Live);
            (await receive.Handle(sent with { FromTenant = "initech" }, Ct)).Status.ShouldBe(ResultStatus.NotFound);
            (await receive.Handle(sent with { Outcome = "maybe" }, Ct)).Status.ShouldBe(ResultStatus.Invalid);
            (await receive.Handle(sent, Ct)).IsSuccess.ShouldBeTrue();
            (await receive.Handle(sent with { Outcome = "dismissed" }, Ct)).IsSuccess.ShouldBeTrue(); // the first outcome stays
            var mine = (await new ListMyReportsHandler(reports, As("a"), Options.Create(new ChatOptions())).Handle(new ListMyReportsQuery(), Ct)).Value.Single();
            (mine.Status, mine.PeerOutcome).ShouldBe(("open", "removed"));
        }
    }
}
