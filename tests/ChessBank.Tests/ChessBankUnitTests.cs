using System.Security.Claims;
using ChessBank.BalanceService.Data;
using ChessBank.BalanceService.Models;
using ChessBank.BalanceService.Services;
using ChessBank.ChatService.Controllers;
using ChessBank.ChatService.Models;
using ChessBank.ChessRoomService.Engine;
using ChessBank.ChessRoomService.Models;
using ChessBank.ChessRoomService.Services;
using ChessBank.FriendshipService.Controllers;
using ChessBank.FriendshipService.Models;
using ChessBank.NotificationService.Data;
using ChessBank.NotificationService.Services;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.UserManagementService.Controllers;
using ChessBank.UserManagementService.Data;
using ChessBank.UserManagementService.Models;
using ChessBank.VerificationService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ChessBank.Tests;

public sealed class ChessBankUnitTests
{
    private static IConfiguration BuildTestConfig() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Issuer"] = "https://chessbank.local",
            ["Auth:Audience"] = "chessbank-api",
            ["Auth:SigningKey"] = ChessBankAuthExtensions.DefaultSigningKey
        }).Build();

    private static ClaimsPrincipal CreateUserPrincipal(Guid id, string username, string role = ChessBankRoles.User)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Email, $"{username}@chessbank.local"),
            new Claim(ClaimTypes.Role, role)
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private sealed class FakeBalanceNotifier : IBalanceNotifier
    {
        public List<BalanceUpdatedEvent> Events { get; } = new();
        public Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default)
        {
            Events.Add(evt);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
        {
            Sent.Add((toEmail, subject, body));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeKafkaProducer : IKafkaProducer
    {
        public List<(string Topic, string Key, string Json)> Messages { get; } = new();
        public Task PublishAsync<T>(string topic, string key, KafkaEventEnvelope<T> envelope, CancellationToken ct = default)
        {
            Messages.Add((topic, key, System.Text.Json.JsonSerializer.Serialize(envelope)));
            return Task.CompletedTask;
        }
        public Task PublishRawAsync(string topic, string key, string jsonPayload, string? correlationId = null, CancellationToken ct = default)
        {
            Messages.Add((topic, key, jsonPayload));
            return Task.CompletedTask;
        }
    }

    private sealed class NoopHubContext<THub> : IHubContext<THub> where THub : Hub
    {
        private sealed class NoopClientProxy : IClientProxy
        {
            public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
        private sealed class NoopClients : IHubClients
        {
            private static readonly IClientProxy Proxy = new NoopClientProxy();
            public IClientProxy All => Proxy;
            public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Client(string connectionId) => Proxy;
            public IClientProxy Clients(IReadOnlyList<string> connectionIds) => Proxy;
            public IClientProxy Group(string groupName) => Proxy;
            public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Proxy;
            public IClientProxy Groups(IReadOnlyList<string> groupNames) => Proxy;
            public IClientProxy User(string userId) => Proxy;
            public IClientProxy Users(IReadOnlyList<string> userIds) => Proxy;
        }
        public IHubClients Clients { get; } = new NoopClients();
        public IGroupManager Groups => throw new NotImplementedException();
    }

    [Fact]
    public async Task UserAuth_RegisterLoginAndVerificationUpdate_Works()
    {
        var opts = new DbContextOptionsBuilder<UsersDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new UsersDbContext(opts);
        var hasher = new PasswordHasher<UserEntity>();
        var jwt = new JwtTokenService(BuildTestConfig());
        var authCtrl = new AuthController(db, hasher, jwt)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var regResult = await authCtrl.Register(new RegisterRequest(
            "alice", "alice@chessbank.local", "secret123", "Alice", "Smith", "+1555", "1995-01-01", "1 Main St"), CancellationToken.None);
        var created = Assert.IsType<CreatedAtActionResult>(regResult.Result);
        var authResp = Assert.IsType<AuthResponse>(created.Value);
        Assert.False(authResp.User.IsVerified);
        Assert.NotEmpty(authResp.Token);

        // Duplicate rejection
        var dupResult = await authCtrl.Register(new RegisterRequest(
            "alice", "alice2@chessbank.local", "secret123", "Alice", "Smith", "+1555", "1995-01-01", "1 Main St"), CancellationToken.None);
        Assert.IsType<ConflictObjectResult>(dupResult.Result);

        // Login with email
        var loginResult = await authCtrl.Login(new LoginRequest("alice@chessbank.local", "secret123"), CancellationToken.None);
        Assert.IsType<OkObjectResult>(loginResult.Result);

        // Admin verification update
        var usersCtrl = new UsersController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CreateUserPrincipal(SeedIds.LocalAdminId, "localadmin", ChessBankRoles.Admin) }
            }
        };
        var verifyResult = await usersCtrl.UpdateVerification(authResp.User.Id, new UpdateVerificationRequest(true, "Verified", "OK"), CancellationToken.None);
        var okVerify = Assert.IsType<OkObjectResult>(verifyResult.Result);
        var updatedDto = Assert.IsType<UserDto>(okVerify.Value);
        Assert.True(updatedDto.IsVerified);
        Assert.Equal("Verified", updatedDto.VerificationStatus);
    }

    [Fact]
    public async Task BalanceProcessor_TransferOverdraftCheatcodeAndChessSettlement_Works()
    {
        var bOpts = new DbContextOptionsBuilder<BalancesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var tOpts = new DbContextOptionsBuilder<TransactionsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var cOpts = new DbContextOptionsBuilder<CheatcodesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        await using var bDb = new BalancesDbContext(bOpts);
        await using var tDb = new TransactionsDbContext(tOpts);
        await using var cDb = new CheatcodesDbContext(cOpts);

        var u1 = SeedIds.LocalUser1Id;
        var u2 = SeedIds.LocalUser2Id;
        bDb.Balances.Add(new BalanceEntity { UserId = u1, Currency = "USD", Amount = 500m, OwnerEmail = "u1@test.local" });
        bDb.Balances.Add(new BalanceEntity { UserId = u2, Currency = "USD", Amount = 100m, OwnerEmail = "u2@test.local" });
        bDb.Balances.Add(new BalanceEntity { UserId = u1, Currency = "EUR", Amount = 0m, OwnerEmail = "u1@test.local" });
        cDb.Cheatcodes.Add(new CheatcodeEntity { Code = "10000EURO", Currency = "EUR", Amount = 10000m, IsActive = true });
        await bDb.SaveChangesAsync();
        await cDb.SaveChangesAsync();

        var notifier = new FakeBalanceNotifier();
        var processor = new BalanceProcessor(bDb, tDb, cDb, notifier, NullLogger<BalanceProcessor>.Instance);

        // Valid transfer
        var tx1 = await processor.ProcessTransactionRequestAsync(
            new BalanceTransactionRequestedEvent(Guid.NewGuid(), "Transfer", u1, u2, "USD", 200m, null, "Test transfer"),
            "corr1");
        Assert.Equal("Completed", tx1.Status);
        Assert.Equal(300m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);
        Assert.Equal(300m, (await bDb.Balances.FirstAsync(b => b.UserId == u2 && b.Currency == "USD")).Amount);

        // Overdraft rejected, balance stays >= 0
        var tx2 = await processor.ProcessTransactionRequestAsync(
            new BalanceTransactionRequestedEvent(Guid.NewGuid(), "Transfer", u1, u2, "USD", 1000m, null, "Overdraft"),
            "corr2");
        Assert.Equal("Rejected", tx2.Status);
        Assert.Equal(300m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);

        // Cheatcode redemption + double-redemption guard
        var tx3 = await processor.ProcessTransactionRequestAsync(
            new BalanceTransactionRequestedEvent(Guid.NewGuid(), "Cheatcode", u1, u1, "EUR", 10000m, "10000EURO", "Redeem"),
            "corr3");
        Assert.Equal("Completed", tx3.Status);
        Assert.Equal(10000m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "EUR")).Amount);

        var tx4 = await processor.ProcessTransactionRequestAsync(
            new BalanceTransactionRequestedEvent(Guid.NewGuid(), "Cheatcode", u1, u1, "EUR", 10000m, "10000EURO", "Redeem again"),
            "corr4");
        Assert.Equal("Rejected", tx4.Status);

        // Chess escrow & win payout
        var gameId = Guid.NewGuid();
        await processor.EscrowStakeAsync(new EscrowRequest(u1, gameId, "USD", 100m, null), "corr5");
        await processor.EscrowStakeAsync(new EscrowRequest(u2, gameId, "USD", 100m, null), "corr6");
        await processor.SettleChessGameAsync(
            new ChessGameCompletedEvent(gameId, u1, u2, u2, false, "USD", 100m, "Checkmate"),
            "corr7");

        Assert.Equal(200m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);
        Assert.Equal(400m, (await bDb.Balances.FirstAsync(b => b.UserId == u2 && b.Currency == "USD")).Amount);
    }

    [Fact]
    public async Task NotificationProcessor_SendsCriticalEmailAndMarksRead()
    {
        var opts = new DbContextOptionsBuilder<NotificationsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new NotificationsDbContext(opts);
        var emailer = new FakeEmailSender();
        var processor = new NotificationProcessor(db, emailer, new NoopHubContext<NotificationsHub>(), NullLogger<NotificationProcessor>.Instance);

        var n = await processor.ProcessAsync(new NotificationDispatchEvent(
            SeedIds.LocalUser1Id, "localuser1@chessbank.local", "Balance", "Transfer", "Sent 50 USD", IsCritical: true));

        Assert.True(n.EmailSent);
        Assert.Single(emailer.Sent);
        Assert.False(n.IsRead);

        n.IsRead = true;
        await db.SaveChangesAsync();
        Assert.True((await db.Notifications.FirstAsync()).IsRead);
    }

    [Fact]
    public async Task LocalDocumentAnalyzer_ValidatesPngAndRejectsGarbage()
    {
        var analyzer = new LocalDocumentAnalyzer();
        var validPng = new byte[128];
        validPng[0] = 0x89; validPng[1] = 0x50; validPng[2] = 0x4E; validPng[3] = 0x47;
        validPng[4] = 0x0D; validPng[5] = 0x0A; validPng[6] = 0x1A; validPng[7] = 0x0A;

        var ok = await analyzer.AnalyzeAsync(validPng, null, "Alice", "Kasparova", "1995-04-12");
        Assert.True(ok.Approved);
        Assert.Equal("Verified", ok.Status);

        var garbage = new byte[] { 1, 2, 3, 4, 5 };
        var fail = await analyzer.AnalyzeAsync(garbage, null, "Alice", "Kasparova", "1995-04-12");
        Assert.False(fail.Approved);
        Assert.Equal("Rejected", fail.Status);
    }

    [Fact]
    public void ChessEngine_FoolsMateAndIllegalMoves_WorkCorrectly()
    {
        var fen = ChessEngine.InitialFen;
        fen = ChessEngine.ApplyMove(fen, "f2", "f3").NewFen;
        fen = ChessEngine.ApplyMove(fen, "e7", "e5").NewFen;
        fen = ChessEngine.ApplyMove(fen, "g2", "g4").NewFen;
        var mate = ChessEngine.ApplyMove(fen, "d8", "h4");

        Assert.True(mate.IsCheck);
        Assert.True(mate.IsCheckmate);
        Assert.Equal("Checkmate", mate.GameOverReason);

        Assert.Throws<InvalidOperationException>(() =>
            ChessEngine.ApplyMove(ChessEngine.InitialFen, "e2", "e5"));
    }

    [Fact]
    public async Task SocialAndChessLifecycle_FriendAcceptChatAndPauseResign_Works()
    {
        var fOpts = new DbContextOptionsBuilder<FriendshipDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var fDb = new FriendshipDbContext(fOpts);
        var kafka = new FakeKafkaProducer();
        var tracker = new PresenceTracker();

        var u1 = SeedIds.LocalUser1Id;
        var u2 = SeedIds.LocalUser2Id;

        var fCtrl1 = new FriendsController(fDb, tracker, kafka)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CreateUserPrincipal(u1, "localuser1") } }
        };
        var reqRes = await fCtrl1.SendRequest(new SendFriendRequestDto(u2), CancellationToken.None);
        var createdFriend = Assert.IsType<CreatedAtActionResult>(reqRes.Result);
        var friendship = Assert.IsType<FriendshipEntity>(createdFriend.Value);

        var fCtrl2 = new FriendsController(fDb, tracker, kafka)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CreateUserPrincipal(u2, "localuser2") } }
        };
        await fCtrl2.Accept(friendship.Id, CancellationToken.None);
        Assert.Equal("Accepted", (await fDb.Friendships.FirstAsync()).Status);

        // Chat
        var cOpts = new DbContextOptionsBuilder<ChatDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var cDb = new ChatDbContext(cOpts);
        var chatCtrl = new ChatController(cDb, new NoopHubContext<ChatHub>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CreateUserPrincipal(u1, "localuser1") } }
        };
        var roomRes = await chatCtrl.GetOrCreateDirectRoom(new CreateDirectRoomRequest(u2, "localuser2"), CancellationToken.None);
        var roomCreated = Assert.IsType<CreatedAtActionResult>(roomRes.Result);
        var room = Assert.IsType<ChatRoomDto>(roomCreated.Value);
        await chatCtrl.PostMessage(room.Id, new SendChatMessageRequest("Hello!"), CancellationToken.None);
        Assert.Single(await cDb.Messages.ToListAsync());

        // Chess lifecycle pause + resign
        var gOpts = new DbContextOptionsBuilder<ChessDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var gDb = new ChessDbContext(gOpts);
        var lifecycle = new ChessGameLifecycleService(gDb, new NoopHubContext<ChessHub>());
        var game = new ChessGameEntity
        {
            WhiteUserId = u1,
            WhiteUsername = "localuser1",
            BlackUserId = u2,
            BlackUsername = "localuser2",
            Status = "Active",
            LastMoveAtUtc = DateTimeOffset.UtcNow
        };
        gDb.Games.Add(game);
        await gDb.SaveChangesAsync();

        await lifecycle.CompleteGameAsync(game, u2, false, "Resignation", "corr-resign");
        Assert.Equal("Completed", game.Status);
        Assert.Equal(u2, game.WinnerUserId);
        Assert.NotEmpty(await gDb.OutboxMessages.ToListAsync());
    }
}
