namespace soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;

/// <summary>
/// The tenant's encryption-at-rest switch (one row). Off until an administrator turns it on; there is no way back (it
/// would mean writing clear text again). When on, new and changed message text, attachment lists, conversation previews
/// and report copies are stored sealed (see <see cref="IChatCipher"/>); a background job seals the older ones.
/// </summary>
public sealed class ChatEncryptionSettings : AggregateRoot<int>, ITenantOwned
{
    public string TenantId { get; set; } = "";
    public bool Enabled { get; private set; }

    /// <summary>The key version new values are sealed with.</summary>
    public int ActiveKeyVersion { get; private set; }

    public DateTimeOffset? EnabledAt { get; private set; }
    public string EnabledBy { get; private set; } = "";

    /// <summary>The job has sealed every older message, conversation preview and report copy.</summary>
    public bool BackfillDone { get; private set; }

    public void Enable(int keyVersion, string by, DateTimeOffset now)
    {
        if (Enabled) throw new DomainException("Encryption is already on.");
        Enabled = true;
        ActiveKeyVersion = keyVersion;
        EnabledAt = now;
        EnabledBy = by;
    }

    /// <summary>A new key becomes the one new values are sealed with; the job seals everything again with it.</summary>
    public void Rotate(int keyVersion)
    {
        if (!Enabled) throw new DomainException("Encryption is not on.");
        if (keyVersion <= ActiveKeyVersion) throw new DomainException("The new key must be newer than the active one.");
        ActiveKeyVersion = keyVersion;
        BackfillDone = false;
    }

    public void MarkBackfillDone() => BackfillDone = true;
}

/// <summary>
/// One data key of the tenant, kept wrapped: only this host's key ring opens it (<c>ITenantDataKeys</c>). A database
/// backup holds the wrapped key and the sealed data, and neither is readable without the key ring.
/// </summary>
public sealed class ChatDataKey : AggregateRoot<int>, ITenantOwned
{
    private ChatDataKey() { } // EF Core

    public ChatDataKey(int version, string wrapped, DateTimeOffset now)
    {
        Version = version;
        Wrapped = wrapped;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public int Version { get; private set; }
    public string Wrapped { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>
/// Seals and opens the text the module stores. The DbContext uses it on every save and read, so the use cases always
/// see clear text. A value that is not sealed passes through <see cref="Open"/> unchanged, which is how a tenant that
/// switches encryption on keeps reading its older messages.
/// </summary>
public interface IChatCipher
{
    /// <summary>New and changed values are sealed.</summary>
    bool IsEnabled { get; }

    /// <summary>The key version new values are sealed with (0 while off).</summary>
    int ActiveVersion { get; }

    /// <summary>The sealed form of <paramref name="clear"/>; <paramref name="field"/> names what it is (it is authenticated with the tenant). Empty stays empty.</summary>
    string Seal(string field, string clear);

    /// <summary>The clear text of a stored value; a value that is not sealed is returned as it is.</summary>
    string Open(string field, string stored);

    /// <summary>Forgets what was loaded for the tenant (after the switch changed); the next use loads it again.</summary>
    void Refresh();
}

/// <summary>The names the fields are sealed under.</summary>
public static class ChatFields
{
    public const string MessageText = "message.text";
    public const string MessageAttachments = "message.attachments";
    public const string ConversationPreview = "conversation.preview";
    public const string ReportText = "report.text";
    public const string ReportNote = "report.note";
}

/// <summary>The tenant's switch row.</summary>
public sealed class EncryptionSettingsSpec : SingleResultSpecification<ChatEncryptionSettings>
{
    public EncryptionSettingsSpec() { }
}

public sealed class DataKeysSpec : Specification<ChatDataKey>
{
    public DataKeysSpec() => Query.OrderBy(k => k.Version);
}

/// <summary>Messages not sealed with the active key (clear text, or an older key) that have text or files, oldest first.</summary>
public sealed class MessagesToSealSpec : Specification<ConversationAggregate.Message>
{
    public MessagesToSealSpec(int take, int activeVersion) =>
        Query.Where(m => m.KeyVersion != activeVersion && (m.Text != "" || m.AttachmentsJson != "")).OrderBy(m => m.Id).Take(take);
}

/// <summary>The newest messages that still have text, in the given conversations, for the search of a tenant that encrypts.</summary>
public sealed class RecentMessagesSpec : Specification<ConversationAggregate.Message>
{
    public RecentMessagesSpec(IReadOnlyCollection<int> conversationIds, int take) =>
        Query.Where(m => conversationIds.Contains(m.ConversationId) && m.DeletedAt == null && m.Text != "")
            .OrderByDescending(m => m.Id).Take(take).AsNoTracking();
}

/// <summary>Conversations with a preview, after the given id (for the one pass that seals older previews).</summary>
public sealed class PreviewsToSealSpec : Specification<ConversationAggregate.Conversation>
{
    public PreviewsToSealSpec(int afterId, int take, int activeVersion)
    {
        var prefix = $"v{activeVersion}.";
        Query.Where(c => c.Id > afterId && c.LastMessagePreview != "" && !c.LastMessagePreview.StartsWith(prefix)).OrderBy(c => c.Id).Take(take);
    }
}

/// <summary>Reports with a text copy or a note, after the given id (for the one pass that seals older reports).</summary>
public sealed class ReportsToSealSpec : Specification<ModerationAggregate.MessageReport>
{
    public ReportsToSealSpec(int afterId, int take, int activeVersion)
    {
        var prefix = $"v{activeVersion}.";
        Query.Where(r => r.Id > afterId && ((r.TextCopy != "" && !r.TextCopy.StartsWith(prefix)) || (r.Note != "" && !r.Note.StartsWith(prefix)))).OrderBy(r => r.Id).Take(take);
    }
}
