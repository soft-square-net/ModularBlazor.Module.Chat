using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Encryption;

/// <param name="Available">The host provides the key service (platform 1.0.0-preview.45 or later); without it encryption cannot be switched on.</param>
/// <param name="Remaining">Messages still stored in clear text; they are sealed in the background after the switch.</param>
public sealed record EncryptionDto(bool Available, bool Enabled, int ActiveKeyVersion, DateTimeOffset? EnabledAt, bool BackfillDone, int Remaining);

public sealed record GetEncryptionQuery : ICommand<Result<EncryptionDto>>;

public sealed class GetEncryptionHandler(IRepository<ChatEncryptionSettings> settings, IRepository<Message> messages, ITenantDataKeys? keys = null)
    : ICommandHandler<GetEncryptionQuery, Result<EncryptionDto>>
{
    public async ValueTask<Result<EncryptionDto>> Handle(GetEncryptionQuery query, CancellationToken ct)
    {
        var s = await settings.FirstOrDefaultAsync(new EncryptionSettingsSpec(), ct);
        var remaining = s is { Enabled: true, BackfillDone: false } ? await messages.CountAsync(new MessagesToSealSpec(int.MaxValue, s.ActiveKeyVersion), ct) : 0;
        return new EncryptionDto(keys is not null, s?.Enabled == true, s?.ActiveKeyVersion ?? 0, s?.EnabledAt, s?.BackfillDone == true, remaining);
    }
}

public sealed record EnableEncryptionCommand : ICommand<Result<EncryptionDto>>;

/// <summary>
/// Switches encryption at rest on for the tenant, for good: makes the tenant's first data key (wrapped by the host's key
/// ring), turns the switch on and audits it. New and changed messages are sealed at once; a background job seals the older
/// ones. Takes up to a minute to reach every replica.
/// </summary>
public sealed class EnableEncryptionHandler(IRepository<ChatEncryptionSettings> settings, IRepository<ChatDataKey> dataKeys, IRepository<Message> messages,
    IChatCipher cipher, ITenantContext tenant, IAccessScopes access, AuditWriter audit, TimeProvider clock, ITenantDataKeys? keys = null)
    : ICommandHandler<EnableEncryptionCommand, Result<EncryptionDto>>
{
    public async ValueTask<Result<EncryptionDto>> Handle(EnableEncryptionCommand command, CancellationToken ct)
    {
        if (keys is null || tenant.Tenant?.Id is not { Length: > 0 } tenantId)
            return Result<EncryptionDto>.Invalid(new ValidationError("Encryption", "This host does not provide encryption keys (it needs platform 1.0.0-preview.45 or later)."));
        var now = clock.GetUtcNow();
        var s = await settings.FirstOrDefaultAsync(new EncryptionSettingsSpec(), ct);
        if (s is { Enabled: true }) return Result<EncryptionDto>.Conflict("Encryption is already on.");

        const int version = 1;
        if (!(await dataKeys.ListAsync(new DataKeysSpec(), ct)).Any(k => k.Version == version))
            await dataKeys.AddAsync(new ChatDataKey(version, keys.CreateWrapped("chat.messages", tenantId, version), now), ct);
        var isNew = s is null;
        s ??= new ChatEncryptionSettings();
        s.Enable(version, access.UserId ?? "", now);
        if (isNew) await settings.AddAsync(s, ct); else await settings.UpdateAsync(s, ct);
        await audit.WriteAsync("encryption.enable", "chat", null, ct);
        cipher.Refresh();
        return new EncryptionDto(true, true, version, s.EnabledAt, false, await messages.CountAsync(new MessagesToSealSpec(int.MaxValue, version), ct));
    }
}

public sealed record RotateEncryptionCommand : ICommand<Result<EncryptionDto>>;

/// <summary>
/// Makes a new data key and seals new values with it; the background job then seals the older values again with it. Old keys
/// stay (until every value is re-sealed they are still needed, and they are not retired afterwards). Other replicas pick up
/// the new key within a minute; values they write meanwhile are sealed with the old key and are fixed by the next rotation.
/// </summary>
public sealed class RotateEncryptionHandler(IRepository<ChatEncryptionSettings> settings, IRepository<ChatDataKey> dataKeys, IRepository<Message> messages,
    IChatCipher cipher, ITenantContext tenant, AuditWriter audit, TimeProvider clock, ITenantDataKeys? keys = null)
    : ICommandHandler<RotateEncryptionCommand, Result<EncryptionDto>>
{
    public async ValueTask<Result<EncryptionDto>> Handle(RotateEncryptionCommand command, CancellationToken ct)
    {
        if (keys is null || tenant.Tenant?.Id is not { Length: > 0 } tenantId)
            return Result<EncryptionDto>.Invalid(new ValidationError("Encryption", "This host does not provide encryption keys (it needs platform 1.0.0-preview.45 or later)."));
        var s = await settings.FirstOrDefaultAsync(new EncryptionSettingsSpec(), ct);
        if (s is not { Enabled: true }) return Result<EncryptionDto>.Conflict("Encryption is not on.");
        if (!s.BackfillDone) return Result<EncryptionDto>.Conflict("The previous sealing is still running; rotate again when it is done.");

        var version = (await dataKeys.ListAsync(new DataKeysSpec(), ct)).Max(k => k.Version) + 1;
        await dataKeys.AddAsync(new ChatDataKey(version, keys.CreateWrapped("chat.messages", tenantId, version), clock.GetUtcNow()), ct);
        s.Rotate(version);
        await settings.UpdateAsync(s, ct);
        await audit.WriteAsync("encryption.rotate", "chat", null, ct);
        cipher.Refresh();
        return new EncryptionDto(true, true, version, s.EnabledAt, false, await messages.CountAsync(new MessagesToSealSpec(int.MaxValue, version), ct));
    }
}

/// <summary>
/// The background job's step (after switching on, and after a rotation): seals up to <see cref="Batch"/> messages not sealed with the active key (a save seals what it writes), and, when none
/// are left, the previews and report copies in one pass, then marks the tenant done. Returns how many messages it sealed;
/// 0 once everything is sealed. Safe to run on several replicas at once (a second run finds less or nothing).
/// </summary>
public sealed record EncryptExistingCommand(int Batch = 200) : ICommand<Result<int>>;

public sealed class EncryptExistingHandler(IRepository<ChatEncryptionSettings> settings, IRepository<Message> messages, IRepository<Conversation> chats,
    IRepository<MessageReport> reports, IChatCipher cipher) : ICommandHandler<EncryptExistingCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(EncryptExistingCommand command, CancellationToken ct)
    {
        if (!cipher.IsEnabled) return 0;
        var s = await settings.FirstOrDefaultAsync(new EncryptionSettingsSpec(), ct);
        if (s is not { Enabled: true, BackfillDone: false }) return 0;

        var batch = Math.Clamp(command.Batch, 1, 1000);
        var old = await messages.ListAsync(new MessagesToSealSpec(batch, s.ActiveKeyVersion), ct);
        if (old.Count > 0)
        {
            await messages.UpdateRangeAsync(old, ct); // marks every column changed: the save seals text and files, drops the search text
            return old.Count;
        }

        // No clear message is left; seal the previews and report copies once (new ones are sealed as they are written).
        for (var after = 0; ;)
        {
            var page = await chats.ListAsync(new PreviewsToSealSpec(after, 500, s.ActiveKeyVersion), ct);
            if (page.Count == 0) break;
            await chats.UpdateRangeAsync(page, ct);
            after = page.Max(c => c.Id);
        }
        for (var after = 0; ;)
        {
            var page = await reports.ListAsync(new ReportsToSealSpec(after, 500, s.ActiveKeyVersion), ct);
            if (page.Count == 0) break;
            await reports.UpdateRangeAsync(page, ct);
            after = page.Max(r => r.Id);
        }
        s.MarkBackfillDone();
        await settings.UpdateAsync(s, ct);
        return 0;
    }
}
