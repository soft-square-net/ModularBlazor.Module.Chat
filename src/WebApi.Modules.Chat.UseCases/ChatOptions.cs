namespace soft.square.net.WebApi.Modules.Chat.UseCases;

/// <summary>Module settings (section <c>Chat</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ChatOptions
{
    /// <summary>The largest page a list or search returns.</summary>
    public int MaxPageSize { get; set; } = 100;

    /// <summary>Minutes after writing during which the sender can edit a message.</summary>
    public int EditWindowMinutes { get; set; } = 15;

    /// <summary>Days a message is kept before the retention job removes its text (a tombstone stays); 0 keeps everything.</summary>
    public int RetentionDays { get; set; }

    /// <summary>How often the retention job runs.</summary>
    public TimeSpan RetentionInterval { get; set; } = TimeSpan.FromHours(6);
}
