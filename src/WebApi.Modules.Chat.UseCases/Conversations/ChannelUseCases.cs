using soft.square.net.WebApi.Modules.Chat.UseCases.External;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;

using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

/// <summary>Open channels of the tenant, by title; each says whether the caller is in it.</summary>
public sealed record ListChannelsQuery(string? Q) : IQuery<Result<IReadOnlyList<ChannelDto>>>;

public sealed class ListChannelsHandler(IReadRepository<Conversation> chats, IAccessScopes access) : IQueryHandler<ListChannelsQuery, Result<IReadOnlyList<ChannelDto>>>
{
    public async ValueTask<Result<IReadOnlyList<ChannelDto>>> Handle(ListChannelsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<ChannelDto>>.Unauthorized("Sign in first.");
        var list = await chats.ListAsync(new ChannelsSpec(query.Q), ct);
        return Result<IReadOnlyList<ChannelDto>>.Success([.. list.Select(c => new ChannelDto(c.Id, c.Title ?? "", c.Members.Count, c.HasMember(me)))]);
    }
}

/// <summary>An open channel; the caller owns it.</summary>
public sealed record CreateChannelCommand(string Title) : ICommand<Result<ConversationDto>>;

public sealed class CreateChannelHandler(IRepository<Conversation> chats, IAccessScopes access, ChatNames names, TimeProvider clock)
    : ICommandHandler<CreateChannelCommand, Result<ConversationDto>>
{
    public async ValueTask<Result<ConversationDto>> Handle(CreateChannelCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ConversationDto>.Unauthorized("Sign in first.");
        var chat = await chats.AddAsync(Conversation.CreateChannel(me, command.Title, clock.GetUtcNow()), ct);
        return ConversationDto.From(chat, me, await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct));
    }
}

/// <summary>The caller joins an open channel.</summary>
public sealed record JoinChannelCommand(int ConversationId) : ICommand<Result<ConversationDto>>;

public sealed class JoinChannelHandler(IRepository<Conversation> chats, IAccessScopes access, ChatNames names, ChatLive live, TimeProvider clock)
    : ICommandHandler<JoinChannelCommand, Result<ConversationDto>>
{
    public async ValueTask<Result<ConversationDto>> Handle(JoinChannelCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ConversationDto>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is not { Kind: ConversationKind.Channel }) return Result<ConversationDto>.NotFound("Channel not found.");

        if (!chat.HasMember(me))
        {
            chat.Join(me, clock.GetUtcNow());
            await chats.UpdateAsync(chat, ct);
            await live.NewConversationAsync(chat, ct);
        }
        return ConversationDto.From(chat, me, await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct));
    }
}

/// <summary>The caller leaves a group or channel. Their messages stay.</summary>
public sealed record LeaveCommand(int ConversationId) : ICommand<Result>;

public sealed class LeaveHandler(IRepository<Conversation> chats, IAccessScopes access, ChatLive live) : ICommandHandler<LeaveCommand, Result>
{
    public async ValueTask<Result> Handle(LeaveCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result.NotFound("Conversation not found.");

        chat.Leave(me);
        await chats.UpdateAsync(chat, ct);
        await live.NewConversationAsync(chat, ct);
        return Result.Success();
    }
}

/// <summary>The owner of a group or channel adds members of the tenant.</summary>
public sealed record AddMembersCommand(int ConversationId, IReadOnlyList<string> UserIds) : ICommand<Result<ConversationDto>>;

public sealed class AddMembersHandler(IRepository<Conversation> chats, IAccessScopes access, IUserSearch users, ChatNames names, ChatLive live, TimeProvider clock)
    : ICommandHandler<AddMembersCommand, Result<ConversationDto>>
{
    public async ValueTask<Result<ConversationDto>> Handle(AddMembersCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ConversationDto>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<ConversationDto>.NotFound("Conversation not found.");

        var wanted = (command.UserIds ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0 || wanted.Count > UserSearchRequest.MaxIds)
            return Result<ConversationDto>.Invalid(new ValidationError(nameof(command.UserIds), "Choose people to add."));
        var page = await users.SearchAsync(new UserSearchRequest(Ids: wanted), ct);
        var active = page.Items.Where(u => u.Status == UserStatuses.Active).Select(u => u.UserId).ToHashSet(StringComparer.Ordinal);
        if (wanted.Any(i => !active.Contains(i))) return Result<ConversationDto>.NotFound("Some of the people were not found in your organisation.");

        chat.AddMembers(me, wanted, clock.GetUtcNow()); // owner only (409 otherwise)
        await chats.UpdateAsync(chat, ct);
        await live.NewConversationAsync(chat, ct);
        return ConversationDto.From(chat, me, await names.ResolveAsync(chat.Members.Select(m => m.UserId), ct));
    }
}

/// <summary>Edit your own message within the edit window.</summary>
public sealed record EditMessageCommand(int ConversationId, long Seq, string Text, IReadOnlyList<string>? MentionIds) : ICommand<Result<MessageDto>>;

public sealed class EditMessageHandler(IRepository<Conversation> chats, IRepository<Message> messages, IAccessScopes access, IOptions<ChatOptions> options, ChatLive live, TimeProvider clock, ExternalSync? external = null, HoldGuard? holds = null)
    : ICommandHandler<EditMessageCommand, Result<MessageDto>>
{
    public async ValueTask<Result<MessageDto>> Handle(EditMessageCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<MessageDto>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<MessageDto>.NotFound("Conversation not found.");
        var message = await messages.FirstOrDefaultAsync(new MessageBySeqSpec(chat.Id, command.Seq), ct);
        if (message is null) return Result<MessageDto>.NotFound("Message not found.");

        if (holds is not null && await holds.BlocksAsync(chat.Id, message.SenderId, ct)) return Result<MessageDto>.Conflict("This conversation is under a legal hold: messages cannot be changed.");
        message.Edit(me, command.Text, chat.ValidMentions(command.MentionIds, me), clock.GetUtcNow(), TimeSpan.FromMinutes(options.Value.EditWindowMinutes));
        chat.MessageChanged(message);
        await messages.UpdateAsync(message, ct);
        await live.ChangedAsync(chat, message, ct);
        if (external is not null) await external.PushAsync(chat, message, ct);
        return MessageDto.From(message);
    }
}

/// <summary>Delete a message: the sender, or the owner of the conversation. Leaves a tombstone.</summary>
public sealed record DeleteMessageCommand(int ConversationId, long Seq) : ICommand<Result<MessageDto>>;

public sealed class DeleteMessageHandler(IRepository<Conversation> chats, IRepository<Message> messages, IAccessScopes access, ChatLive live, TimeProvider clock, ExternalSync? external = null, HoldGuard? holds = null)
    : ICommandHandler<DeleteMessageCommand, Result<MessageDto>>
{
    public async ValueTask<Result<MessageDto>> Handle(DeleteMessageCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<MessageDto>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat?.MemberOf(me) is not { } member) return Result<MessageDto>.NotFound("Conversation not found.");
        var message = await messages.FirstOrDefaultAsync(new MessageBySeqSpec(chat.Id, command.Seq), ct);
        if (message is null) return Result<MessageDto>.NotFound("Message not found.");

        if (holds is not null && await holds.BlocksAsync(chat.Id, message.SenderId, ct)) return Result<MessageDto>.Conflict("This conversation is under a legal hold: messages cannot be changed.");
        message.Delete(me, chat.Kind != ConversationKind.Direct && member.Role == MemberRole.Owner, clock.GetUtcNow());
        chat.MessageChanged(message);
        await messages.UpdateAsync(message, ct);
        await live.ChangedAsync(chat, message, ct);
        if (external is not null) await external.PushAsync(chat, message, ct);
        return MessageDto.From(message);
    }
}

/// <summary>Search the text of the caller's own conversations (never others), newest first. Folded for Arabic (see ArabicText).</summary>
public sealed record SearchMessagesQuery(string? Q, int Take = 30) : IQuery<Result<IReadOnlyList<MessageHit>>>;

public sealed class SearchMessagesHandler(IReadRepository<Conversation> chats, IReadRepository<Message> messages, IAccessScopes access, IOptions<ChatOptions> options,
    Core.EncryptionAggregate.IChatCipher? cipher = null)
    : IQueryHandler<SearchMessagesQuery, Result<IReadOnlyList<MessageHit>>>
{
    public async ValueTask<Result<IReadOnlyList<MessageHit>>> Handle(SearchMessagesQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<MessageHit>>.Unauthorized("Sign in first.");
        var term = ArabicText.Normalize(query.Q);
        if (term.Length < 2 || term.Length > 100) return Result<IReadOnlyList<MessageHit>>.Invalid(new ValidationError(nameof(query.Q), "Type at least 2 characters."));
        if (query.Take < 1 || query.Take > options.Value.MaxPageSize) return Result<IReadOnlyList<MessageHit>>.Invalid(new ValidationError(nameof(query.Take), "Take out of range."));

        var mine = (await chats.ListAsync(new ConversationsOfSpec(me), ct)).Select(c => c.Id).ToList();
        if (mine.Count == 0) return Result<IReadOnlyList<MessageHit>>.Success([]);
        var found = await messages.ListAsync(new SearchMessagesSpec(mine, term, query.Take), ct);
        if (cipher is { IsEnabled: true })
        {
            // Sealed text cannot be searched in the database: look through the newest messages in memory (rows not sealed yet are found by the query above).
            var recent = await messages.ListAsync(new Core.EncryptionAggregate.RecentMessagesSpec(mine, Math.Max(options.Value.EncryptedSearchWindow, 1)), ct);
            found = [.. found.Concat(recent.Where(m => ArabicText.Normalize(m.Text).Contains(term))).DistinctBy(m => m.Id).OrderByDescending(m => m.Id).Take(query.Take)];
        }
        return Result<IReadOnlyList<MessageHit>>.Success([.. found.Select(m => new MessageHit(m.ConversationId, m.Seq, m.SenderId, m.Text, m.CreatedAt))]);
    }
}
