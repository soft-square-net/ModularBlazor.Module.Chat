using System.Security.Cryptography;
using System.Text;
using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>T5a: ICE servers with time-limited TURN credentials, and the call signal relay.</summary>
public class CallHandlers
{
    private readonly IReadRepository<Conversation> _chats = Substitute.For<IReadRepository<Conversation>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ILiveNotifier _notifier = Substitute.For<ILiveNotifier>();
    private readonly TestClock _clock = new();
    private readonly ChatOptions _options = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CallHandlers() => _access.UserId.Returns("a");

    private CallSignalHandler Signals() =>
        new(_chats, _access, new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()), Options.Create(_options));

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
}
