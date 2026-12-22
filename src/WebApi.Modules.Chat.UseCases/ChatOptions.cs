namespace soft.square.net.WebApi.Modules.Chat.UseCases;

/// <summary>Module settings (section <c>Chat</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class ChatOptions
{
    /// <summary>The largest page a list or search returns.</summary>
    public int MaxPageSize { get; set; } = 100;
}
