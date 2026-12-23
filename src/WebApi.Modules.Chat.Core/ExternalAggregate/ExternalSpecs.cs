namespace soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;

public sealed class ProfileOfSpec : SingleResultSpecification<ChatProfile>
{
    public ProfileOfSpec(string userId) => Query.Where(p => p.UserId == userId);
}

public sealed class ProfileByHandleSpec : SingleResultSpecification<ChatProfile>
{
    public ProfileByHandleSpec(string handle) => Query.Where(p => p.Handle == handle);
}

public sealed class InvitationsOfSpec : Specification<ExternalInvitation>
{
    public InvitationsOfSpec(string userId) => Query.Where(i => i.LocalUserId == userId).OrderByDescending(i => i.Id).Take(200);
}

public sealed class InvitationByIdSpec : SingleResultSpecification<ExternalInvitation>
{
    public InvitationByIdSpec(int id, string userId) => Query.Where(i => i.Id == id && i.LocalUserId == userId);
}

public sealed class InvitationByPairSpec : SingleResultSpecification<ExternalInvitation>
{
    public InvitationByPairSpec(string pairId, InvitationDirection direction) => Query.Where(i => i.PairId == pairId && i.Direction == direction);
}

public sealed class BlockedSpec : SingleResultSpecification<ExternalBlock>
{
    public BlockedSpec(string userId, string blockedTenantId, string blockedUserId) =>
        Query.Where(b => b.UserId == userId && b.BlockedTenantId == blockedTenantId && b.BlockedUserId == blockedUserId);
}

public sealed class PolicySpec : SingleResultSpecification<ExternalPolicy>
{
    public PolicySpec() { }
}

public sealed class CallGuestsOfPairSpec : Specification<ExternalCallGuest>
{
    public CallGuestsOfPairSpec(string pairId) => Query.Where(g => g.PairId == pairId).OrderBy(g => g.Id);
}

public sealed class CallGuestByIdSpec : SingleResultSpecification<ExternalCallGuest>
{
    public CallGuestByIdSpec(int id) => Query.Where(g => g.Id == id);
}

/// <summary>This colleague of ours was proposed, and the other organisation accepted (the row that lets them join).</summary>
public sealed class AcceptedOwnGuestSpec : SingleResultSpecification<ExternalCallGuest>
{
    public AcceptedOwnGuestSpec(string userId, string pairId) =>
        Query.Where(g => g.Direction == GuestDirection.Outgoing && g.UserId == userId && g.PairId == pairId && g.Status == GuestStatus.Accepted);
}

/// <summary>A colleague of the other organisation that our pair member accepted (checked when they ask for a token).</summary>
public sealed class AcceptedOtherGuestSpec : SingleResultSpecification<ExternalCallGuest>
{
    public AcceptedOtherGuestSpec(string pairId, string otherUserId) =>
        Query.Where(g => g.Direction == GuestDirection.Incoming && g.PairId == pairId && g.UserId == otherUserId && g.Status == GuestStatus.Accepted);
}

/// <summary>Every call this colleague of ours was added to and may join.</summary>
public sealed class MyCallInvitationsSpec : Specification<ExternalCallGuest>
{
    public MyCallInvitationsSpec(string userId) =>
        Query.Where(g => g.Direction == GuestDirection.Outgoing && g.UserId == userId && g.Status == GuestStatus.Accepted).OrderByDescending(g => g.Id).Take(50);
}

