using System.Security.Cryptography;
using Ardalis.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.Encryption;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>Encryption at rest on a real database: what is stored is sealed, what the use cases see is clear, older rows are sealed by the job.</summary>
public sealed class EncryptionFlow : IDisposable
{
    /// <summary>Stands in for the host's key ring: "wrapping" is base64, and the wrapped text names its scope so another scope fails.</summary>
    private sealed class FakeKeys : ITenantDataKeys
    {
        public string CreateWrapped(string purpose, string tenantId, int version) =>
            $"{purpose}|{tenantId}|{version}|{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}";

        public byte[] Unwrap(string purpose, string tenantId, int version, string wrapped)
        {
            var parts = wrapped.Split('|');
            if (parts.Length != 4 || parts[0] != purpose || parts[1] != tenantId || parts[2] != version.ToString()) throw new CryptographicException("Wrong scope.");
            return Convert.FromBase64String(parts[3]);
        }
    }

    private readonly ChatDatabase _database = new();
    private readonly FakeKeys _keys = new();
    private readonly TimeProvider _clock = TimeProvider.System;
    private readonly string _tenant = "t" + Guid.NewGuid().ToString("N")[..8]; // the cipher keeps state per tenant id, so every test has its own
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static IAccessScopes As(string user)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(user);
        return access;
    }

    private async Task EnableAsync()
    {
        await using var context = _database.ForEncrypted(_tenant, _keys);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("admin"), _clock);
        var handler = new EnableEncryptionHandler(new EfRepository<ChatEncryptionSettings>(context), new EfRepository<ChatDataKey>(context), new EfRepository<Message>(context),
            context.Cipher!, _database.TenantOf(_tenant), As("admin"), audit, _clock, _keys);
        (await handler.Handle(new EnableEncryptionCommand(), Ct)).IsSuccess.ShouldBeTrue();
    }

    private async Task<int> PostAsync(ChatDbContext context, params string[] texts)
    {
        var chat = Conversation.CreateChannel("a", "News", _clock.GetUtcNow());
        var id = (await new EfRepository<Conversation>(context).AddAsync(chat, Ct)).Id;
        var messages = new EfRepository<Message>(context);
        foreach (var text in texts) await messages.AddAsync(chat.Post("a", text, _clock.GetUtcNow()), Ct);
        await new EfRepository<Conversation>(context).UpdateAsync(chat, Ct);
        return id;
    }

    private async Task<List<(string Text, string Search, int Key)>> StoredAsync()
    {
        await using var context = _database.For(_tenant);
        return (await context.Messages.AsNoTracking().OrderBy(m => m.Id).Select(m => new { m.Text, m.SearchText, m.KeyVersion }).ToListAsync(Ct)).Select(m => (m.Text, m.SearchText, m.KeyVersion)).ToList();
    }

    [Fact]
    public async Task WithTheSwitchOffNothingIsSealed()
    {
        await using (var context = _database.ForEncrypted(_tenant, _keys)) await PostAsync(context, "hello");

        (await StoredAsync()).Single().ShouldBe(("hello", "hello", 0));
    }

    [Fact]
    public async Task AMessageIsStoredSealedAndReadBackAsClearText()
    {
        await EnableAsync();
        int id;
        await using (var context = _database.ForEncrypted(_tenant, _keys)) id = await PostAsync(context, "مرحبا بالعالم", "second");

        var stored = await StoredAsync();
        stored.Count.ShouldBe(2);
        stored.ShouldAllBe(m => m.Text.StartsWith("v1.") && m.Search == "" && m.Key == 1);
        stored.ShouldNotContain(m => m.Text.Contains("second") || m.Text.Contains("مرحبا"));

        await using var read = _database.ForEncrypted(_tenant, _keys);
        (await read.Messages.AsNoTracking().OrderBy(m => m.Id).Select(m => m.Id).CountAsync(Ct)).ShouldBe(2);
        var messages = await new EfRepository<Message>(read).ListAsync(new MessagesSpec(id, 0, null, 100), Ct);
        messages.Select(m => m.Text).ShouldBe(["مرحبا بالعالم", "second"]);
        var chat = await new EfRepository<Conversation>(read).GetByIdAsync(id, Ct);
        chat!.LastMessagePreview.ShouldBe("second");
        await using var raw = _database.For(_tenant);
        (await raw.Conversations.AsNoTracking().Select(c => c.LastMessagePreview).SingleAsync(Ct)).ShouldStartWith("v1."); // sealed in the row too
    }

    [Fact]
    public async Task AnEditedMessageStaysClearInMemoryAndSealedInTheRow()
    {
        await EnableAsync();
        await using var context = _database.ForEncrypted(_tenant, _keys);
        var id = await PostAsync(context, "first");
        var repo = new EfRepository<Message>(context);
        var message = (await repo.FirstOrDefaultAsync(new MessageBySeqSpec(id, 1), Ct))!;

        message.Edit("a", "edited text", [], _clock.GetUtcNow(), TimeSpan.FromMinutes(5));
        await repo.UpdateAsync(message, Ct);

        message.Text.ShouldBe("edited text"); // the object in memory is still readable after the save
        var stored = (await StoredAsync()).Single();
        stored.Text.ShouldStartWith("v1.");
        stored.Text.ShouldNotContain("edited");
        await using var read = _database.ForEncrypted(_tenant, _keys);
        (await new EfRepository<Message>(read).ListAsync(new MessagesSpec(id, 0, null, 100), Ct)).Single().Text.ShouldBe("edited text");
    }

    [Fact]
    public async Task AValueCopiedToAnotherTenantCannotBeOpened()
    {
        await EnableAsync();
        await using (var context = _database.ForEncrypted(_tenant, _keys)) await PostAsync(context, "secret");
        var sealedText = (await StoredAsync()).Single().Text;

        // Another tenant (no switch, no keys of its own) handed the sealed value cannot open it: it is shown as unreadable, never as the text.
        var other = "o" + Guid.NewGuid().ToString("N")[..8];
        _database.CipherFor(other, _keys).Open(ChatFields.MessageText, sealedText).ShouldBe(ChatCipher.Unreadable);
        _database.CipherFor(_tenant, _keys).Open(ChatFields.MessageText, sealedText).ShouldBe("secret");
        _database.CipherFor(_tenant, _keys).Open(ChatFields.ReportText, sealedText).ShouldBe(ChatCipher.Unreadable); // sealed as another field
    }

    [Fact]
    public async Task OlderMessagesAreSealedByTheJobAndThenEverythingIsDone()
    {
        int id;
        await using (var context = _database.ForEncrypted(_tenant, _keys))
        {
            id = await PostAsync(context, "old one", "old two", "old three");
            var chat = (await new EfRepository<Conversation>(context).GetByIdAsync(id, Ct))!;
            await new EfRepository<MessageReport>(context).AddAsync(new MessageReport(id, 1, "a", "b", "abuse", "rude", "old one", _clock.GetUtcNow()), Ct);
            _ = chat;
        }
        (await StoredAsync()).ShouldAllBe(m => m.Key == 0 && !m.Text.StartsWith("v1."));

        await EnableAsync();
        await using var job = _database.ForEncrypted(_tenant, _keys);
        _ = job.Cipher!.IsEnabled; // load the keys first: the test database has one connection, which cannot load them in the middle of a read
        var handler = new EncryptExistingHandler(new EfRepository<ChatEncryptionSettings>(job), new EfRepository<Message>(job), new EfRepository<Conversation>(job),
            new EfRepository<MessageReport>(job), job.Cipher!);
        (await handler.Handle(new EncryptExistingCommand(2), Ct)).Value.ShouldBe(2);
        (await handler.Handle(new EncryptExistingCommand(2), Ct)).Value.ShouldBe(1);
        (await handler.Handle(new EncryptExistingCommand(2), Ct)).Value.ShouldBe(0); // the pass over previews and reports, then done

        var stored = await StoredAsync();
        stored.ShouldAllBe(m => m.Key == 1 && m.Text.StartsWith("v1.") && m.Search == "");
        await using var raw = _database.For(_tenant);
        (await raw.Reports.AsNoTracking().Select(r => r.TextCopy).SingleAsync(Ct)).ShouldStartWith("v1.");
        (await raw.Reports.AsNoTracking().Select(r => r.Note).SingleAsync(Ct)).ShouldStartWith("v1.");
        (await raw.EncryptionSettings.AsNoTracking().Select(s => s.BackfillDone).SingleAsync(Ct)).ShouldBeTrue();

        await using var read = _database.ForEncrypted(_tenant, _keys);
        (await new EfRepository<Message>(read).ListAsync(new MessagesSpec(id, 0, null, 100), Ct)).Select(m => m.Text).ShouldBe(["old one", "old two", "old three"]);
        var report = await new EfRepository<MessageReport>(read).ListAsync(new ReportsSpec("open", 10), Ct);
        (report.Single().TextCopy, report.Single().Note).ShouldBe(("old one", "rude"));
    }

    [Fact]
    public async Task SearchFindsSealedMessagesInTheRecentWindowWithArabicFolding()
    {
        await EnableAsync();
        await using var context = _database.ForEncrypted(_tenant, _keys);
        var id = await PostAsync(context, "اجتماع التحرير الأحد", "something else", "meeting notes");
        var chats = new EfRepository<Conversation>(context);
        var chat = (await chats.GetByIdAsync(id, Ct))!;
        chat.Join("b", _clock.GetUtcNow());
        await chats.UpdateAsync(chat, Ct);
        var handler = new SearchMessagesHandler(chats, new EfRepository<Message>(context), As("b"), Options.Create(new ChatOptions()), context.Cipher);

        var hits = await handler.Handle(new SearchMessagesQuery("إجتماع"), Ct); // a different alef, folded the same
        hits.IsSuccess.ShouldBeTrue();
        hits.Value.Select(h => h.Text).ShouldBe(["اجتماع التحرير الأحد"]);
        (await handler.Handle(new SearchMessagesQuery("meeting"), Ct)).Value.Single().Text.ShouldBe("meeting notes");
        (await handler.Handle(new SearchMessagesQuery("absent"), Ct)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task ARotationSealsNewValuesWithTheNewKeyAndTheJobSealsTheOldOnesAgain()
    {
        await EnableAsync();
        int id;
        await using (var context = _database.ForEncrypted(_tenant, _keys)) id = await PostAsync(context, "before rotation");
        await RunJobAsync(); // sealed with key 1, job done

        await using (var context = _database.ForEncrypted(_tenant, _keys))
        {
            var handler = RotateHandler(context);
            var rotated = await handler.Handle(new RotateEncryptionCommand(), Ct);
            rotated.IsSuccess.ShouldBeTrue();
            rotated.Value.ActiveKeyVersion.ShouldBe(2);
            rotated.Value.Remaining.ShouldBe(1);
            (await handler.Handle(new RotateEncryptionCommand(), Ct)).Status.ShouldBe(ResultStatus.Conflict); // the job has not finished
        }
        await using (var context = _database.ForEncrypted(_tenant, _keys))
        {
            _ = context.Cipher!.IsEnabled;
            var messages = new EfRepository<Message>(context);
            var chat = (await new EfRepository<Conversation>(context).FirstOrDefaultAsync(new ConversationByIdSpec(id), Ct))!;
            await messages.AddAsync(chat.Post("a", "after rotation", _clock.GetUtcNow()), Ct);
            await new EfRepository<Conversation>(context).UpdateAsync(chat, Ct);
        }
        (await StoredAsync()).Select(m => m.Key).ShouldBe([1, 2]); // the new one is sealed with key 2 at once

        await RunJobAsync();

        var stored = await StoredAsync();
        stored.ShouldAllBe(m => m.Key == 2 && m.Text.StartsWith("v2."));
        await using var read = _database.ForEncrypted(_tenant, _keys);
        _ = read.Cipher!.IsEnabled;
        (await new EfRepository<Message>(read).ListAsync(new MessagesSpec(id, 0, null, 100), Ct)).Select(m => m.Text).ShouldBe(["before rotation", "after rotation"]);
        await using var raw = _database.For(_tenant);
        (await raw.Conversations.AsNoTracking().Select(c => c.LastMessagePreview).SingleAsync(Ct)).ShouldStartWith("v2.");
        (await raw.DataKeys.AsNoTracking().CountAsync(Ct)).ShouldBe(2); // the old key stays
    }

    [Fact]
    public async Task RotationNeedsEncryptionToBeOn()
    {
        await using var context = _database.ForEncrypted(_tenant, _keys);

        (await RotateHandler(context).Handle(new RotateEncryptionCommand(), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    private RotateEncryptionHandler RotateHandler(ChatDbContext context) =>
        new(new EfRepository<ChatEncryptionSettings>(context), new EfRepository<ChatDataKey>(context), new EfRepository<Message>(context), context.Cipher!,
            _database.TenantOf(_tenant), new AuditWriter(new EfRepository<AuditEntry>(context), As("admin"), _clock), _clock, _keys);

    private async Task RunJobAsync()
    {
        await using var job = _database.ForEncrypted(_tenant, _keys);
        _ = job.Cipher!.IsEnabled; // load the keys first: the test database has one connection, which cannot load them in the middle of a read
        var handler = new EncryptExistingHandler(new EfRepository<ChatEncryptionSettings>(job), new EfRepository<Message>(job), new EfRepository<Conversation>(job),
            new EfRepository<MessageReport>(job), job.Cipher!);
        while ((await handler.Handle(new EncryptExistingCommand(2), Ct)).Value > 0) { }
        await handler.Handle(new EncryptExistingCommand(2), Ct); // the pass over previews and reports
    }

    [Fact]
    public async Task SwitchingOnTwiceIsRefused()
    {
        await EnableAsync();
        await using var context = _database.ForEncrypted(_tenant, _keys);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("admin"), _clock);
        var handler = new EnableEncryptionHandler(new EfRepository<ChatEncryptionSettings>(context), new EfRepository<ChatDataKey>(context), new EfRepository<Message>(context),
            context.Cipher!, _database.TenantOf(_tenant), As("admin"), audit, _clock, _keys);

        (await handler.Handle(new EnableEncryptionCommand(), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task WithoutTheHostKeyServiceEncryptionCannotBeSwitchedOn()
    {
        await using var context = _database.ForEncrypted(_tenant, null);
        var audit = new AuditWriter(new EfRepository<AuditEntry>(context), As("admin"), _clock);
        var handler = new EnableEncryptionHandler(new EfRepository<ChatEncryptionSettings>(context), new EfRepository<ChatDataKey>(context), new EfRepository<Message>(context),
            context.Cipher!, _database.TenantOf(_tenant), As("admin"), audit, _clock, null);

        (await handler.Handle(new EnableEncryptionCommand(), Ct)).Status.ShouldBe(ResultStatus.Invalid);
    }
}
