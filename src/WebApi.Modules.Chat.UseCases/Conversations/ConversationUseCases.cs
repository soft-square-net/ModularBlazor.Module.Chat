using soft.square.net.WebApi.Modules.Chat.UseCases.External;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

/// <summary>The caller's chats, most recently active first, each with its unread count.</summary>
public sealed record ListConversationsQuery : IQuery<Result<IReadOnlyList<ConversationDto>>>;

public sealed class ListConversationsHandler(IReadRepository<Conversation> chats, IAccessScopes access, ChatNames names)
    : IQueryHandler<ListConversationsQuery, Result<IReadOnlyList<ConversationDto>>>
{
    public async ValueTask<Result<IReadOnlyList<ConversationDto>>> Handle(ListConversationsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<ConversationDto>>.Unauthorized("Sign in first.");
        var list = (await chats.ListAsync(new ConversationsOfSpec(me), ct))
            .OrderByDescending(c => c.LastMessageAt ?? c.CreatedAt).ThenByDescending(c => c.Id).ToList();
        var shown = await names.ResolveAsync(list.SelectMany(c => c.Members.Select(m => m.UserId)), ct);
        return Result<IReadOnlyList<ConversationDto>>.Success([.. list.Select(c => ConversationDto.From(c, me, shown))]);
    }
}

/// <summary>The direct chat with another member of the tenant: the existing one, or a new one (created = true).</summary>
public sealed record StartDirectCommand(string UserId) : ICommand<Result<StartedConversation>>;

public sealed record StartedConversation(ConversationDto Conversation, bool Created);

public sealed class StartDirectHandler(IRepository<Conversation> chats, IAccessScopes access, IUserSearch users, ChatNames names, ChatLive live, TimeProvider clock)
    : ICommandHandler<StartDirectCommand, Result<StartedConversation>>
{
    public async ValueTask<Result<StartedConversation>> Handle(StartDirectCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<StartedConversation>.Unauthorized("Sign in first.");
        var other = command.UserId?.Trim() ?? "";
        if (other.Length == 0) return Result<StartedConversation>.Invalid(new ValidationError(nameof(command.UserId), "Choose a person."));
        if (other == me) return Result<StartedConversation>.Invalid(new ValidationError(nameof(command.UserId), "You cannot chat with yourself."));

        var existing = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.DirectKey(me, other)), ct);
        if (existing is not null) return new StartedConversation(await ToDtoAsync(existing, me, ct), false);

        // Same tenant only: the person must be an active member of the caller's tenant (the answer never says more).
        var page = await users.SearchAsync(new UserSearchRequest(Ids: [other]), ct);
        if (!page.Items.Any(u => u.UserId == other && u.Status == UserStatuses.Active))
            return Result<StartedConversation>.NotFound("That person was not found in your organisation.");

        var chat = await chats.AddAsync(Conversation.StartDirect(me, other, clock.GetUtcNow()), ct);
        await live.NewConversationAsync(chat, ct);
        return new StartedConversation(await ToDtoAsync(chat, me, ct), true);
    }

    private async Task<ConversationDto> ToDtoAsync(Conversation chat, string me, CancellationToken ct) =>
        ConversationDto.From(chat, me, await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct));
}

/// <summary>A private group: the caller (owner) and the chosen members of the tenant.</summary>
public sealed record CreateGroupCommand(string Title, IReadOnlyList<string> MemberIds) : ICommand<Result<ConversationDto>>;

public sealed class CreateGroupHandler(IRepository<Conversation> chats, IAccessScopes access, IUserSearch users, ChatNames names, ChatLive live, TimeProvider clock)
    : ICommandHandler<CreateGroupCommand, Result<ConversationDto>>
{
    public async ValueTask<Result<ConversationDto>> Handle(CreateGroupCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ConversationDto>.Unauthorized("Sign in first.");
        var wanted = (command.MemberIds ?? []).Where(i => !string.IsNullOrWhiteSpace(i) && i != me).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return Result<ConversationDto>.Invalid(new ValidationError(nameof(command.MemberIds), "Choose at least one other member."));
        if (wanted.Count > UserSearchRequest.MaxIds) return Result<ConversationDto>.Invalid(new ValidationError(nameof(command.MemberIds), "Too many members."));

        var page = await users.SearchAsync(new UserSearchRequest(Ids: wanted), ct);
        var active = page.Items.Where(u => u.Status == UserStatuses.Active).Select(u => u.UserId).ToHashSet(StringComparer.Ordinal);
        var missing = wanted.Where(i => !active.Contains(i)).ToList();
        if (missing.Count > 0) return Result<ConversationDto>.NotFound("Some of the members were not found in your organisation.");

        var chat = await chats.AddAsync(Conversation.CreateGroup(me, command.Title, wanted, clock.GetUtcNow()), ct);
        await live.NewConversationAsync(chat, ct);
        return ConversationDto.From(chat, me, await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct));
    }
}

/// <summary>Messages of a conversation the caller is in. See <see cref="MessagesSpec"/> for the two directions.</summary>
public sealed record GetMessagesQuery(int ConversationId, long? AfterSeq, long? BeforeSeq, int Take = 50) : IQuery<Result<MessagePage>>;

public sealed class GetMessagesHandler(IReadRepository<Conversation> chats, IReadRepository<Message> messages, IAccessScopes access, IOptions<ChatOptions> options)
    : IQueryHandler<GetMessagesQuery, Result<MessagePage>>
{
    public async ValueTask<Result<MessagePage>> Handle(GetMessagesQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<MessagePage>.Unauthorized("Sign in first.");
        var max = options.Value.MaxPageSize;
        if (query.Take < 1 || query.Take > max) return Result<MessagePage>.Invalid(new ValidationError(nameof(query.Take), $"Take 1 to {max} messages."));

        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(query.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<MessagePage>.NotFound("Conversation not found."); // never says whether it exists

        var found = await messages.ListAsync(new MessagesSpec(chat.Id, query.AfterSeq, query.BeforeSeq, query.Take), ct);
        var more = found.Count > query.Take;
        var page = found.Take(query.Take);
        var ordered = query.AfterSeq is null ? page.OrderBy(m => m.Seq) : page;
        return new MessagePage([.. ordered.Select(MessageDto.From)], more);
    }
}

/// <summary>Write a message as the caller (a member). 409 if two messages raced for the same number: send again.</summary>
public sealed record SendMessageCommand(int ConversationId, string Text, IReadOnlyList<string>? MentionIds = null, IReadOnlyList<MessageAttachment>? Attachments = null) : ICommand<Result<MessageDto>>;

public sealed class SendMessageHandler(IRepository<Conversation> chats, IRepository<Message> messages, IAccessScopes access, ChatLive live, TimeProvider clock, ExternalSync? external = null)
    : ICommandHandler<SendMessageCommand, Result<MessageDto>>
{
    public async ValueTask<Result<MessageDto>> Handle(SendMessageCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<MessageDto>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<MessageDto>.NotFound("Conversation not found.");

        if (chat.Kind == ConversationKind.External && external is not null) await external.EnsureAllowedAsync(chat, ct);
        var message = chat.Post(me, command.Text, clock.GetUtcNow(), command.MentionIds, command.Attachments);
        await messages.AddAsync(message, ct); // saves the message and the conversation's new number together
        await live.MessageAsync(chat, message, ct);
        if (external is not null) await external.PushAsync(chat, message, ct); // a failure leaves it pending for the outbox
        return MessageDto.From(message);
    }
}

/// <summary>The caller has read the conversation up to a message number.</summary>
public sealed record MarkReadCommand(int ConversationId, long Seq) : ICommand<Result<long>>;

public sealed class MarkReadHandler(IRepository<Conversation> chats, IAccessScopes access, ChatLive live, IRepository<ChatNotice>? notices = null) : ICommandHandler<MarkReadCommand, Result<long>>
{
    public async ValueTask<Result<long>> Handle(MarkReadCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<long>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<long>.NotFound("Conversation not found.");

        chat.MarkRead(me, command.Seq);
        await chats.UpdateAsync(chat, ct);
        var seq = chat.MemberOf(me)!.LastReadSeq;
        await live.ReadAsync(chat, me, seq, ct);
        await live.PeerReadAsync(chat, me, seq, ct);
        if (notices is not null && seq >= chat.LastSeq && await notices.FirstOrDefaultAsync(new NoticeOfSpec(me, chat.Id), ct) is { } notice)
            await notices.DeleteAsync(notice, ct); // read: the notice has done its job
        return seq;
    }
}

/// <summary>Members of the caller's tenant by name (not by email: that stays with the platform's rule for addresses).</summary>
public sealed record FindPeopleQuery(string? Q, int Take = 20) : IQuery<Result<IReadOnlyList<PersonDto>>>;

public sealed class FindPeopleHandler(IUserSearch users, IAccessScopes access) : IQueryHandler<FindPeopleQuery, Result<IReadOnlyList<PersonDto>>>
{
    public async ValueTask<Result<IReadOnlyList<PersonDto>>> Handle(FindPeopleQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<PersonDto>>.Unauthorized("Sign in first.");
        var q = query.Q?.Trim() ?? "";
        if (q.Length < 2 || q.Length > UserSearchRequest.MaxQueryLength)
            return Result<IReadOnlyList<PersonDto>>.Invalid(new ValidationError(nameof(query.Q), "Type at least 2 characters."));

        var page = await users.SearchAsync(new UserSearchRequest(q, 0, Math.Clamp(query.Take, 1, UserSearchRequest.MaxTake)), ct);
        return Result<IReadOnlyList<PersonDto>>.Success([.. page.Items
            .Where(u => u.UserId != me && u.Status == UserStatuses.Active)
            .Select(u => new PersonDto(u.UserId, u.DisplayName))]);
    }
}
