namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>
/// A message: numbered inside its conversation (<see cref="Seq"/>), written by one member. Made by
/// <see cref="Conversation.Post"/>. The sender can edit it for a while; the sender or the conversation's owner can
/// delete it, which leaves a tombstone (the number stays, the text is gone, and search no longer finds it).
/// </summary>
public sealed class Message : AggregateRoot<long>, ITenantOwned
{
    private Message() { } // EF Core

    internal Message(int conversationId, long seq, string senderId, string text, DateTimeOffset createdAt, IReadOnlyList<string> mentions, IReadOnlyList<MessageAttachment> attachments)
    {
        ConversationId = conversationId;
        Seq = seq;
        SenderId = senderId;
        Text = text;
        CreatedAt = createdAt;
        MentionsCsv = string.Join(',', mentions);
        SearchText = ArabicText.Normalize(text);
        AttachmentsJson = attachments.Count == 0 ? "" : System.Text.Json.JsonSerializer.Serialize(attachments);
    }

    public string TenantId { get; set; } = "";
    public int ConversationId { get; private set; }
    public long Seq { get; private set; }
    public string SenderId { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>User ids mentioned (members only), comma separated, at most <see cref="Conversation.MaxMentions"/>.</summary>
    public string MentionsCsv { get; private set; } = "";

    /// <summary>The text folded for search (<see cref="ArabicText.Normalize"/>); empty once deleted.</summary>
    public string SearchText { get; private set; } = "";

    /// <summary>
    /// The key version <see cref="Text"/> and <see cref="AttachmentsJson"/> are stored sealed with; 0: stored in clear text
    /// (encryption was off when it was written). Set by the data layer when it seals; the properties always hold clear text in memory.
    /// </summary>
    public int KeyVersion { get; private set; }

    /// <summary>Data layer only: records the key version the stored text is sealed with.</summary>
    public void MarkSealed(int keyVersion) => KeyVersion = keyVersion;

    /// <summary>Data layer only: puts back the clear text after reading a sealed row (nothing is validated or marked as changed).</summary>
    public void UseClearText(string text, string attachmentsJson)
    {
        Text = text;
        AttachmentsJson = attachmentsJson;
    }

    /// <summary>The attached files as JSON (empty: none); at most <see cref="Conversation.MaxAttachments"/>.</summary>
    public string AttachmentsJson { get; private set; } = "";

    public IReadOnlyList<MessageAttachment> Attachments =>
        AttachmentsJson.Length == 0 ? [] : System.Text.Json.JsonSerializer.Deserialize<List<MessageAttachment>>(AttachmentsJson) ?? [];

    /// <summary>
    /// External chats: the id both tenants' copies know this message by ("" elsewhere), and whether a change still has to be
    /// sent to the other tenant (<see cref="PeerPending"/>: a new message, an edit or a removal). Messages received from the
    /// other tenant are never pending.
    /// </summary>
    public string ExternalId { get; private set; } = "";
    public bool PeerPending { get; private set; }

    internal void MakeExternal(string externalId, bool delivered)
    {
        ExternalId = externalId;
        PeerPending = !delivered;
    }

    /// <summary>The other tenant has it now.</summary>
    public void MarkDelivered() => PeerPending = false;

    /// <summary>The sender's copy changed (text or removal): applied here, no window, no sender check (the receiver verified the sender).</summary>
    internal void ApplyRemote(string text, bool deleted, DateTimeOffset now)
    {
        if (IsDeleted) return;
        if (deleted)
        {
            Text = "";
            SearchText = "";
            DeletedAt = now;
            return;
        }
        var clean = text?.Trim() ?? "";
        if (clean.Length == 0 || clean.Length > Conversation.TextMaxLength) throw new DomainException($"A message is 1 to {Conversation.TextMaxLength} characters.");
        if (clean == Text) return;
        Text = clean;
        SearchText = ArabicText.Normalize(clean);
        EditedAt = now;
    }

    public bool IsDeleted => DeletedAt is not null;

    public IReadOnlyList<string> Mentions => MentionsCsv.Length == 0 ? [] : MentionsCsv.Split(',');

    /// <summary>Only the sender, only while not deleted, and only within <paramref name="window"/> of writing.</summary>
    public void Edit(string by, string text, IReadOnlyList<string> mentions, DateTimeOffset now, TimeSpan window)
    {
        if (by != SenderId) throw new DomainException("Only the sender can edit a message.");
        if (IsDeleted) throw new DomainException("A deleted message cannot be edited.");
        if (now - CreatedAt > window) throw new DomainException($"A message can be edited for {window.TotalMinutes:0} minutes after it was written.");
        var clean = text?.Trim() ?? "";
        if (clean.Length == 0 && AttachmentsJson.Length == 0) throw new DomainException("A message cannot be empty.");
        if (clean.Length > Conversation.TextMaxLength) throw new DomainException($"A message is at most {Conversation.TextMaxLength} characters.");
        Text = clean;
        MentionsCsv = string.Join(',', mentions);
        SearchText = ArabicText.Normalize(clean);
        EditedAt = now;
        if (ExternalId.Length > 0) PeerPending = true;
    }

    /// <summary>The sender, or the conversation's owner (<paramref name="byOwner"/>), removes the text.</summary>
    public void Delete(string by, bool byOwner, DateTimeOffset now)
    {
        if (by != SenderId && !byOwner) throw new DomainException("Only the sender or the owner can delete a message.");
        if (IsDeleted) return;
        Text = "";
        SearchText = "";
        MentionsCsv = "";
        AttachmentsJson = "";
        DeletedAt = now;
        if (ExternalId.Length > 0 && SenderId == by) PeerPending = true;
    }

    /// <summary>A moderator removes the text in this organisation's copy (the other tenant's copy of an external chat is theirs).</summary>
    public void RemoveByModerator(DateTimeOffset now)
    {
        if (IsDeleted) return;
        Text = "";
        SearchText = "";
        MentionsCsv = "";
        AttachmentsJson = "";
        DeletedAt = now;
    }

    /// <summary>Retention: removes an old message the same way a delete does, by nobody in particular.</summary>
    public void Purge(DateTimeOffset now)
    {
        if (IsDeleted) return;
        Delete(SenderId, byOwner: false, now);
    }
}
