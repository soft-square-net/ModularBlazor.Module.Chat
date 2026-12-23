using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>T7: group calls on a media server: join tokens, the ring, the webhook check and the call record.</summary>
public class GroupCallHandlers
{
    private readonly IReadRepository<Conversation> _chats = Substitute.For<IReadRepository<Conversation>>();
    private readonly IReadRepository<CallRecord> _readCalls = Substitute.For<IReadRepository<CallRecord>>();
    private readonly IRepository<CallRecord> _calls = Substitute.For<IRepository<CallRecord>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly ILiveNotifier _notifier = Substitute.For<ILiveNotifier>();
    private readonly IUserNames _userNames = Substitute.For<IUserNames>();
    private readonly TestClock _clock = new();
    private readonly ChatOptions _options = new() { SfuUrl = "wss://sfu.example", SfuApiKey = "key1", SfuApiSecret = "placeholder-secret" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public GroupCallHandlers()
    {
        _access.UserId.Returns("a");
        _tenant.TenantId.Returns("acme");
        _userNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(ci => ci.Arg<IReadOnlyCollection<string>>().Select(i => new UserDisplayName(i, "Name " + i)).ToList());
    }

    private JoinRoomHandler Join() =>
        new(_chats, _readCalls, _access, _tenant, new ChatNames(_userNames),
            new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()), Options.Create(_options), _clock);

    private Conversation Group(int members = 2)
    {
        var c = Conversation.CreateGroup("a", "Desk", Enumerable.Range(1, members - 1).Select(i => "u" + i), _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(c);
        return c;
    }

    private static JsonElement Payload(string jwt, int part) => JsonDocument.Parse(LiveKit.Base64Url.Decode(jwt.Split('.')[part])).RootElement;

    [Fact]
    public async Task AMemberGetsATokenForThatRoomOnly()
    {
        var chat = Group();
        var room = (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Value;

        room.Url.ShouldBe("wss://sfu.example");
        room.Room.ShouldBe($"chat-acme-{chat.Id}");
        var claims = Payload(room.Token, 1);
        claims.GetProperty("iss").GetString().ShouldBe("key1");
        claims.GetProperty("sub").GetString().ShouldBe("a");
        claims.GetProperty("name").GetString().ShouldBe("Name a");
        var video = claims.GetProperty("video");
        video.GetProperty("room").GetString().ShouldBe(room.Room);
        video.GetProperty("roomJoin").GetBoolean().ShouldBeTrue();
        video.GetProperty("roomAdmin").GetBoolean().ShouldBeTrue(); // "a" created the group, so owns it
        claims.GetProperty("exp").GetInt64().ShouldBe(_clock.Now.AddMinutes(10).ToUnixTimeSeconds());
    }

    [Fact]
    public async Task TheTokenIsSignedWithTheApiSecret()
    {
        var chat = Group();
        var token = (await Join().Handle(new JoinRoomCommand(chat.Id, null, false), Ct)).Value.Token;
        var parts = token.Split('.');
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes("placeholder-secret"), Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
        parts[2].ShouldBe(LiveKit.Base64Url.Encode(expected));
    }

    [Fact]
    public async Task OnlyMembersOfGroupsAndChannelsCanJoin()
    {
        var chat = Group();
        _access.UserId.Returns("stranger");
        (await Join().Handle(new JoinRoomCommand(chat.Id, null, false), Ct)).Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);

        _access.UserId.Returns("a");
        var direct = Conversation.StartDirect("a", "b", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(direct);
        (await Join().Handle(new JoinRoomCommand(direct.Id, null, false), Ct)).Status.ShouldBe(Ardalis.Result.ResultStatus.Invalid);
    }

    [Fact]
    public async Task WithoutAMediaServerOrWithCallsOffNobodyJoins()
    {
        var chat = Group();
        _options.SfuApiSecret = null;
        (await Join().Handle(new JoinRoomCommand(chat.Id, null, false), Ct)).Status.ShouldBe(Ardalis.Result.ResultStatus.Forbidden);

        _options.SfuApiSecret = "x";
        _options.CallsEnabled = false;
        (await Join().Handle(new JoinRoomCommand(chat.Id, null, false), Ct)).Status.ShouldBe(Ardalis.Result.ResultStatus.Forbidden);
    }

    [Fact]
    public async Task StartingACallRingsTheOthersButOnlyWhenNoCallIsRunning()
    {
        var chat = Group(3);
        await Join().Handle(new JoinRoomCommand(chat.Id, "audio", true), Ct);
        _notifier.ReceivedCalls().Count().ShouldBe(2); // the two other members, not the starter

        _notifier.ClearReceivedCalls();
        _readCalls.FirstOrDefaultAsync(Arg.Any<ISpecification<CallRecord>>(), Arg.Any<CancellationToken>()).Returns(new CallRecord(chat.Id, _clock.Now));
        await Join().Handle(new JoinRoomCommand(chat.Id, "audio", true), Ct);
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task JoiningWithoutRingingNotifiesNobody()
    {
        var chat = Group(3);
        await Join().Handle(new JoinRoomCommand(chat.Id, "audio", false), Ct);
        _notifier.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public void RoomNamesRoundTripEvenWhenTheTenantHasDashes()
    {
        LiveKit.ParseRoom(LiveKit.RoomName("acme-eu-1", 42)).ShouldBe(("acme-eu-1", 42));
        LiveKit.ParseRoom("other-room").ShouldBeNull();
        LiveKit.ParseRoom("chat-acme-x").ShouldBeNull();
    }

    [Fact]
    public void AWebhookNeedsAValidSignatureOverItsBody()
    {
        const string body = "{\"event\":\"room_started\"}";
        string Sign(string secret, string payloadBody, string key = "key1")
        {
            var header = LiveKit.Base64Url.Encode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
            var claims = LiveKit.Base64Url.Encode(JsonSerializer.SerializeToUtf8Bytes(new { iss = key, sha256 = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(payloadBody))) }));
            return $"{header}.{claims}.{LiveKit.Base64Url.Encode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes(header + "." + claims)))}";
        }

        LiveKit.VerifyWebhook(_options, Sign("placeholder-secret", body), body).ShouldBeTrue();
        LiveKit.VerifyWebhook(_options, Sign("placeholder-secret", body), body + " ").ShouldBeFalse();   // body changed
        LiveKit.VerifyWebhook(_options, Sign("wrong", body), body).ShouldBeFalse();                      // wrong secret
        LiveKit.VerifyWebhook(_options, Sign("placeholder-secret", body, "other"), body).ShouldBeFalse(); // wrong key
        LiveKit.VerifyWebhook(_options, null, body).ShouldBeFalse();
        LiveKit.VerifyWebhook(_options, "a.b", body).ShouldBeFalse();
    }

    [Fact]
    public async Task TheWebhookEventsBuildTheCallRecord()
    {
        var chat = Group();
        var handler = new RecordCallEventHandler(_calls, _chats);
        CallRecord? added = null;
        await _calls.AddAsync(Arg.Do<CallRecord>(r => added = r), Arg.Any<CancellationToken>());

        await handler.Handle(new RecordCallEventCommand("room_started", chat.Id, null, 0, _clock.Now), Ct);
        added.ShouldNotBeNull();
        _calls.FirstOrDefaultAsync(Arg.Any<ISpecification<CallRecord>>(), Arg.Any<CancellationToken>()).Returns(added);

        await handler.Handle(new RecordCallEventCommand("participant_joined", chat.Id, "u1", 1, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("participant_joined", chat.Id, "a", 2, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("room_finished", chat.Id, null, 0, _clock.Now.AddMinutes(5)), Ct);

        added.StartedBy.ShouldBe("u1");
        added.Peak.ShouldBe(2);
        added.EndedAt.ShouldBe(_clock.Now.AddMinutes(5));
    }

    [Fact]
    public async Task ThePeakIsCountedFromJoinsAndLeavesWhenTheServerReportsNoCount()
    {
        // The media server's webhook leaves its own participant count out (0), as seen live: the module counts people itself.
        var chat = Group();
        var handler = new RecordCallEventHandler(_calls, _chats);
        var record = new CallRecord(chat.Id, _clock.Now);
        _calls.FirstOrDefaultAsync(Arg.Any<ISpecification<CallRecord>>(), Arg.Any<CancellationToken>()).Returns(record);

        await handler.Handle(new RecordCallEventCommand("participant_joined", chat.Id, "u1", 0, _clock.Now), Ct);
        record.Peak.ShouldBe(1);
        await handler.Handle(new RecordCallEventCommand("participant_joined", chat.Id, "u2", 0, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("participant_left", chat.Id, "u1", 0, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("participant_joined", chat.Id, "u3", 0, _clock.Now), Ct);

        record.Peak.ShouldBe(2);
        record.Present.ShouldBe(2);
        await handler.Handle(new RecordCallEventCommand("participant_left", chat.Id, "u2", 0, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("participant_left", chat.Id, "u3", 0, _clock.Now), Ct);
        await handler.Handle(new RecordCallEventCommand("participant_left", chat.Id, "u3", 0, _clock.Now), Ct); // a repeat never goes below zero
        record.Present.ShouldBe(0);
    }

    [Fact]
    public async Task EventsOfADirectChatOrAnUnknownChatAreIgnored()
    {
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns((Conversation?)null);
        var result = await new RecordCallEventHandler(_calls, _chats).Handle(new RecordCallEventCommand("room_started", 9, null, 0, _clock.Now), Ct);
        result.Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
        await _calls.DidNotReceive().AddAsync(Arg.Any<CallRecord>(), Arg.Any<CancellationToken>());
    }
}
