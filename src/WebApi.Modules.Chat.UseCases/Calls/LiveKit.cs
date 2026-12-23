using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

/// <summary>
/// The only things the module needs of the media server (LiveKit): a signed join token, and the check of its webhooks.
/// Both are plain HS256 JWTs signed with the API secret, so no SDK is needed. The media server keeps no accounts: it knows a
/// room name and what the token allows.
/// </summary>
public static class LiveKit
{
    /// <summary>The room of a group or channel: <c>chat-{tenant}-{conversation}</c>. The tenant is in the name so a webhook finds its way back.</summary>
    public static string RoomName(string tenantId, int conversationId) => $"chat-{tenantId}-{conversationId}";

    /// <summary>
    /// The room of an external chat, shared by the two organisations: <c>chatx-{host}-{pair}</c>, where the host is the organisation that
    /// keeps the history (see <see cref="HostTenant"/>). The prefix differs from <c>chat-</c> on purpose, so it never reads as a
    /// tenant and a conversation (<see cref="ParseRoom"/> answers null for it). The host is in the name because the media server's
    /// webhook carries no tenant. A pair id is 32 hex digits, so the last dash always splits the two.
    /// </summary>
    public static string PairRoomName(string hostTenant, string pairId) => $"chatx-{hostTenant}-{pairId}";

    /// <summary>The host tenant and pair id of a room made by <see cref="PairRoomName"/>, or null.</summary>
    public static (string Host, string Pair)? ParsePairRoom(string? room)
    {
        if (room is not { Length: > 9 } || !room.StartsWith("chatx-", StringComparison.Ordinal)) return null;
        var last = room.LastIndexOf('-');
        if (last <= 6 || last == room.Length - 1) return null;
        return (room[6..last], room[(last + 1)..]);
    }

    /// <summary>The tenant that mints the tokens and keeps the history of a pair room: the smaller tenant id, so both sides agree without asking and a call started from both sides is one room.</summary>
    public static string HostTenant(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a : b;

    /// <summary>The media-server identity of a person in a pair room: the tenant is part of it, so users of different tenants never clash.</summary>
    public static string GuestIdentity(string tenantId, string userId) => $"{tenantId}:{userId}";

    /// <summary>The tenant and conversation of a room name made by <see cref="RoomName"/>, or null.</summary>
    public static (string Tenant, int Conversation)? ParseRoom(string? room)
    {
        if (room is not { Length: > 7 } || !room.StartsWith("chat-", StringComparison.Ordinal)) return null;
        var last = room.LastIndexOf('-');
        if (last <= 5 || !int.TryParse(room.AsSpan(last + 1), out var id) || id <= 0) return null;
        return (room[5..last], id);
    }

    /// <summary>The display name of a tenant for the tiles of a pair room, or null when the deployment does not know it.</summary>
    public static string? OrganisationOf(Contracts.Tenancy.ITenantDirectory? directory, string tenantId) => OrganisationName(directory?.Find(tenantId)?.Name);

    private static string? OrganisationName(string? name)
    {
        var clean = name?.Trim();
        return string.IsNullOrEmpty(clean) ? null : clean.Length > 100 ? clean[..100] : clean;
    }

    /// <summary>A token that lets <paramref name="identity"/> join only <paramref name="room"/>. <paramref name="admin"/> adds the right to mute and remove people.</summary>
    public static string Token(ChatOptions o, string room, string identity, string name, bool admin, DateTimeOffset now, string? organisation = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["iss"] = o.SfuApiKey!,
            ["sub"] = identity,
            ["name"] = name,
            ["nbf"] = now.ToUnixTimeSeconds() - 5,
            ["exp"] = now.AddMinutes(o.SfuTokenMinutes).ToUnixTimeSeconds(),
            ["video"] = new Dictionary<string, object>
            {
                ["room"] = room, ["roomJoin"] = true, ["canPublish"] = true, ["canSubscribe"] = true, ["canPublishData"] = true, ["roomAdmin"] = admin,
            },
        };
        // The person's organisation, for the tile caption in a room shared by two organisations (T8). The page reads it from the participant's metadata.
        if (OrganisationName(organisation) is { } org) claims["metadata"] = System.Text.Json.JsonSerializer.Serialize(new { org });
        return Sign(claims, o.SfuApiSecret!);
    }

    /// <summary>
    /// Checks a webhook: its <c>Authorization</c> header is a token signed with the API secret that carries the SHA-256 of the body.
    /// </summary>
    public static bool VerifyWebhook(ChatOptions o, string? authorization, string body)
    {
        if (string.IsNullOrWhiteSpace(authorization) || string.IsNullOrEmpty(o.SfuApiSecret)) return false;
        var parts = authorization.Trim().Split('.');
        if (parts.Length != 3) return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(o.SfuApiSecret), Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
        byte[] given;
        try { given = Base64Url.Decode(parts[2]); } catch (FormatException) { return false; }
        if (!CryptographicOperations.FixedTimeEquals(expected, given)) return false;
        try
        {
            using var payload = JsonDocument.Parse(Base64Url.Decode(parts[1]));
            var root = payload.RootElement;
            if (root.TryGetProperty("iss", out var iss) && iss.GetString() != o.SfuApiKey) return false;
            if (!root.TryGetProperty("sha256", out var sha)) return false;
            var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
            return string.Equals(sha.GetString(), hash, StringComparison.Ordinal);
        }
        catch (Exception e) when (e is JsonException or FormatException) { return false; }
    }

    private static string Sign(Dictionary<string, object> claims, string secret)
    {
        var header = Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var payload = Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(claims));
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes(header + "." + payload));
        return header + "." + payload + "." + Base64Url.Encode(signature);
    }

    public static class Base64Url
    {
        public static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static byte[] Decode(string text)
        {
            var s = text.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        }
    }
}
