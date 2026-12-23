namespace soft.square.net.WebApi.Modules.Chat.UseCases;

/// <summary>Module settings (section <c>Chat</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ChatOptions
{
    /// <summary>
    /// Encrypting tenants: how many of the newest messages (in the caller's conversations) the search looks through, in memory.
    /// Search of an encrypted tenant covers recent messages only, because sealed text cannot be searched in the database.
    /// </summary>
    public int EncryptedSearchWindow { get; set; } = 1000;

    /// <summary>The largest page a list or search returns.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>Minutes after writing during which the sender can edit a message.</summary>
    public int EditWindowMinutes { get; set; } = 15;

    /// <summary>Days a message is kept before the retention job removes its text (a tombstone stays); 0 keeps everything.</summary>
    public int RetentionDays { get; set; }

    /// <summary>How often the retention job runs.</summary>
    public TimeSpan RetentionInterval { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Minutes a chat's newest message stays unread before the notice job makes a notice for the person.</summary>
    public int NoticeAfterMinutes { get; set; } = 10;

    /// <summary>How often the notice job runs; zero or less switches notices (and the mail digest) off.</summary>
    public TimeSpan NoticeInterval { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Mail people about their new notices, one mail per person per pass (members can still switch the kind off in their mail choices). Off by default.</summary>
    public bool MailDigest { get; set; }

    /// <summary>The most reports one person can make in an hour; 0 switches the limit off. Stops report floods against moderators.</summary>
    public int MaxReportsPerHour { get; set; } = 20;

    /// <summary>Seconds a heartbeat keeps a person "online".</summary>
    public int PresenceSeconds { get; set; } = 75;

    /// <summary>Switches audio and video calls (T5) on. Calls need ICE servers to cross networks; on one network or one machine they work without.</summary>
    public bool CallsEnabled { get; set; } = true;

    /// <summary>STUN/TURN server URLs handed to the browser, e.g. <c>stun:turn.example.org:3478</c>. Empty: no server (local network only).</summary>
    public string[] StunUrls { get; set; } = [];

    /// <summary>TURN server URLs (<c>turn:host:3478?transport=udp</c>, <c>turns:...</c>). Needs <see cref="TurnSecret"/>.</summary>
    public string[] TurnUrls { get; set; } = [];

    /// <summary>The shared secret of the TURN server (coturn <c>static-auth-secret</c>, "use-auth-secret"): the module makes a user name (expiry:user) and a password valid for <see cref="TurnMinutes"/>. Never sent to browsers.</summary>
    public string? TurnSecret { get; set; }

    /// <summary>Minutes a TURN credential lives.</summary>
    public int TurnMinutes { get; set; } = 60;

    /// <summary>Seconds a call rings before the caller gives up (the page enforces it; the server only relays).</summary>
    public int RingSeconds { get; set; } = 45;

    /// <summary>The media server (SFU, LiveKit) for group calls (T7), as the browser reaches it: <c>wss://sfu.example.org</c>. Empty: group calls are off.</summary>
    public string? SfuUrl { get; set; }

    /// <summary>The API key of the media server. Not secret by itself: it names the key the token is signed with.</summary>
    public string? SfuApiKey { get; set; }

    /// <summary>The API secret of the media server: signs the join tokens and checks its webhooks. Never sent to browsers.</summary>
    public string? SfuApiSecret { get; set; }

    /// <summary>Minutes a join token lives (it only has to survive the connect; the browser asks again to reconnect later).</summary>
    public int SfuTokenMinutes { get; set; } = 10;

    /// <summary>The most members a group or channel can have and still ring everybody when a call starts.</summary>
    public int GroupCallRingLimit { get; set; } = 200;

    public bool GroupCallsOn => CallsEnabled && !string.IsNullOrWhiteSpace(SfuUrl) && !string.IsNullOrWhiteSpace(SfuApiKey) && !string.IsNullOrWhiteSpace(SfuApiSecret);
}
