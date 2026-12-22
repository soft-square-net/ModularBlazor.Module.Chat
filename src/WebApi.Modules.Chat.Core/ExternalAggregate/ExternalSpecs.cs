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
