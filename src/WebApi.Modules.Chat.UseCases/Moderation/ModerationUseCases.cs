using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

/// <summary>What the active legal holds freeze: whole conversations and whole people.</summary>
public sealed class HoldGuard(IReadRepository<LegalHold> holds)
{
    public async Task<(IReadOnlyCollection<int> Chats, IReadOnlyCollection<string> Users)> ActiveAsync(CancellationToken ct)
    {
        var active = await holds.ListAsync(new ActiveHoldsSpec(), ct);
        var chats = active.Where(h => h.Scope == "conversation" && int.TryParse(h.Target, out _)).Select(h => int.Parse(h.Target)).ToHashSet();
        var users = active.Where(h => h.Scope == "user").Select(h => h.Target).ToHashSet(StringComparer.Ordinal);
        return (chats, users);
    }

    /// <summary>True when a message of <paramref name="senderId"/> in <paramref name="conversationId"/> is frozen.</summary>
    public async Task<bool> BlocksAsync(int conversationId, string senderId, CancellationToken ct)
    {
        var (chats, users) = await ActiveAsync(ct);
        return chats.Contains(conversationId) || users.Contains(senderId);
    }
}

public sealed class AuditWriter(IRepository<AuditEntry> audit, IAccessScopes access, TimeProvider clock)
{
    public Task WriteAsync(string action, string target, string? reason, CancellationToken ct) =>
        audit.AddAsync(new AuditEntry(action, access.UserId ?? "", target, reason, clock.GetUtcNow()), ct);
}

// ---------------------------------------------------------------- reports

public sealed record ReportDto(int Id, int ConversationId, long Seq, string SenderId, string SenderName, string ReporterId, string ReporterName,
    string Reason, string Note, string TextCopy, DateTimeOffset CreatedAt, string Status, string? ResolvedBy, DateTimeOffset? ResolvedAt, string ResolutionNote);

public sealed record ReportMessageCommand(int ConversationId, long Seq, string Reason, string? Note) : ICommand<Result>;

/// <summary>A member reports a message of someone else in a chat they belong to. Once per person and message; the text is copied into the report.</summary>
public sealed class ReportMessageHandler(IReadRepository<Conversation> chats, IReadRepository<Message> messages, IRepository<MessageReport> reports, IAccessScopes access, TimeProvider clock, IOptions<ChatOptions> options,
    IExternalPeers? peers = null, ITenantContext? tenant = null) : ICommandHandler<ReportMessageCommand, Result>
{
    public async ValueTask<Result> Handle(ReportMessageCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        if (!ReportReasons.All.Contains(command.Reason)) return Result.Invalid(new ValidationError(nameof(command.Reason), "Choose a reason for the report."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result.NotFound("Conversation not found.");
        var message = await messages.FirstOrDefaultAsync(new MessageBySeqSpec(chat.Id, command.Seq), ct);
        if (message is null || message.IsDeleted) return Result.NotFound("Message not found.");
        if (message.SenderId == me) return Result.Invalid(new ValidationError(nameof(command.Seq), "You cannot report your own message."));
        if (await reports.FirstOrDefaultAsync(new ReportOfSpec(me, chat.Id, message.Seq), ct) is not null) return Result.Success(); // already reported: same answer
        var now = clock.GetUtcNow();
        // The newest reports are enough to know whether the hour's limit is reached (dates are compared here, so every database provider works).
        if (options.Value.MaxReportsPerHour > 0 && (await reports.ListAsync(new ReportsOfReporterSpec(me, options.Value.MaxReportsPerHour), ct)).Count(r => r.CreatedAt > now.AddHours(-1)) >= options.Value.MaxReportsPerHour)
            return Result.Conflict("You have sent many reports in the last hour. Please try again later.");
        await reports.AddAsync(new MessageReport(chat.Id, message.Seq, message.SenderId, me, command.Reason, command.Note, message.Text, now), ct);

        // A message of the other organisation in an external chat: its moderators get the report too (best effort, no name of the reporter).
        if (chat.Kind == ConversationKind.External && chat.PeerTenantId is { } peerTenant && message.ExternalId.Length > 0 && peers is not null && tenant?.TenantId is { } mine)
        {
            try { await peers.SendAsync(peerTenant, new ReceiveExternalReportCommand(chat.Key[2..], mine, me, message.ExternalId, command.Reason, command.Note), ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { /* the report is saved here; the other organisation may be down */ }
        }
        return Result.Success();
    }
}

/// <summary>
/// Run in the other tenant's scope: a report of one of that tenant's own messages by the person on the other side of an external chat.
/// The text is taken from this tenant's copy of the message, never from the sender of the command; the reporter is not named (reporter
/// "external:{tenant}"). Once per message, and the same hourly limit applies to the other organisation. (Internal.)
/// </summary>
public sealed record ReceiveExternalReportCommand(string PairId, string FromTenant, string FromUser, string ExternalId, string Reason, string? Note) : ICommand<Result>;

public sealed class ReceiveExternalReportHandler(IReadRepository<Conversation> chats, IReadRepository<Message> messages, IRepository<MessageReport> reports, TimeProvider clock, IOptions<ChatOptions> options)
    : ICommandHandler<ReceiveExternalReportCommand, Result>
{
    public const string ReporterPrefix = "external:";

    public async ValueTask<Result> Handle(ReceiveExternalReportCommand command, CancellationToken ct)
    {
        if (!ReportReasons.All.Contains(command.Reason)) return Result.Invalid(new ValidationError(nameof(command.Reason), "Choose a reason for the report."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant || chat.PeerUserId != command.FromUser) return Result.NotFound();
        var message = await messages.FirstOrDefaultAsync(new MessageByExternalIdSpec(chat.Id, command.ExternalId), ct);
        if (message is null || message.IsDeleted || message.SenderId == chat.PeerUserId) return Result.NotFound("Message not found."); // only this tenant's own messages can be reported by the other side
        var reporter = ReporterPrefix + command.FromTenant;
        if (await reports.FirstOrDefaultAsync(new ReportOfSpec(reporter, chat.Id, message.Seq), ct) is not null) return Result.Success();
        var now = clock.GetUtcNow();
        if (options.Value.MaxReportsPerHour > 0 && (await reports.ListAsync(new ReportsOfReporterSpec(reporter, options.Value.MaxReportsPerHour), ct)).Count(r => r.CreatedAt > now.AddHours(-1)) >= options.Value.MaxReportsPerHour)
            return Result.Conflict("Too many reports from that organisation in the last hour.");
        await reports.AddAsync(new MessageReport(chat.Id, message.Seq, message.SenderId, reporter, command.Reason, command.Note, message.Text, now), ct);
        return Result.Success();
    }
}

/// <summary>
/// Run in the reporting organisation's scope: what the other organisation's moderators decided about a report that was sent to them.
/// It is kept on the local report(s) of that message and the reporter gets the live notice. (Internal.)
/// </summary>
public sealed record ReceiveExternalReportOutcomeCommand(string PairId, string FromTenant, string ExternalId, string Outcome) : ICommand<Result>;

public sealed class ReceiveExternalReportOutcomeHandler(IReadRepository<Conversation> chats, IReadRepository<Message> messages, IRepository<MessageReport> reports, ChatLive live)
    : ICommandHandler<ReceiveExternalReportOutcomeCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveExternalReportOutcomeCommand command, CancellationToken ct)
    {
        if (command.Outcome is not ("dismissed" or "removed")) return Result.Invalid(new ValidationError(nameof(command.Outcome), "dismissed or removed."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant) return Result.NotFound();
        var message = await messages.FirstOrDefaultAsync(new MessageByExternalIdSpec(chat.Id, command.ExternalId), ct);
        if (message is null) return Result.NotFound("Message not found.");
        foreach (var report in await reports.ListAsync(new ReportsOfMessageSpec(chat.Id, message.Seq), ct))
        {
            if (report.ReporterId.StartsWith(ReceiveExternalReportHandler.ReporterPrefix, StringComparison.Ordinal) || report.PeerOutcome.Length > 0) continue;
            report.RecordPeerOutcome(command.Outcome);
            await reports.UpdateAsync(report, ct);
            await live.ReportResolvedAsync(report.ReporterId, report.Id, report.Status, ct);
        }
        return Result.Success();
    }
}

/// <summary>A person's own report and what became of it (open, dismissed or removed). The reported person is not named.</summary>
public sealed record MyReportDto(int Id, int ConversationId, long Seq, string Reason, string TextCopy, DateTimeOffset CreatedAt, string Status, DateTimeOffset? ResolvedAt, string PeerOutcome);

public sealed record ListMyReportsQuery(int Take = 50) : IQuery<Result<IReadOnlyList<MyReportDto>>>;

public sealed class ListMyReportsHandler(IReadRepository<MessageReport> reports, IAccessScopes access, IOptions<ChatOptions> options)
    : IQueryHandler<ListMyReportsQuery, Result<IReadOnlyList<MyReportDto>>>
{
    public async ValueTask<Result<IReadOnlyList<MyReportDto>>> Handle(ListMyReportsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<MyReportDto>>.Unauthorized("Sign in first.");
        var list = await reports.ListAsync(new ReportsOfReporterSpec(me, Math.Clamp(query.Take, 1, options.Value.MaxPageSize)), ct);
        return Result<IReadOnlyList<MyReportDto>>.Success([.. list.Select(r => new MyReportDto(r.Id, r.ConversationId, r.Seq, r.Reason, r.TextCopy, r.CreatedAt, r.Status, r.ResolvedAt, r.PeerOutcome))]);
    }
}

public sealed record ListReportsQuery(string? Status, int Take = 50) : IQuery<Result<IReadOnlyList<ReportDto>>>;

public sealed class ListReportsHandler(IReadRepository<MessageReport> reports, ChatNames names, IOptions<ChatOptions> options)
    : IQueryHandler<ListReportsQuery, Result<IReadOnlyList<ReportDto>>>
{
    public async ValueTask<Result<IReadOnlyList<ReportDto>>> Handle(ListReportsQuery query, CancellationToken ct)
    {
        if (query.Status is not (null or "open" or "dismissed" or "removed")) return Result<IReadOnlyList<ReportDto>>.Invalid(new ValidationError(nameof(query.Status), "Unknown status."));
        var take = Math.Clamp(query.Take, 1, options.Value.MaxPageSize);
        var list = await reports.ListAsync(new ReportsSpec(query.Status, take), ct);
        var who = await names.ResolveAsync(list.SelectMany(r => new[] { r.SenderId, r.ReporterId }), ct);
        string Name(string id) => who.TryGetValue(id, out var n) ? n : id;
        return Result<IReadOnlyList<ReportDto>>.Success([.. list.Select(r => new ReportDto(r.Id, r.ConversationId, r.Seq, r.SenderId, Name(r.SenderId), r.ReporterId, Name(r.ReporterId),
            r.Reason, r.Note, r.TextCopy, r.CreatedAt, r.Status, r.ResolvedBy, r.ResolvedAt, r.ResolutionNote))]);
    }
}

public sealed record ResolveReportCommand(int Id, string Action, string? Note) : ICommand<Result>;

/// <summary>
/// A moderator dismisses a report, or removes the message (this organisation's copy; an external partner keeps theirs).
/// Refused while the conversation or the sender is under a legal hold. Audited.
/// </summary>
public sealed class ResolveReportHandler(IRepository<MessageReport> reports, IRepository<Conversation> chats, IRepository<Message> messages, HoldGuard holds,
    AuditWriter audit, IAccessScopes access, ChatLive live, TimeProvider clock, IExternalPeers? peers = null, ITenantContext? tenant = null) : ICommandHandler<ResolveReportCommand, Result>
{
    public async ValueTask<Result> Handle(ResolveReportCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        if (command.Action is not ("dismiss" or "remove")) return Result.Invalid(new ValidationError(nameof(command.Action), "dismiss or remove."));
        var report = await reports.FirstOrDefaultAsync(new ReportByIdSpec(command.Id), ct);
        if (report is null) return Result.NotFound("Report not found.");
        if (!report.IsOpen) return Result.Conflict("This report is already resolved.");
        var now = clock.GetUtcNow();

        if (command.Action == "remove")
        {
            if (await holds.BlocksAsync(report.ConversationId, report.SenderId, ct)) return Result.Conflict("The conversation or the sender is under a legal hold: the message cannot be removed.");
            var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(report.ConversationId), ct);
            var message = await messages.FirstOrDefaultAsync(new MessageBySeqSpec(report.ConversationId, report.Seq), ct);
            if (chat is not null && message is not null && !message.IsDeleted)
            {
                message.RemoveByModerator(now);
                chat.MessageChanged(message);
                await messages.UpdateAsync(message, ct);
                await chats.UpdateAsync(chat, ct);
                await live.ChangedAsync(chat, message, ct);
            }
        }
        report.Resolve(command.Action == "remove" ? "removed" : "dismissed", me, command.Note, now);
        await reports.UpdateAsync(report, ct);
        await audit.WriteAsync($"report.{command.Action}", $"report:{report.Id} chat:{report.ConversationId} #{report.Seq}", command.Note, ct);
        if (!report.ReporterId.StartsWith(ReceiveExternalReportHandler.ReporterPrefix, StringComparison.Ordinal)) await live.ReportResolvedAsync(report.ReporterId, report.Id, report.Status, ct);
        else await TellReportingOrganisationAsync(report, ct);
        return Result.Success();
    }

    /// <summary>The report came from the other side of an external chat: tell that organisation what was decided (best effort; never names the moderator).</summary>
    private async Task TellReportingOrganisationAsync(MessageReport report, CancellationToken ct)
    {
        if (peers is null || tenant?.TenantId is not { } mine) return;
        try
        {
            var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(report.ConversationId), ct);
            var message = await messages.FirstOrDefaultAsync(new MessageBySeqSpec(report.ConversationId, report.Seq), ct);
            if (chat?.Kind != ConversationKind.External || chat.PeerTenantId is not { } peerTenant || message is null || message.ExternalId.Length == 0) return;
            await peers.SendAsync(peerTenant, new ReceiveExternalReportOutcomeCommand(chat.Key[2..], mine, message.ExternalId, report.Status), ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { /* the decision stands here; the other organisation may be down */ }
    }
}

public sealed record ReadContextCommand(int ReportId, string Reason, int Radius = 5) : ICommand<Result<IReadOnlyList<MessageDto>>>;

/// <summary>A moderator reads the messages around a reported one: needs a stated reason, shows at most 5 before and after, and is audited.</summary>
public sealed class ReadContextHandler(IReadRepository<MessageReport> reports, IReadRepository<Message> messages, AuditWriter audit)
    : ICommandHandler<ReadContextCommand, Result<IReadOnlyList<MessageDto>>>
{
    public async ValueTask<Result<IReadOnlyList<MessageDto>>> Handle(ReadContextCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.Reason)) return Result<IReadOnlyList<MessageDto>>.Invalid(new ValidationError(nameof(command.Reason), "Say why you need to read the conversation."));
        var report = await reports.FirstOrDefaultAsync(new ReportByIdSpec(command.ReportId), ct);
        if (report is null) return Result<IReadOnlyList<MessageDto>>.NotFound("Report not found.");
        var radius = Math.Clamp(command.Radius, 0, 5);
        var slice = await messages.ListAsync(new MessagesAroundSpec(report.ConversationId, Math.Max(1, report.Seq - radius), report.Seq + radius), ct);
        await audit.WriteAsync("report.read-context", $"report:{report.Id} chat:{report.ConversationId} #{report.Seq}", command.Reason, ct);
        return Result<IReadOnlyList<MessageDto>>.Success([.. slice.Select(MessageDto.From)]);
    }
}

// ---------------------------------------------------------------- legal holds and audit

public sealed record HoldDto(int Id, string Scope, string Target, string TargetName, string Reason, string CreatedBy, DateTimeOffset CreatedAt, bool Active, DateTimeOffset? ReleasedAt);

public sealed record ListHoldsQuery : IQuery<Result<IReadOnlyList<HoldDto>>>;

public sealed class ListHoldsHandler(IReadRepository<LegalHold> holds, IReadRepository<Conversation> chats, ChatNames names) : IQueryHandler<ListHoldsQuery, Result<IReadOnlyList<HoldDto>>>
{
    public async ValueTask<Result<IReadOnlyList<HoldDto>>> Handle(ListHoldsQuery query, CancellationToken ct)
    {
        var list = await holds.ListAsync(new HoldsSpec(200), ct);
        var who = await names.ResolveAsync(list.Where(h => h.Scope == "user").Select(h => h.Target), ct);
        var result = new List<HoldDto>();
        foreach (var h in list)
        {
            var label = h.Scope == "user" ? who.GetValueOrDefault(h.Target, h.Target)
                : int.TryParse(h.Target, out var id) && await chats.FirstOrDefaultAsync(new ConversationByIdSpec(id), ct) is { } chat ? (chat.Title ?? chat.PeerName ?? string.Join(", ", (await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct)).Values)) : h.Target;
            result.Add(new HoldDto(h.Id, h.Scope, h.Target, label, h.Reason, h.CreatedBy, h.CreatedAt, h.IsActive, h.ReleasedAt));
        }
        return Result<IReadOnlyList<HoldDto>>.Success(result);
    }
}

public sealed record HeldChatExportDto(int HoldId, int ConversationId, string Kind, string? Title, DateTimeOffset ExportedAt, string ExportedBy, string Reason,
    IReadOnlyList<ExportHeldMessage> Messages, bool Truncated);

public sealed record ExportHeldMessage(long Seq, string SenderId, string SenderName, string Text, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted, IReadOnlyList<string> Files);

public sealed record ExportHeldChatCommand(int HoldId, string Reason) : ICommand<Result<HeldChatExportDto>>;

/// <summary>
/// A moderator exports a whole conversation that is under an active legal hold, for the legal team. It needs a stated reason and
/// is audited; it works only for a "conversation" hold that is still active (a person's hold covers messages in many chats and is not exportable here).
/// </summary>
public sealed class ExportHeldChatHandler(IReadRepository<LegalHold> holds, IReadRepository<Conversation> chats, IReadRepository<Message> messages, ChatNames names,
    AuditWriter audit, IAccessScopes access, TimeProvider clock) : ICommandHandler<ExportHeldChatCommand, Result<HeldChatExportDto>>
{
    public const int MaxMessages = 50_000;

    public async ValueTask<Result<HeldChatExportDto>> Handle(ExportHeldChatCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<HeldChatExportDto>.Unauthorized("Sign in first.");
        if (string.IsNullOrWhiteSpace(command.Reason)) return Result<HeldChatExportDto>.Invalid(new ValidationError(nameof(command.Reason), "Say why you need to export the conversation."));
        var hold = await holds.FirstOrDefaultAsync(new HoldByIdSpec(command.HoldId), ct);
        if (hold is null) return Result<HeldChatExportDto>.NotFound("Hold not found.");
        if (!hold.IsActive) return Result<HeldChatExportDto>.Conflict("This hold is released.");
        if (hold.Scope != "conversation" || !int.TryParse(hold.Target, out var chatId)) return Result<HeldChatExportDto>.Invalid(new ValidationError(nameof(command.HoldId), "Only a hold on a conversation can be exported."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(chatId), ct);
        if (chat is null) return Result<HeldChatExportDto>.NotFound("Conversation not found.");

        var list = await messages.ListAsync(new AllMessagesOfConversationSpec(chatId, MaxMessages + 1), ct);
        var truncated = list.Count > MaxMessages;
        var who = await names.ResolveAsync(list.Select(m => m.SenderId).Distinct(), ct);
        var exported = list.Take(MaxMessages).Select(m => new ExportHeldMessage(m.Seq, m.SenderId, who.GetValueOrDefault(m.SenderId, m.SenderId), m.Text, m.CreatedAt, m.EditedAt, m.IsDeleted, [.. m.Attachments.Select(a => a.Name)])).ToList();
        await audit.WriteAsync("hold.export", $"conversation:{chatId} hold:{hold.Id}", command.Reason, ct);
        return new HeldChatExportDto(hold.Id, chatId, chat.Kind.ToString().ToLowerInvariant(), chat.Title, clock.GetUtcNow(), me, command.Reason.Trim(), exported, truncated);
    }
}

public sealed record CreateHoldCommand(string Scope, string Target, string Reason) : ICommand<Result<int>>;

public sealed class CreateHoldHandler(IRepository<LegalHold> holds, IReadRepository<Conversation> chats, AuditWriter audit, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<CreateHoldCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(CreateHoldCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<int>.Unauthorized("Sign in first.");
        if (command.Scope is not ("user" or "conversation")) return Result<int>.Invalid(new ValidationError(nameof(command.Scope), "A hold is for a user or a conversation."));
        if (string.IsNullOrWhiteSpace(command.Target)) return Result<int>.Invalid(new ValidationError(nameof(command.Target), "Say who or what the hold is for."));
        if (string.IsNullOrWhiteSpace(command.Reason)) return Result<int>.Invalid(new ValidationError(nameof(command.Reason), "A hold needs a reason."));
        if (command.Scope == "conversation" && (!int.TryParse(command.Target, out var id) || await chats.FirstOrDefaultAsync(new ConversationByIdSpec(id), ct) is null))
            return Result<int>.NotFound("Conversation not found.");
        var hold = await holds.AddAsync(new LegalHold(command.Scope, command.Target, command.Reason, me, clock.GetUtcNow()), ct);
        await audit.WriteAsync("hold.create", $"{command.Scope}:{command.Target}", command.Reason, ct);
        return hold.Id;
    }
}

public sealed record ReleaseHoldCommand(int Id) : ICommand<Result>;

public sealed class ReleaseHoldHandler(IRepository<LegalHold> holds, AuditWriter audit, IAccessScopes access, TimeProvider clock) : ICommandHandler<ReleaseHoldCommand, Result>
{
    public async ValueTask<Result> Handle(ReleaseHoldCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        var hold = await holds.FirstOrDefaultAsync(new HoldByIdSpec(command.Id), ct);
        if (hold is null) return Result.NotFound("Hold not found.");
        if (!hold.IsActive) return Result.Conflict("This hold is already released.");
        hold.Release(me, clock.GetUtcNow());
        await holds.UpdateAsync(hold, ct);
        await audit.WriteAsync("hold.release", $"{hold.Scope}:{hold.Target}", hold.Reason, ct);
        return Result.Success();
    }
}

public sealed record AuditDto(long Id, string Action, string ActorId, string ActorName, string Target, string Reason, DateTimeOffset At);

public sealed record ListAuditQuery(int Take = 100) : IQuery<Result<IReadOnlyList<AuditDto>>>;

public sealed class ListAuditHandler(IReadRepository<AuditEntry> audit, ChatNames names, IOptions<ChatOptions> options) : IQueryHandler<ListAuditQuery, Result<IReadOnlyList<AuditDto>>>
{
    public async ValueTask<Result<IReadOnlyList<AuditDto>>> Handle(ListAuditQuery query, CancellationToken ct)
    {
        var list = await audit.ListAsync(new AuditSpec(Math.Clamp(query.Take, 1, Math.Max(options.Value.MaxPageSize, 100))), ct);
        var who = await names.ResolveAsync(list.Select(a => a.ActorId), ct);
        return Result<IReadOnlyList<AuditDto>>.Success([.. list.Select(a => new AuditDto(a.Id, a.Action, a.ActorId, who.GetValueOrDefault(a.ActorId, a.ActorId), a.Target, a.Reason, a.At))]);
    }
}

// ---------------------------------------------------------------- my data: export and erase

public sealed record ExportMessage(long Seq, string Text, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted, IReadOnlyList<string> Files);

public sealed record ExportChat(int Id, string Kind, string? Title, IReadOnlyList<ExportMessage> Messages);

public sealed record ExportDto(string UserId, DateTimeOffset ExportedAt, IReadOnlyList<ExportChat> Chats);

public sealed record ExportMyDataQuery : IQuery<Result<ExportDto>>;

/// <summary>The caller's own messages (what they wrote, in every chat they wrote in), as data they can keep. Others' messages are not included.</summary>
public sealed class ExportMyDataHandler(IReadRepository<Message> messages, IReadRepository<Conversation> chats, IAccessScopes access, TimeProvider clock)
    : IQueryHandler<ExportMyDataQuery, Result<ExportDto>>
{
    public const int MaxMessages = 20_000;

    public async ValueTask<Result<ExportDto>> Handle(ExportMyDataQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ExportDto>.Unauthorized("Sign in first.");
        var mine = await messages.ListAsync(new AllMessagesOfSenderSpec(me, MaxMessages), ct);
        var result = new List<ExportChat>();
        foreach (var group in mine.GroupBy(m => m.ConversationId))
        {
            var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(group.Key), ct);
            result.Add(new ExportChat(group.Key, chat?.Kind.ToString().ToLowerInvariant() ?? "", chat?.Title,
                [.. group.Select(m => new ExportMessage(m.Seq, m.Text, m.CreatedAt, m.EditedAt, m.IsDeleted, [.. m.Attachments.Select(a => a.Name)]))]));
        }
        return new ExportDto(me, clock.GetUtcNow(), result);
    }
}

/// <summary>Erases a person's messages (the same removal as deleting them: a tombstone stays, an external partner's copy follows), skipping frozen ones.</summary>
public sealed class MessageEraser(IRepository<Message> messages, IRepository<Conversation> chats, HoldGuard holds, TimeProvider clock, ChatLive live, ExternalSync? external = null)
{
    /// <summary>Erased count, and whether something is still frozen (so the request has to wait).</summary>
    public async Task<(int Erased, bool Waiting)> EraseAsync(string userId, CancellationToken ct)
    {
        var (heldChats, heldUsers) = await holds.ActiveAsync(ct);
        var now = clock.GetUtcNow();
        var erased = 0;
        if (!heldUsers.Contains(userId))
        {
            for (var round = 0; round < 20; round++)
            {
                var batch = await messages.ListAsync(new MessagesOfSenderSpec(userId, heldChats, 500), ct);
                if (batch.Count == 0) break;
                foreach (var byChat in batch.GroupBy(m => m.ConversationId))
                {
                    var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(byChat.Key), ct);
                    foreach (var message in byChat)
                    {
                        message.Delete(userId, byOwner: false, now);
                        chat?.MessageChanged(message);
                        erased++;
                    }
                    await messages.UpdateRangeAsync([.. byChat], ct);
                    if (chat is null) continue;
                    await chats.UpdateAsync(chat, ct);
                    foreach (var message in byChat)
                    {
                        await live.ChangedAsync(chat, message, ct);
                        if (external is not null) await external.PushAsync(chat, message, ct);
                    }
                }
            }
        }
        var frozen = heldUsers.Contains(userId) || (heldChats.Count > 0 && (await messages.ListAsync(new MessagesOfSenderSpec(userId, [], 2000), ct)).Any(m => heldChats.Contains(m.ConversationId)));
        return (erased, frozen);
    }
}

public sealed record EraseResultDto(int Erased, bool Pending);

public sealed record EraseMyMessagesCommand : ICommand<Result<EraseResultDto>>;

public sealed class EraseMyMessagesHandler(MessageEraser eraser, IRepository<EraseRequest> requests, AuditWriter audit, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<EraseMyMessagesCommand, Result<EraseResultDto>>
{
    public async ValueTask<Result<EraseResultDto>> Handle(EraseMyMessagesCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<EraseResultDto>.Unauthorized("Sign in first.");
        var (erased, waiting) = await eraser.EraseAsync(me, ct);
        var now = clock.GetUtcNow();
        var request = await requests.FirstOrDefaultAsync(new PendingErasureOfSpec(me), ct);
        if (request is null)
        {
            request = new EraseRequest(me, now);
            request.Record(erased, !waiting, now);
            await requests.AddAsync(request, ct);
        }
        else
        {
            request.Record(erased, !waiting, now);
            await requests.UpdateAsync(request, ct);
        }
        await audit.WriteAsync(waiting ? "erase.pending" : "erase.done", $"user:{me}", $"{erased} messages", ct);
        return new EraseResultDto(erased, waiting);
    }
}

public sealed record RunPendingErasuresCommand : ICommand<Result<int>>;

/// <summary>For the job: finishes the erase requests that waited for a hold; answers how many requests were completed.</summary>
public sealed class RunPendingErasuresHandler(MessageEraser eraser, IRepository<EraseRequest> requests, AuditWriter audit, TimeProvider clock)
    : ICommandHandler<RunPendingErasuresCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(RunPendingErasuresCommand command, CancellationToken ct)
    {
        var done = 0;
        foreach (var request in await requests.ListAsync(new PendingErasuresSpec(), ct))
        {
            var (erased, waiting) = await eraser.EraseAsync(request.UserId, ct);
            request.Record(erased, !waiting, clock.GetUtcNow());
            await requests.UpdateAsync(request, ct);
            if (!waiting) { done++; await audit.WriteAsync("erase.done", $"user:{request.UserId}", $"{erased} messages after the hold", ct); }
        }
        return done;
    }
}
