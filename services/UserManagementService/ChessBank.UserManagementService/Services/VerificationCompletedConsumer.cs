using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using ChessBank.UserManagementService.Data;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.UserManagementService.Services;

public sealed class VerificationCompletedConsumer : KafkaConsumerBase<VerificationCompletedEvent>
{
    public const string GroupName = "user-management-verification-group";

    public VerificationCompletedConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<VerificationCompletedConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger)
    {
    }

    protected override string Topic => KafkaTopics.VerificationCompleted;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<VerificationCompletedEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<UsersDbContext>();

        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
        {
            return;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == envelope.Payload.UserId, ct);
        if (user is not null)
        {
            user.IsVerified = envelope.Payload.Approved;
            user.VerificationStatus = envelope.Payload.Status;
            user.VerificationNotes = envelope.Payload.Reason;
            user.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = envelope.EventId,
            ConsumerGroup = GroupName,
            ProcessedAtUtc = DateTimeOffset.UtcNow
        });

        await db.SaveChangesAsync(ct);
    }
}
