namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>
/// A file a message points to: Storage's id of the file and a snapshot of its name, size and type (names change, the id
/// does not). Chat keeps no copy; the file stays in Storage under Storage's own access rules.
/// </summary>
public sealed record MessageAttachment(string FileId, string Name, long Size, string ContentType);
