using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>The module's mapping and specifications through the platform's repository, on a real database.</summary>
public sealed class EfRepositoryConversations : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private readonly ChatDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task<int> StartAsync(string a, string b, string tenant = "acme")
    {
        await using var context = _database.For(tenant);
        return (await new EfRepository<Conversation>(context).AddAsync(Conversation.StartDirect(a, b, Now), Ct)).Id;
    }

    private async Task PostAsync(int id, string sender, string text, string tenant = "acme")
    {
        await using var context = _database.For(tenant);
        var chat = (await new EfRepository<Conversation>(context).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct))!;
        await new EfRepository<Message>(context).AddAsync(chat.Post(sender, text, Now), Ct);
    }

    [Fact]
    public async Task StoresAChatWithItsMembersForItsTenantOnly()
    {
        var id = await StartAsync("a", "b");

        await using (var acme = _database.For("acme"))
        {
            var chat = await new EfRepository<Conversation>(acme).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct);
            chat.ShouldNotBeNull();
            chat.TenantId.ShouldBe("acme");
            chat.Members.Select(m => m.UserId).ShouldBe(["a", "b"], ignoreOrder: true);
        }
        await using var globex = _database.For("globex");
        (await new EfRepository<Conversation>(globex).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task OnlyOneDirectChatExistsPerPair()
    {
        await StartAsync("a", "b");
        await Should.ThrowAsync<DbUpdateException>(() => StartAsync("b", "a"));
    }

    [Fact]
    public async Task FindsTheDirectChatByItsKeyInEitherOrder()
    {
        var id = await StartAsync("a", "b");
        await using var context = _database.For("acme");
        var found = await new EfRepository<Conversation>(context).FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.DirectKey("b", "a")), Ct);
        found!.Id.ShouldBe(id);
    }

    [Fact]
    public async Task ListsOnlyMyChatsWithUnread()
    {
        var quiet = await StartAsync("a", "b");
        var busy = await StartAsync("a", "c");
        await StartAsync("x", "y");
        await PostAsync(busy, "c", "hi");
        await PostAsync(busy, "c", "again");

        await using var context = _database.For("acme");
        var mine = await new EfRepository<Conversation>(context).ListAsync(new ConversationsOfSpec("a"), Ct);

        mine.Select(c => c.Id).ShouldBe([busy, quiet], ignoreOrder: true); // x-y is not mine
        mine.Single(c => c.Id == busy).UnreadFor("a").ShouldBe(2);
        mine.Single(c => c.Id == quiet).UnreadFor("a").ShouldBe(0);
    }

    [Fact]
    public async Task PagesMessagesInBothDirections()
    {
        var id = await StartAsync("a", "b");
        for (var i = 1; i <= 5; i++) await PostAsync(id, i % 2 == 0 ? "b" : "a", $"m{i} مرحبا");

        await using var context = _database.For("acme");
        var messages = new EfRepository<Message>(context);

        // The newest three come newest first (the handler turns them around); one more shows there is more.
        (await messages.ListAsync(new MessagesSpec(id, null, null, 3), Ct)).Select(m => m.Seq).ShouldBe([5L, 4, 3, 2]);
        (await messages.ListAsync(new MessagesSpec(id, null, 3, 5), Ct)).Select(m => m.Seq).ShouldBe([2L, 1]);
        // What a client missed since message 3, oldest first.
        (await messages.ListAsync(new MessagesSpec(id, 3, null, 10), Ct)).Select(m => m.Seq).ShouldBe([4L, 5]);
        (await messages.ListAsync(new MessagesSpec(id, null, null, 1), Ct)).First().Text.ShouldBe("m5 مرحبا");
    }

    [Fact]
    public async Task TwoSendersCannotTakeTheSameNumber()
    {
        var id = await StartAsync("a", "b");
        await using var one = _database.For("acme");
        await using var two = _database.For("acme");
        var chatOne = (await new EfRepository<Conversation>(one).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct))!;
        var chatTwo = (await new EfRepository<Conversation>(two).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct))!;

        await new EfRepository<Message>(one).AddAsync(chatOne.Post("a", "first", Now), Ct);
        await Should.ThrowAsync<DbUpdateConcurrencyException>(async () =>
            await new EfRepository<Message>(two).AddAsync(chatTwo.Post("b", "second", Now), Ct));
    }

    [Fact]
    public async Task SearchFindsArabicInMyConversationsOnly()
    {
        var mine = await StartAsync("a", "b");
        var other = await StartAsync("x", "y");
        await PostAsync(mine, "a", "اجتماع المدرسة غدا");
        await PostAsync(mine, "b", "unrelated");
        await PostAsync(other, "x", "اجتماع المدرسة سري");

        await using var context = _database.For("acme");
        var messages = new EfRepository<Message>(context);
        var hits = await messages.ListAsync(new SearchMessagesSpec(new[] { mine }, ArabicText.Normalize("المدرَسه"), 10), Ct);

        hits.Select(m => m.ConversationId).ShouldBe([mine]);
    }

    [Fact]
    public async Task ListsOnlyOpenChannelsAndAJoinedChannelShowsUpInMyChats()
    {
        await using (var context = _database.For("acme"))
        {
            var repo = new EfRepository<Conversation>(context);
            await repo.AddAsync(Conversation.CreateChannel("a", "News desk", Now), Ct);
            await repo.AddAsync(Conversation.CreateGroup("a", "Private", ["b"], Now), Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var channels = await new EfRepository<Conversation>(context).ListAsync(new ChannelsSpec("news"), Ct);
            channels.Select(c => c.Title).ShouldBe(["News desk"]);

            var channel = (await new EfRepository<Conversation>(context).FirstOrDefaultAsync(new ConversationByIdSpec(channels[0].Id), Ct))!;
            channel.Join("c", Now);
            await new EfRepository<Conversation>(context).UpdateAsync(channel, Ct);
        }
        await using var check = _database.For("acme");
        (await new EfRepository<Conversation>(check).ListAsync(new ConversationsOfSpec("c"), Ct)).Select(c => c.Title).ShouldBe(["News desk"]);
    }

    [Fact]
    public async Task EditAndDeleteArePersisted()
    {
        var id = await StartAsync("a", "b");
        await PostAsync(id, "a", "typo");

        await using (var context = _database.For("acme"))
        {
            var message = (await new EfRepository<Message>(context).FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!;
            message.Edit("a", "fixed", [], Now, TimeSpan.FromMinutes(15));
            await new EfRepository<Message>(context).UpdateAsync(message, Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var message = (await new EfRepository<Message>(context).FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!;
            message.Text.ShouldBe("fixed");
            message.EditedAt.ShouldNotBeNull();
            message.Delete("a", false, Now);
            await new EfRepository<Message>(context).UpdateAsync(message, Ct);
        }
        await using var check = _database.For("acme");
        (await new EfRepository<Message>(check).FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task AttachmentsAreStoredAndRetentionPurgesOldMessages()
    {
        var id = await StartAsync("a", "b");
        await using (var context = _database.For("acme"))
        {
            var chat = (await new EfRepository<Conversation>(context).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct))!;
            var old = chat.Post("a", "old news", Now.AddDays(-40), null, [new MessageAttachment("f1", "plan.pdf", 10, "application/pdf")]);
            await new EfRepository<Message>(context).AddAsync(old, Ct);
            var fresh = chat.Post("a", "fresh", Now, null, null);
            await new EfRepository<Message>(context).AddAsync(fresh, Ct);
        }
        await using (var context = _database.For("acme"))
        {
            var first = (await new EfRepository<Message>(context).FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!;
            first.Attachments.Single().Name.ShouldBe("plan.pdf");

            // SQLite cannot compare DateTimeOffset in a query, so the spec's date test is not run here (the other engines can):
            // the tombstoning and the stored files are.
            var due = (await new EfRepository<Message>(context).ListAsync(Ct)).Where(m => m.CreatedAt < Now.AddDays(-30)).ToList();
            due.Select(m => m.Seq).ShouldBe([1L]);
            foreach (var m in due) m.Purge(Now);
            await new EfRepository<Message>(context).UpdateRangeAsync(due, Ct);
        }
        await using var check = _database.For("acme");
        var purged = (await new EfRepository<Message>(check).FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!;
        purged.IsDeleted.ShouldBeTrue();
        purged.Attachments.ShouldBeEmpty();
        (await new EfRepository<Message>(check).ListAsync(Ct)).Count(m => !m.IsDeleted).ShouldBe(1);
    }
}
