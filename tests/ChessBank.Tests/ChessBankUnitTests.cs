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
        public List<CardBalanceUpdatedEvent> CardEvents { get; } = new();
        public List<TreasuryUpdatedEvent> TreasuryEvents { get; } = new();
        public List<FxRateDto> FxRateEvents { get; } = new();
        public List<MoneyRequestUpdatedEvent> MoneyRequestEvents { get; } = new();

        public Task NotifyBalanceUpdatedAsync(BalanceUpdatedEvent evt, CancellationToken ct = default)
        {
            Events.Add(evt);
            return Task.CompletedTask;
        }

        public Task NotifyCardUpdatedAsync(CardBalanceUpdatedEvent evt, CancellationToken ct = default)
        {
            CardEvents.Add(evt);
            return Task.CompletedTask;
        }

        public Task NotifyTreasuryUpdatedAsync(TreasuryUpdatedEvent evt, CancellationToken ct = default)
        {
            TreasuryEvents.Add(evt);
            return Task.CompletedTask;
        }

        public Task NotifyFxRateUpdatedAsync(FxRateDto fxRate, CancellationToken ct = default)
        {
            FxRateEvents.Add(fxRate);
            return Task.CompletedTask;
        }

        public Task NotifyMoneyRequestUpdatedAsync(MoneyRequestUpdatedEvent evt, CancellationToken ct = default)
        {
            MoneyRequestEvents.Add(evt);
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

        // Chess escrow & win payout (200 USD pot minus 0.50 + 1% = 2.50 USD bank commission -> 197.50 USD net prize)
        var gameId = Guid.NewGuid();
        await processor.EscrowStakeAsync(new EscrowRequest(u1, gameId, "USD", 100m, null), "corr5");
        await processor.EscrowStakeAsync(new EscrowRequest(u2, gameId, "USD", 100m, null), "corr6");
        await processor.SettleChessGameAsync(
            new ChessGameCompletedEvent(gameId, u1, u2, u2, false, "USD", 100m, "Checkmate"),
            "corr7");

        Assert.Equal(200m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);
        Assert.Equal(397.50m, (await bDb.Balances.FirstAsync(b => b.UserId == u2 && b.Currency == "USD")).Amount);
        Assert.Equal(2.50m, (await bDb.BankTreasuries.FirstAsync(t => t.Currency == "USD")).Balance);
        Assert.Contains(notifier.TreasuryEvents, t => t.Currency == "USD" && t.NewCommissionBalance == 2.50m && t.FeeAdded == 2.50m);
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

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public StubHttpClientFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class SequenceHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public SequenceHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request));
    }

    [Fact]
    public async Task AwsAiVerificationAnalyzer_EnqueuesPollsAndMapsVerdict_Works()
    {
        var validPng = new byte[128];
        validPng[0] = 0x89; validPng[1] = 0x50; validPng[2] = 0x4E; validPng[3] = 0x47;
        validPng[4] = 0x0D; validPng[5] = 0x0A; validPng[6] = 0x1A; validPng[7] = 0x0A;

        // 1. Verified flow: enqueue -> Processing -> Verified
        var pollCount = 0;
        var verifiedHandler = new SequenceHttpHandler(req =>
        {
            Assert.Equal("secret-aws-key", req.Headers.GetValues("X-Api-Key").Single());
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/v1/verify")
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.Accepted)
                {
                    Content = new StringContent("""{"jobId":"job-123","status":"Queued"}""", System.Text.Encoding.UTF8, "application/json")
                };
            }
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/v1/jobs/job-123")
            {
                pollCount++;
                var json = pollCount == 1
                    ? """{"jobId":"job-123","status":"Processing","approved":false,"confidenceScore":0.0}"""
                    : """{"jobId":"job-123","status":"Verified","approved":true,"confidenceScore":0.95,"reason":"AWS verified OK"}""";
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        });

        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AwsAiVerify:Endpoint"] = "https://example.execute-api.eu-central-1.amazonaws.com",
            ["AwsAiVerify:ApiKey"] = "secret-aws-key",
            ["AwsAiVerify:PollIntervalMs"] = "20",
            ["AwsAiVerify:TimeoutSeconds"] = "5"
        }).Build();

        var awsAnalyzer = new AwsAiVerificationAnalyzer(
            cfg,
            new StubHttpClientFactory(verifiedHandler),
            NullLogger<AwsAiVerificationAnalyzer>.Instance);

        var ok = await awsAnalyzer.AnalyzeAsync(validPng, validPng, "Alice", "Kasparova", "1995-04-12");
        Assert.True(ok.Approved);
        Assert.Equal("Verified", ok.Status);
        Assert.Equal(0.95, ok.ConfidenceScore, 2);
        Assert.Equal(2, pollCount);

        // 2. Rejected flow
        var rejectedHandler = new SequenceHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Post)
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.Accepted)
                {
                    Content = new StringContent("""{"jobId":"job-rej","status":"Queued"}""", System.Text.Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"jobId":"job-rej","status":"Rejected","approved":false,"confidenceScore":0.23,"reason":"DOB mismatch"}""",
                    System.Text.Encoding.UTF8, "application/json")
            };
        });
        var rejAnalyzer = new AwsAiVerificationAnalyzer(
            cfg,
            new StubHttpClientFactory(rejectedHandler),
            NullLogger<AwsAiVerificationAnalyzer>.Instance);
        var rej = await rejAnalyzer.AnalyzeAsync(validPng, validPng, "Alice", "Kasparova", "1995-04-12");
        Assert.False(rej.Approved);
        Assert.Equal("Rejected", rej.Status);
        Assert.Equal("DOB mismatch", rej.Reason);

        // 3. Blank endpoint delegates to fallback (LocalDocumentAnalyzer via AzureAiVisionAnalyzer when Azure keys are empty)
        var emptyCfg = new ConfigurationBuilder().Build();
        var fallbackAnalyzer = new AwsAiVerificationAnalyzer(
            emptyCfg,
            new StubHttpClientFactory(rejectedHandler),
            NullLogger<AwsAiVerificationAnalyzer>.Instance,
            new AzureAiVisionAnalyzer(emptyCfg, new StubHttpClientFactory(rejectedHandler), NullLogger<AzureAiVisionAnalyzer>.Instance));
        var fallbackOk = await fallbackAnalyzer.AnalyzeAsync(validPng, null, "Alice", "Kasparova", "1995-04-12");
        Assert.True(fallbackOk.Approved);
        Assert.Equal("Verified", fallbackOk.Status);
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

    [Fact]
    public async Task BalanceProcessor_CardsLifecycleFreezeTransferAndDeleteRefund_Works()
    {
        var bOpts = new DbContextOptionsBuilder<BalancesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var tOpts = new DbContextOptionsBuilder<TransactionsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var cOpts = new DbContextOptionsBuilder<CheatcodesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        await using var bDb = new BalancesDbContext(bOpts);
        await using var tDb = new TransactionsDbContext(tOpts);
        await using var cDb = new CheatcodesDbContext(cOpts);

        var u1 = SeedIds.LocalUser1Id;
        bDb.Balances.Add(new BalanceEntity { UserId = u1, Currency = "USD", Amount = 1000m, OwnerEmail = "u1@test.local" });
        bDb.Balances.Add(new BalanceEntity { UserId = u1, Currency = "EUR", Amount = 500m, OwnerEmail = "u1@test.local" });
        await bDb.SaveChangesAsync();

        var notifier = new FakeBalanceNotifier();
        var processor = new BalanceProcessor(bDb, tDb, cDb, notifier, NullLogger<BalanceProcessor>.Instance);

        // Create Visa & Mastercard
        var visa = await processor.CreateCardAsync(u1, "Alice Smith",
            new CreateCardRequest("Visa", "USD", "Travel Visa", null, "emerald"));
        Assert.Equal("Visa", visa.Network);
        Assert.Equal("USD", visa.Currency);
        Assert.StartsWith("4", visa.CardNumber);
        Assert.Equal(16, visa.CardNumber.Length);
        Assert.True(BalanceProcessor.IsValidLuhn(visa.CardNumber));
        Assert.Equal(3, visa.Cvv.Length);
        Assert.True(visa.Cvv.All(char.IsDigit));

        var mc = await processor.CreateCardAsync(u1, "Alice Smith",
            new CreateCardRequest("Mastercard", "EUR", "Euro MC", null, "sapphire"));
        Assert.Equal("Mastercard", mc.Network);
        Assert.Equal("EUR", mc.Currency);
        Assert.StartsWith("5", mc.CardNumber);
        Assert.Contains(mc.CardNumber[1], new[] { '1', '2', '3', '4', '5' });
        Assert.Equal(16, mc.CardNumber.Length);
        Assert.True(BalanceProcessor.IsValidLuhn(mc.CardNumber));
        Assert.Equal(3, mc.Cvv.Length);

        // Top up card from balance (Balance -> Card)
        var topUp = await processor.TransferWithCardAsync(u1, visa.Id,
            new CardTransferRequest("ToCard", 300m, "Load travel budget"), "corr-topup");
        Assert.Equal(700m, topUp.WalletBalance);
        Assert.Equal(300m, topUp.Card.Balance);
        Assert.Equal("CardTopUp", topUp.Transaction.Type);

        // Withdraw from card to balance (Card -> Balance)
        var withdraw = await processor.TransferWithCardAsync(u1, visa.Id,
            new CardTransferRequest("ToBalance", 120m, "Return unused"), "corr-wd");
        Assert.Equal(820m, withdraw.WalletBalance);
        Assert.Equal(180m, withdraw.Card.Balance);
        Assert.Equal("CardWithdraw", withdraw.Transaction.Type);

        // Overdraft guards
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferWithCardAsync(u1, visa.Id, new CardTransferRequest("ToCard", 9999m, null), "corr-od1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferWithCardAsync(u1, visa.Id, new CardTransferRequest("ToBalance", 999m, null), "corr-od2"));

        // Freeze blocks transfers, unfreeze re-enables
        var frozen = await processor.ToggleCardFreezeAsync(u1, visa.Id, true);
        Assert.True(frozen.IsFrozen);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferWithCardAsync(u1, visa.Id, new CardTransferRequest("ToCard", 10m, null), "corr-frz1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferWithCardAsync(u1, visa.Id, new CardTransferRequest("ToBalance", 10m, null), "corr-frz2"));

        var unfrozen = await processor.ToggleCardFreezeAsync(u1, visa.Id, false);
        Assert.False(unfrozen.IsFrozen);

        // Delete card with remaining balance refunds back to wallet
        var deleted = await processor.DeleteCardAsync(u1, visa.Id, "corr-del");
        Assert.Equal(180m, deleted.RefundedAmount);
        Assert.Equal("USD", deleted.Currency);
        Assert.Equal(1000m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);
        Assert.Null(await bDb.Cards.FirstOrDefaultAsync(c => c.Id == visa.Id));

        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "Created");
        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "TopUp" && e.NewCardBalance == 300m);
        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "Withdraw" && e.NewCardBalance == 180m);
        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "Frozen" && e.IsFrozen);
        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "Unfrozen" && !e.IsFrozen);
        Assert.Contains(notifier.CardEvents, e => e.CardId == visa.Id && e.Action == "Deleted" && e.NewCardBalance == 0m);
    }

    [Fact]
    public async Task BalanceProcessor_CardToCardTransfer_WorksAndEnforcesGuards()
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
        await bDb.SaveChangesAsync();

        var notifier = new FakeBalanceNotifier();
        var processor = new BalanceProcessor(bDb, tDb, cDb, notifier, NullLogger<BalanceProcessor>.Instance);

        var u1CardA = await processor.CreateCardAsync(u1, "User One", new CreateCardRequest("Visa", "USD", "Card A", null, "emerald"));
        var u1CardB = await processor.CreateCardAsync(u1, "User One", new CreateCardRequest("Mastercard", "USD", "Card B", null, "obsidian"));
        var u1Eur = await processor.CreateCardAsync(u1, "User One", new CreateCardRequest("Visa", "EUR", "Card EUR", null, "sapphire"));
        var u2Card = await processor.CreateCardAsync(u2, "User Two", new CreateCardRequest("Visa", "USD", "Recipient Card", null, "gold"));

        await processor.TransferWithCardAsync(u1, u1CardA.Id, new CardTransferRequest("ToCard", 200m, null), "corr-load");

        // Own card -> own card
        var resOwn = await processor.TransferCardToCardAsync(
            u1, u1CardA.Id, new CardToCardTransferRequest(u1CardB.CardNumber, 75m, "Split budget"), "corr-c2c-own");
        Assert.Equal(125m, resOwn.SourceCard.Balance);
        Assert.Equal(75m, (await bDb.Cards.FirstAsync(c => c.Id == u1CardB.Id)).Balance);
        Assert.Equal("CardToCard", resOwn.Transaction.Type);
        Assert.Empty(await bDb.OutboxMessages.Where(m => m.Topic == KafkaTopics.NotificationDispatch).ToListAsync());

        // Cross-user card -> card emits notification to recipient
        var formattedTarget = $"{u2Card.CardNumber[..4]} {u2Card.CardNumber[4..8]} {u2Card.CardNumber[8..12]} {u2Card.CardNumber[12..16]}";
        var resPeer = await processor.TransferCardToCardAsync(
            u1, u1CardA.Id, new CardToCardTransferRequest(formattedTarget, 50m, "Chess prize"), "corr-c2c-peer");
        Assert.Equal(75m, resPeer.SourceCard.Balance);
        Assert.Equal(50m, (await bDb.Cards.FirstAsync(c => c.Id == u2Card.Id)).Balance);
        Assert.Single(await bDb.OutboxMessages.Where(m => m.Topic == KafkaTopics.NotificationDispatch).ToListAsync());
        Assert.Contains(notifier.CardEvents, e => e.UserId == u1 && e.CardId == u1CardA.Id && e.Action == "CardToCardSent" && e.NewCardBalance == 75m);
        Assert.Contains(notifier.CardEvents, e => e.UserId == u2 && e.CardId == u2Card.Id && e.Action == "CardToCardReceived" && e.NewCardBalance == 50m);

        // Cross-currency card -> card (USD -> EUR with 0.50 + 1% FX fee to BankTreasury)
        // u1CardA starts at 75.00 USD; sending 20.00 USD costs 20.00 + 0.70 fee = 20.70 USD -> 54.30 USD left
        var resFx = await processor.TransferCardToCardAsync(
            u1, u1CardA.Id, new CardToCardTransferRequest(u1Eur.CardNumber, 20m, "USD to EUR card"), "corr-c2c-fx");
        Assert.Equal("EUR", resFx.TargetCurrency);
        Assert.Equal(0.70m, resFx.FeeAmount);
        Assert.Equal(54.30m, resFx.SourceCard.Balance);
        Assert.True(resFx.ConvertedAmount > 0m);
        Assert.Equal(resFx.ConvertedAmount, (await bDb.Cards.FirstAsync(c => c.Id == u1Eur.Id)).Balance);
        Assert.Equal(0.70m, (await bDb.BankTreasuries.FirstAsync(t => t.Currency == "USD")).Balance);
        Assert.Contains(notifier.TreasuryEvents, t => t.Currency == "USD" && t.NewCommissionBalance == 0.70m);

        // Same-card, insufficient balance, and frozen guards
        await Assert.ThrowsAsync<ArgumentException>(() =>
            processor.TransferCardToCardAsync(u1, u1CardA.Id, new CardToCardTransferRequest(u1CardA.CardNumber, 10m, null), "corr-same"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferCardToCardAsync(u1, u1CardA.Id, new CardToCardTransferRequest(u1CardB.CardNumber, 500m, null), "corr-insuff"));

        await processor.ToggleCardFreezeAsync(u2, u2Card.Id, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferCardToCardAsync(u1, u1CardA.Id, new CardToCardTransferRequest(u2Card.CardNumber, 10m, null), "corr-dst-frz"));

        await processor.ToggleCardFreezeAsync(u1, u1CardA.Id, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.TransferCardToCardAsync(u1, u1CardA.Id, new CardToCardTransferRequest(u1CardB.CardNumber, 10m, null), "corr-src-frz"));
    }

    [Fact]
    public async Task BalanceProcessor_CrossCurrencyExchangePeerTransferAndManualFx_Works()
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
        bDb.Balances.Add(new BalanceEntity { UserId = u1, Currency = "EUR", Amount = 200m, OwnerEmail = "u1@test.local" });
        bDb.Balances.Add(new BalanceEntity { UserId = u2, Currency = "USD", Amount = 0m, OwnerEmail = "u2@test.local" });
        bDb.Balances.Add(new BalanceEntity { UserId = u2, Currency = "EUR", Amount = 0m, OwnerEmail = "u2@test.local" });
        // Set manual FX override: 1 EUR = 1.20 USD
        bDb.FxRateSettings.Add(new FxRateSettingEntity
        {
            Id = 1,
            Mode = "Manual",
            LiveEurToUsd = 1.08m,
            ManualEurToUsd = 1.20m,
            LiveSource = "Test",
            UpdatedBy = "localadmin"
        });
        await bDb.SaveChangesAsync();

        var notifier = new FakeBalanceNotifier();
        var processor = new BalanceProcessor(bDb, tDb, cDb, notifier, NullLogger<BalanceProcessor>.Instance);

        // 1. Own balance exchange: 100 EUR -> USD @ 1.20 = 120.00 USD, fee = 0.50 + 1.00 = 1.50 EUR
        var ex = await processor.ExchangeOwnBalanceAsync(
            u1, new ExchangeBalanceRequest("EUR", "USD", 100m, "Convert EUR to USD"), "corr-fx1");
        Assert.Equal(98.50m, ex.FromWalletBalance);
        Assert.Equal(620.00m, ex.ToWalletBalance);
        Assert.Equal(120.00m, ex.ConvertedAmount);
        Assert.Equal(1.50m, ex.FeeAmount);
        Assert.Equal(1.20m, ex.RateUsed);
        Assert.Equal(1.50m, (await bDb.BankTreasuries.FirstAsync(t => t.Currency == "EUR")).Balance);
        Assert.Contains(notifier.TreasuryEvents, t => t.Currency == "EUR" && t.NewCommissionBalance == 1.50m);

        // 2. Cross-currency peer transfer: u1 sends 120 USD -> u2 EUR (@ 1/1.20 = 0.833333 -> 100.00 EUR), fee = 0.50 + 1.20 = 1.70 USD
        var peerTx = await processor.ProcessTransactionRequestAsync(
            new BalanceTransactionRequestedEvent(Guid.NewGuid(), "Transfer", u1, u2, "USD", 120m, null, "FX gift", "EUR"),
            "corr-fx2");
        Assert.Equal("Completed", peerTx.Status);
        Assert.Equal(498.30m, (await bDb.Balances.FirstAsync(b => b.UserId == u1 && b.Currency == "USD")).Amount);
        Assert.Equal(100.00m, (await bDb.Balances.FirstAsync(b => b.UserId == u2 && b.Currency == "EUR")).Amount);
        Assert.Equal(1.70m, (await bDb.BankTreasuries.FirstAsync(t => t.Currency == "USD")).Balance);
        Assert.Contains(notifier.TreasuryEvents, t => t.Currency == "USD" && t.NewCommissionBalance == 1.70m);

        var summary = await processor.GetTreasurySummaryAsync();
        Assert.Equal(1.70m, summary.UsdCommissionBalance);
        Assert.Equal(1.50m, summary.EurCommissionBalance);
        Assert.Equal(2, summary.RecentFees.Count);
    }

    [Fact]
    public async Task BalanceProcessor_DepositOwnBalance_WorksAndValidatesAmount()
    {
        var bOpts = new DbContextOptionsBuilder<BalancesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var tOpts = new DbContextOptionsBuilder<TransactionsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var cOpts = new DbContextOptionsBuilder<CheatcodesDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        await using var bDb = new BalancesDbContext(bOpts);
        await using var tDb = new TransactionsDbContext(tOpts);
        await using var cDb = new CheatcodesDbContext(cOpts);

        var u1 = SeedIds.LocalUser1Id;
        var notifier = new FakeBalanceNotifier();
        var processor = new BalanceProcessor(bDb, tDb, cDb, notifier, NullLogger<BalanceProcessor>.Instance);

        var usdDep = await processor.DepositOwnBalanceAsync(
            u1, new DepositBalanceRequest("USD", 250m, "Demo top-up"), "corr-dep1");
        Assert.Equal("USD", usdDep.Currency);
        Assert.Equal(250m, usdDep.NewBalance);
        Assert.Equal("Deposit", usdDep.Transaction.Type);
        Assert.Contains(notifier.Events, e => e.UserId == u1 && e.Currency == "USD" && e.NewBalance == 250m && e.TransactionType == "Deposit");

        var eurDep = await processor.DepositOwnBalanceAsync(
            u1, new DepositBalanceRequest("EUR", 75.50m, null), "corr-dep2");
        Assert.Equal("EUR", eurDep.Currency);
        Assert.Equal(75.50m, eurDep.NewBalance);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            processor.DepositOwnBalanceAsync(u1, new DepositBalanceRequest("USD", 0m, null), "corr-dep-zero"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            processor.DepositOwnBalanceAsync(u1, new DepositBalanceRequest("USD", 1_000_001m, null), "corr-dep-max"));
    }
}
