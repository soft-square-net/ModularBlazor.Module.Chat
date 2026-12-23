namespace soft.square.net.WebApi.Modules.Chat.UseCases.External;

public sealed record ExternalPolicyDto(bool Enabled, string Mode, IReadOnlyList<string> Tenants, bool AllowCalls = false, bool AllowGroupCalls = false);

/// <summary>The caller's own settings; <see cref="ExternalEnabled"/>: their tenant allows chats with other tenants at all.</summary>
public sealed record ChatProfileDto(string Handle, bool Discoverable, bool ExternalEnabled);

/// <summary>An invitation as its holder sees it. An outgoing one has no name (the inviter learns who it was only after an accept).</summary>
public sealed record InvitationDto(int Id, string Direction, string OtherName, string Note, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>The one answer to an invitation request, whether or not anyone could be reached.</summary>
public sealed record InvitationSent(string Message);
