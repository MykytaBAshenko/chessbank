using ChessBank.NotificationService.Data;
using ChessBank.NotificationService.Models;
using ChessBank.Shared.Auth;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace ChessBank.NotificationService.Services;

[Authorize]
public sealed class NotificationsHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user-{userId}");
        }
        await base.OnConnectedAsync();
    }
}

public interface IEmailSender
{
    Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default);
}

public sealed class MailKitEmailSender : IEmailSender
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<MailKitEmailSender> _logger;

    public MailKitEmailSender(IConfiguration configuration, ILogger<MailKitEmailSender> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        var host = _configuration["Smtp:Host"] ?? "mailpit";
        var port = int.TryParse(_configuration["Smtp:Port"], out var p) ? p : 1025;
        var from = _configuration["Smtp:From"] ?? "noreply@chessbank.local";

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("ChessBank", from));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient();
        await client.ConnectAsync(host, port, SecureSocketOptions.None, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        _logger.LogInformation("Sent critical email to {Email} via {Host}:{Port}", toEmail, host, port);
    }
}

public interface INotificationProcessor
{
    Task<NotificationEntity> ProcessAsync(NotificationDispatchEvent payload, CancellationToken ct = default);
}

public sealed class NotificationProcessor : INotificationProcessor
{
    private readonly NotificationsDbContext _db;
    private readonly IEmailSender _emailSender;
    private readonly IHubContext<NotificationsHub> _hub;
    private readonly ILogger<NotificationProcessor> _logger;

    public NotificationProcessor(
        NotificationsDbContext db,
        IEmailSender emailSender,
        IHubContext<NotificationsHub> hub,
        ILogger<NotificationProcessor> logger)
    {
        _db = db;
        _emailSender = emailSender;
        _hub = hub;
        _logger = logger;
    }

    public async Task<NotificationEntity> ProcessAsync(NotificationDispatchEvent payload, CancellationToken ct = default)
    {
        var entity = new NotificationEntity
        {
            Id = Guid.NewGuid(),
            UserId = payload.UserId,
            RecipientEmail = payload.RecipientEmail,
            Category = payload.Category,
            Title = payload.Title,
            Message = payload.Message,
            IsCritical = payload.IsCritical,
            IsRead = false,
            MetadataJson = payload.MetadataJson,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        if (payload.IsCritical && !string.IsNullOrWhiteSpace(payload.RecipientEmail))
        {
            try
            {
                await _emailSender.SendAsync(payload.RecipientEmail, $"[ChessBank] {payload.Title}", payload.Message, ct);
                entity.EmailSent = true;
            }
            catch (Exception ex)
            {
                entity.EmailSent = false;
                entity.EmailError = ex.Message.Length > 480 ? ex.Message[..480] : ex.Message;
                _logger.LogWarning(ex, "Failed sending critical email to {Email}", payload.RecipientEmail);
            }
        }

        _db.Notifications.Add(entity);
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.Group($"user-{entity.UserId}").SendAsync("NotificationReceived", entity, ct);
        return entity;
    }
}

public sealed class NotificationDispatchConsumer : KafkaConsumerBase<NotificationDispatchEvent>
{
    public const string GroupName = "notification-dispatch-group";

    public NotificationDispatchConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<NotificationDispatchConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger)
    {
    }

    protected override string Topic => KafkaTopics.NotificationDispatch;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<NotificationDispatchEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<NotificationsDbContext>();
        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
        {
            return;
        }

        var processor = services.GetRequiredService<INotificationProcessor>();
        await processor.ProcessAsync(envelope.Payload, ct);

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = envelope.EventId,
            ConsumerGroup = GroupName,
            ProcessedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
