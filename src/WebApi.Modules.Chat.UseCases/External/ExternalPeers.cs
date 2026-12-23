using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.External;

/// <summary>
/// How a tenant's Chat reaches another tenant's Chat. It runs one of the module's own commands inside the other tenant's
/// scope (that tenant's database, that tenant's rules): there is no other way across, and no endpoint takes such a command from
/// a client. This is the module's single door between tenants, kept behind one interface so a platform service can replace it.
/// </summary>
public interface IExternalPeers
{
    /// <summary>The ids of the other active tenants (not <paramref name="myTenantId"/>).</summary>
    IReadOnlyList<string> OtherTenantIds(string myTenantId);

    /// <summary>Runs <paramref name="command"/> in the tenant's scope; a tenant that is gone or fails answers a failed result.</summary>
    Task<Result<T>> SendAsync<T>(string tenantId, ICommand<Result<T>> command, CancellationToken ct);
}

/// <summary>Pushes a new, edited or removed message of an external chat to the other tenant, and marks it delivered.</summary>
public sealed class ExternalSync(IExternalPeers peers, ITenantContext tenant, IRepository<Message> messages, IRepository<ExternalPolicy> policies)
{
    /// <summary>Chats with a tenant work only while this tenant allows them (the other tenant checks its own side).</summary>
    public async Task EnsureAllowedAsync(Conversation chat, CancellationToken ct)
    {
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (!ExternalPolicy.Allows(policy, chat.PeerTenantId ?? ""))
            throw new DomainException("Chats with other organisations are switched off for your organisation, or for that one. The history stays; no new messages.");
    }

    /// <summary>True when the other tenant has the message now. Failures leave it pending for the outbox.</summary>
    public async Task<bool> PushAsync(Conversation chat, Message message, CancellationToken ct)
    {
        if (chat.Kind != ConversationKind.External || !message.PeerPending || message.ExternalId.Length == 0 || chat.PeerTenantId is null) return false;
        var mine = tenant.TenantId;
        if (mine is null) return false;
        var command = new ReceiveExternalMessageCommand(chat.Key[2..], mine, message.SenderId, message.ExternalId, message.Text, message.IsDeleted, message.CreatedAt);
        try
        {
            var result = await peers.SendAsync(chat.PeerTenantId, command, ct);
            if (!result.IsSuccess) return false;
            message.MarkDelivered();
            await messages.UpdateAsync(message, ct);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
