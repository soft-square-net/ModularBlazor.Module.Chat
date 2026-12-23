using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Mail;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Activity;

/// <summary>
/// Who has been seen lately, per tenant, in this process's memory (nothing in the database). With several replicas each one
/// knows only the heartbeats it received, so presence is best effort and can show someone as away when they are not;
/// it never shows an away person as online for longer than the window.
/// </summary>
public sealed class PresenceTracker
{
    private readonly ConcurrentDictionary<(string Tenant, string User), DateTimeOffset> _seen = new();

    public void Touch(string tenant, string user, DateTimeOffset now) => _seen[(tenant, user)] = now;

    public IReadOnlyList<string> Online(string tenant, IEnumerable<string> users, DateTimeOffset now, TimeSpan window) =>
        [.. users.Distinct(StringComparer.Ordinal).Where(u => _seen.TryGetValue((tenant, u), out var at) && now - at <= window)];

    /// <summary>Forgets entries older than the window (called now and then so the map does not grow for ever).</summary>
    public void Sweep(DateTimeOffset now, TimeSpan window)
    {
        foreach (var (key, at) in _seen) if (now - at > window) _seen.TryRemove(key, out _);
    }
}

/// <summary>"I am here": keeps the caller online for <see cref="ChatOptions.PresenceSeconds"/> seconds. The page sends it every 30 seconds while it is open.</summary>
public sealed record HeartbeatCommand : ICommand<Result>;

public sealed class HeartbeatHandler(PresenceTracker presence, IAccessScopes access, ITenantContext tenant, TimeProvider clock, IOptions<ChatOptions> options)
    : ICommandHandler<HeartbeatCommand, Result>
{
    public ValueTask<Result> Handle(HeartbeatCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return ValueTask.FromResult(Result.Unauthorized("Sign in first."));
        var now = clock.GetUtcNow();
        presence.Touch(tenant.TenantId, me, now);
        presence.Sweep(now, TimeSpan.FromSeconds(options.Value.PresenceSeconds * 4));
        return ValueTask.FromResult(Result.Success());
    }
}

/// <summary>Which of the people the caller shares a chat with are online. Others are never reported, so this cannot be used to look people up.</summary>
public sealed record GetPresenceQuery : IQuery<Result<IReadOnlyList<string>>>;

public sealed class GetPresenceHandler(IReadRepository<Conversation> chats, PresenceTracker presence, IAccessScopes access, ITenantContext tenant,
    TimeProvider clock, IOptions<ChatOptions> options) : IQueryHandler<GetPresenceQuery, Result<IReadOnlyList<string>>>
{
    public async ValueTask<Result<IReadOnlyList<string>>> Handle(GetPresenceQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<string>>.Unauthorized("Sign in first.");
        var mates = (await chats.ListAsync(new ConversationsOfSpec(me), ct))
            .Where(c => c.Kind != ConversationKind.External)
            .SelectMany(c => c.Members.Select(m => m.UserId)).Where(u => u != me);
        return Result<IReadOnlyList<string>>.Success(presence.Online(tenant.TenantId, mates, clock.GetUtcNow(), TimeSpan.FromSeconds(options.Value.PresenceSeconds)));
    }
}

/// <summary>"Is typing": tells the other members now. Nothing is stored; a missed one costs nothing.</summary>
public sealed record TypingCommand(int ConversationId) : ICommand<Result>;

public sealed class TypingHandler(IReadRepository<Conversation> chats, IAccessScopes access, ChatLive live) : ICommandHandler<TypingCommand, Result>
{
    public async ValueTask<Result> Handle(TypingCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result.NotFound("Conversation not found.");
        await live.TypingAsync(chat, me);
        return Result.Success();
    }
}

/// <summary>What the shell's badge shows: <see cref="Count"/> is the chats with unread messages plus the invitations waiting for an answer.</summary>
public sealed record BadgeDto(int Count, int Conversations, int Invitations);

public sealed record GetBadgeQuery : IQuery<Result<BadgeDto>>;

public sealed class GetBadgeHandler(IReadRepository<Conversation> chats, IReadRepository<ExternalInvitation> invitations, IAccessScopes access, TimeProvider clock)
    : IQueryHandler<GetBadgeQuery, Result<BadgeDto>>
{
    public async ValueTask<Result<BadgeDto>> Handle(GetBadgeQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<BadgeDto>.Unauthorized("Sign in first.");
        var unread = (await chats.ListAsync(new ConversationsOfSpec(me), ct)).Count(c => c.UnreadFor(me) > 0);
        var now = clock.GetUtcNow();
        var waiting = (await invitations.ListAsync(new InvitationsOfSpec(me), ct)).Count(i => i.Direction == InvitationDirection.Incoming && i.IsOpen(now));
        return new BadgeDto(unread + waiting, unread, waiting);
    }
}

/// <summary>A notice: unread messages in one chat for a while.</summary>
public sealed record NoticeDto(int ConversationId, long Unread, DateTimeOffset CreatedAt);

public sealed record ListNoticesQuery : IQuery<Result<IReadOnlyList<NoticeDto>>>;

public sealed class ListNoticesHandler(IReadRepository<ChatNotice> notices, IAccessScopes access) : IQueryHandler<ListNoticesQuery, Result<IReadOnlyList<NoticeDto>>>
{
    public async ValueTask<Result<IReadOnlyList<NoticeDto>>> Handle(ListNoticesQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<NoticeDto>>.Unauthorized("Sign in first.");
        return Result<IReadOnlyList<NoticeDto>>.Success([.. (await notices.ListAsync(new NoticesOfSpec(me), ct)).Select(n => new NoticeDto(n.ConversationId, n.Unread, n.CreatedAt))]);
    }
}

/// <summary>
/// The notice job's pass for the current tenant (no endpoint: only the module's background service sends it): for every person
/// whose newest unread message in a chat is older than <see cref="ChatOptions.NoticeAfterMinutes"/>, makes or updates their notice;
/// with <see cref="ChatOptions.MailDigest"/>, mails each person once for what is new. Answers how many notices were made or changed.
/// </summary>
public sealed record MakeNoticesCommand : ICommand<Result<int>>;

public sealed class MakeNoticesHandler(IReadRepository<Conversation> chats, IRepository<ChatNotice> notices, IOptions<ChatOptions> options, ITenantContext tenant,
    IServiceProvider services, TimeProvider clock) : ICommandHandler<MakeNoticesCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(MakeNoticesCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - TimeSpan.FromMinutes(Math.Max(1, options.Value.NoticeAfterMinutes));
        var due = (await chats.ListAsync(new ConversationsWithUnreadSpec(500), ct)).Where(c => (c.LastMessageAt ?? c.CreatedAt) <= cutoff).ToList();
        if (due.Count == 0) return 0;

        var existing = (await notices.ListAsync(new AllNoticesSpec([.. due.Select(c => c.Id)]), ct)).ToDictionary(n => (n.UserId, n.ConversationId));
        var changed = new List<(string User, int Conversation, long Unread)>();
        foreach (var chat in due)
            foreach (var member in chat.Members)
            {
                var unread = chat.UnreadFor(member.UserId);
                if (unread <= 0) continue;
                if (existing.TryGetValue((member.UserId, chat.Id), out var notice))
                {
                    if (chat.LastSeq <= notice.Seq) continue; // already noticed
                    notice.Update(chat.LastSeq, unread);
                    await notices.UpdateAsync(notice, ct);
                }
                else await notices.AddAsync(new ChatNotice(member.UserId, chat.Id, chat.LastSeq, (int)Math.Min(unread, int.MaxValue), now), ct);
                changed.Add((member.UserId, chat.Id, unread));
            }

        if (options.Value.MailDigest && changed.Count > 0) await MailAsync(changed, now, ct);
        return changed.Count;
    }

    private async Task MailAsync(List<(string User, int Conversation, long Unread)> changed, DateTimeOffset now, CancellationToken ct)
    {
        if (services.GetService<IIntegrationEvents>() is not { } events) return;
        var tracked = (await notices.ListAsync(new AllNoticesSpec([.. changed.Select(c => c.Conversation).Distinct()]), ct)).ToDictionary(n => (n.UserId, n.ConversationId));
        foreach (var person in changed.GroupBy(c => c.User))
        {
            var chatsCount = person.Select(c => c.Conversation).Distinct().Count();
            var messages = person.Sum(c => c.Unread);
            try
            {
                events.RequestMail(new MailRequest([person.Key], "chat.unread", new Dictionary<string, MailContent>
                {
                    ["en"] = new("You have unread chat messages", [$"You have {messages} unread message(s) in {chatsCount} chat(s)."]),
                    ["ar"] = new("لديك رسائل محادثة غير مقروءة", [$"لديك {messages} رسالة غير مقروءة في {chatsCount} محادثة."])
                }), $"chat-digest:{tenant.TenantId}");
                foreach (var chat in person) if (tracked.TryGetValue((person.Key, chat.Conversation), out var n)) { n.MarkMailed(now); await notices.UpdateAsync(n, ct); }
            }
            catch (ArgumentException) { /* an invalid request is a bug in this text, never a reason to stop the pass */ }
        }
    }
}

/// <summary>
/// A message from the system into a channel or group (an Elsa workflow's "post to channel"): the channel by id or exact title.
/// Needs <c>chat.system</c>; the sender is shown as the system, never a person.
/// </summary>
public sealed record PostSystemMessageCommand(string Channel, string Text) : ICommand<Result<MessageDto>>;

public sealed class PostSystemMessageHandler(IRepository<Conversation> chats, IRepository<Message> messages, ChatLive live, TimeProvider clock)
    : ICommandHandler<PostSystemMessageCommand, Result<MessageDto>>
{
    public async ValueTask<Result<MessageDto>> Handle(PostSystemMessageCommand command, CancellationToken ct)
    {
        var name = command.Channel?.Trim() ?? "";
        if (name.Length == 0) return Result<MessageDto>.Invalid(new ValidationError(nameof(command.Channel), "Name the channel."));
        Conversation? chat = null;
        if (int.TryParse(name, out var id)) chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(id), ct);
        chat ??= (await chats.ListAsync(new ChannelsSpec(name), ct)).FirstOrDefault(c => string.Equals(c.Title, name, StringComparison.OrdinalIgnoreCase));
        if (chat is null) return Result<MessageDto>.NotFound("That channel was not found.");
        // The channel list is untracked; load the tracked one to change it.
        chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(chat.Id), ct);
        if (chat is null) return Result<MessageDto>.NotFound("That channel was not found.");

        var message = chat.PostSystem(command.Text, clock.GetUtcNow());
        await messages.AddAsync(message, ct);
        await live.MessageAsync(chat, message, ct);
        return MessageDto.From(message);
    }
}
