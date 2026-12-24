using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;

/// <summary>
/// Encryption at rest, in one place. Reading: every message, conversation and report that comes out of the database has its
/// sealed values opened, so the use cases and the mapping to DTOs see clear text (also in no-tracking queries). Saving: when
/// the tenant's switch is on, new and changed values are sealed just before the write, and put back to clear text right after,
/// so the objects in memory stay readable and the change tracker sees no change. Search text is not stored for sealed messages.
/// <para>Registered as an <c>IInterceptor</c> in the module's container (<see cref="InfrastructureServiceExtensions"/>), which the platform puts into the
/// module's own EF service provider: EF refuses a materialization interceptor in the context options there.</para>
/// </summary>
public sealed class ChatDataInterceptor : SaveChangesInterceptor, IMaterializationInterceptor
{
    public static readonly ChatDataInterceptor Instance = new();

    /// <summary>What was replaced by sealed text during one save, to put back afterwards.</summary>
    private readonly ConditionalWeakTable<DbContext, List<Sealed>> _pending = new();

    private sealed record Sealed(PropertyEntry Property, string Clear);

    // ------------------------------------------------------------------ reading

    public object InitializedInstance(MaterializationInterceptionData materializationData, object instance)
    {
        if (materializationData.Context is not ChatDbContext { Cipher: { } cipher }) return instance;
        switch (instance)
        {
            case Message m when MaybeSealed(m.Text) || MaybeSealed(m.AttachmentsJson):
                m.UseClearText(cipher.Open(ChatFields.MessageText, m.Text), cipher.Open(ChatFields.MessageAttachments, m.AttachmentsJson));
                break;
            case Conversation c when MaybeSealed(c.LastMessagePreview):
                c.UseClearPreview(cipher.Open(ChatFields.ConversationPreview, c.LastMessagePreview));
                break;
            case MessageReport r when MaybeSealed(r.TextCopy) || MaybeSealed(r.Note):
                r.UseClearText(cipher.Open(ChatFields.ReportNote, r.Note), cipher.Open(ChatFields.ReportText, r.TextCopy));
                break;
        }
        return instance;
    }

    private static bool MaybeSealed(string text) => text.Length > 4 && text[0] == 'v';

    // ------------------------------------------------------------------ saving

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Seal(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Seal(eventData.Context);
        return new(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Restore(eventData.Context, saved: true);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Restore(eventData.Context, saved: true);
        return new(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Restore(eventData.Context, saved: false);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Restore(eventData.Context, saved: false);
        return Task.CompletedTask;
    }

    private void Seal(DbContext? context)
    {
        if (context is not ChatDbContext { Cipher: { IsEnabled: true } cipher }) return;
        context.ChangeTracker.DetectChanges();
        var done = new List<Sealed>();
        foreach (var entry in context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
        {
            switch (entry.Entity)
            {
                case Message m:
                {
                    var any = SealProperty(entry, nameof(Message.Text), ChatFields.MessageText, cipher, done);
                    any |= SealProperty(entry, nameof(Message.AttachmentsJson), ChatFields.MessageAttachments, cipher, done);
                    if (any || entry.State == EntityState.Added)
                    {
                        // Search runs over the recent messages in memory instead (the folded text would be a second clear copy).
                        if (entry.Property(nameof(Message.SearchText)).CurrentValue is string { Length: > 0 }) entry.Property(nameof(Message.SearchText)).CurrentValue = "";
                        if (any) entry.Property(nameof(Message.KeyVersion)).CurrentValue = cipher.ActiveVersion;
                    }
                    break;
                }
                case Conversation:
                    SealProperty(entry, nameof(Conversation.LastMessagePreview), ChatFields.ConversationPreview, cipher, done);
                    break;
                case MessageReport:
                    SealProperty(entry, nameof(MessageReport.TextCopy), ChatFields.ReportText, cipher, done);
                    SealProperty(entry, nameof(MessageReport.Note), ChatFields.ReportNote, cipher, done);
                    break;
            }
        }
        if (done.Count > 0) _pending.AddOrUpdate(context, done);
    }

    private static bool SealProperty(EntityEntry entry, string name, string field, IChatCipher cipher, List<Sealed> done)
    {
        var property = entry.Property(name);
        if (entry.State == EntityState.Modified && !property.IsModified) return false;
        if (property.CurrentValue is not string { Length: > 0 } clear) return false;
        var sealedText = cipher.Seal(field, clear);
        if (ReferenceEquals(sealedText, clear) || sealedText == clear) return false;
        property.CurrentValue = sealedText;
        done.Add(new Sealed(property, clear));
        return true;
    }

    private void Restore(DbContext? context, bool saved)
    {
        if (context is null || !_pending.TryGetValue(context, out var done)) return;
        _pending.Remove(context);
        foreach (var (property, clear) in done)
        {
            property.CurrentValue = clear;
            if (saved)
            {
                property.OriginalValue = clear;
                property.IsModified = false;
            }
        }
    }
}
