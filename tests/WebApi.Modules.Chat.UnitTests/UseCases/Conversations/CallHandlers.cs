using System.Security.Cryptography;
using System.Text;
using Ardalis.Specification;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>T5a: ICE servers with time-limited TURN credentials, and the call signal relay.</summary>
public class CallHandlers
{
    private readonly IReadRepository<Conversation> _chats = Substitute.For<IReadRepository<Conversation>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ILiveNotifier _notifier = Substitute.For<ILiveNotifier>();
    private readonly IReadRepository<ExternalPolicy> _policies = Substitute.For<IReadRepository<ExternalPolicy>>();
    private readonly IReadRepository<ExternalBlock> _blocks = Substitute.For<IReadRepository<ExternalBlock>>();
    private readonly IExternalPeers _peers = Substitute.For<IExternalPeers>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly TestClock _clock = new();
    private readonly ChatOptions _options = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CallHandlers()
    {
        _access.UserId.Returns("a");
        _tenant.TenantId.Returns("acme");
    }

    private CallSignalHandler Signals() =>
        new(_chats, _access, new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()), Options.Create(_options), _tenant, _peers, _policies);

    private Conversation Direct() { var c = Conversation.StartDirect("a", "b", _clock.Now); _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(c); return c; }

    [Fact]
    public async Task TurnCredentialsAreTimeLimitedAndMadeFromTheSharedSecret()
    {
        _options.TurnUrls = ["turn:t.example:3478"];
        _options.TurnSecret = "s3cret";
        _options.StunUrls = ["stun:t.example:3478"];
        _options.TurnMinutes = 30;

        var ice = (await new GetIceHandler(_access, Options.Create(_options), _clock).Handle(new GetIceQuery(), Ct)).Value;

        ice.Servers.Count.ShouldBe(2);
        ice.Servers[0].Username.ShouldBeNull();
        var turn = ice.Servers[1];
        turn.Username.ShouldBe($"{_clock.Now.AddMinutes(30).ToUnixTimeSeconds()}:a");
        turn.Credential.ShouldBe(Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes("s3cret"), Encoding.UTF8.GetBytes(turn.Username!))));
    }

    [Fact]
    public async Task WithoutASecretNoTurnServerIsOfferedAndTheSecretIsNeverReturned()
    {
        _options.TurnUrls = ["turn:t.example:3478"];
        var ice = (await new GetIceHandler(_access, Options.Create(_options), _clock).Handle(new GetIceQuery(), Ct)).Value;
        ice.Servers.ShouldBeEmpty();
    }

    [Fact]
    public async Task CallsCanBeSwitchedOff()
    {
        _options.CallsEnabled = false;
        (await new GetIceHandler(_access, Options.Create(_options), _clock).Handle(new GetIceQuery(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        Direct();
        (await Signals().Handle(new CallSignalCommand(1, "abcdefgh12", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ASignalIsRelayedOnlyToTheOtherPersonOfADirectChat()
    {
        var chat = Direct();
        var result = await Signals().Handle(new CallSignalCommand(chat.Id, "abcdefgh12", "ring", "video", null), Ct);

        result.IsSuccess.ShouldBeTrue();
        await _notifier.Received(1).PublishAsync(Arg.Any<string>(), "chat.call", Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        _notifier.ReceivedCalls().Single().GetArguments()[0]!.ToString()!.ShouldContain("b");
    }

    [Theory]
    [InlineData("nope", "abcdefgh12", "audio", null)]     // unknown type
    [InlineData("ring", "short", "audio", null)]           // call id too short
    [InlineData("ring", "bad id!bad id!", "audio", null)] // call id characters
    [InlineData("ring", "abcdefgh12", "fax", null)]       // media
    public async Task BadSignalsAreRefusedAndNothingIsSent(string type, string callId, string media, string? payload)
    {
        var chat = Direct();
        (await Signals().Handle(new CallSignalCommand(chat.Id, callId, type, media, payload), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task APayloadOverTheLimitIsRefused()
    {
        var chat = Direct();
        var big = new string('x', CallSignals.PayloadMax + 1);
        (await Signals().Handle(new CallSignalCommand(chat.Id, "abcdefgh12", "offer", null, big), Ct)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task OnlyDirectChatsCarryCallsAndOnlyForTheirMembers()
    {
        var channel = Conversation.CreateChannel("a", "News", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(channel);
        (await Signals().Handle(new CallSignalCommand(channel.Id, "abcdefgh12", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.Invalid);

        var other = Conversation.StartDirect("x", "y", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(other);
        (await Signals().Handle(new CallSignalCommand(other.Id, "abcdefgh12", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    // ---- T5b: calls with a person of another organisation

    private Conversation External()
    {
        var chat = Conversation.StartExternal("a", "pair", "globex", "z", "Zed", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        return chat;
    }

    private void Policy(bool enabled, bool calls)
    {
        var policy = new ExternalPolicy();
        policy.Set(enabled, ExternalMode.Open, [], calls);
        _policies.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalPolicy>>(), Arg.Any<CancellationToken>()).Returns(policy);
    }

    private void Relay() { _options.TurnUrls = ["turn:t.example:3478"]; _options.TurnSecret = "s3cret"; }

    [Fact]
    public async Task ACallToAnotherOrganisationGoesThroughTheDoorToTheirChat()
    {
        var chat = External(); Policy(true, true); Relay();
        ICommand<Result<bool>>? sent = null;
        _peers.SendAsync(Arg.Any<string>(), Arg.Do<ICommand<Result<bool>>>(c => sent = c), Arg.Any<CancellationToken>()).Returns(Result<bool>.Success(true));

        var result = await Signals().Handle(new CallSignalCommand(chat.Id, "call-0001", "ring", "video", null), Ct);

        result.IsSuccess.ShouldBeTrue();
        var command = sent.ShouldBeOfType<ReceiveExternalCallSignalCommand>();
        (command.PairId, command.FromTenant, command.FromUser, command.Type, command.Media).ShouldBe(("pair", "acme", "a", "ring", "video"));
    }

    [Fact]
    public async Task ACallToAnotherOrganisationNeedsBothPoliciesAndARelay()
    {
        var chat = External(); Relay();
        Policy(true, false);
        (await Signals().Handle(new CallSignalCommand(chat.Id, "call-0001", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        Policy(true, true);
        _options.TurnSecret = "";
        (await Signals().Handle(new CallSignalCommand(chat.Id, "call-0001", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        await _peers.DidNotReceiveWithAnyArgs().SendAsync<bool>(default!, default!, default);
    }

    [Fact]
    public async Task TheOtherOrganisationRefusingTheCallIsReportedAsForbidden()
    {
        var chat = External(); Policy(true, true); Relay();
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<bool>>>(), Arg.Any<CancellationToken>()).Returns(Result<bool>.Forbidden());
        (await Signals().Handle(new CallSignalCommand(chat.Id, "call-0001", "ring", "audio", null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    private ReceiveExternalCallSignalHandler Receiver() =>
        new(_chats, _policies, _blocks, new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()), Options.Create(_options));

    private static ReceiveExternalCallSignalCommand Ring(string fromUser = "z", string fromTenant = "globex") =>
        new("pair", fromTenant, fromUser, "call-0001", "ring", "audio", null);

    [Fact]
    public async Task AnIncomingExternalCallRingsOnlyTheLocalPersonAndIsCheckedLikeAMessage()
    {
        var chat = Conversation.StartExternal("a", "pair", "globex", "z", "Zed", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        Policy(true, true); Relay();

        (await Receiver().Handle(Ring(), Ct)).IsSuccess.ShouldBeTrue();
        _notifier.ReceivedCalls().Count().ShouldBe(1);

        (await Receiver().Handle(Ring(fromUser: "someone-else"), Ct)).Status.ShouldBe(ResultStatus.NotFound); // not the chat's recorded peer
        (await Receiver().Handle(Ring(fromTenant: "initech"), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        Policy(true, false);
        (await Receiver().Handle(Ring(), Ct)).Status.ShouldBe(ResultStatus.Forbidden); // our side has calls off

        Policy(true, true);
        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns(new ExternalBlock("a", "globex", "z", _clock.Now));
        (await Receiver().Handle(Ring(), Ct)).Status.ShouldBe(ResultStatus.Forbidden); // blocked
    }

    [Fact]
    public async Task ExternalCallsGetOnlyTheRelayAndMustHaveOne()
    {
        _options.StunUrls = ["stun:t.example:3478"];
        var handler = new GetIceHandler(_access, Options.Create(_options), _clock);
        (await handler.Handle(new GetIceQuery(External: true), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        Relay();
        var ice = (await handler.Handle(new GetIceQuery(External: true), Ct)).Value;
        ice.RelayOnly.ShouldBeTrue();
        ice.Servers.Count.ShouldBe(1); // no STUN: the relay only
        ice.Servers[0].Username.ShouldNotBeNull();
    }
}
