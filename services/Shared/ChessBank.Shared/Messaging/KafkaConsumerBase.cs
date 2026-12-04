using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ChessBank.Shared.Messaging;

public abstract class KafkaConsumerBase<TPayload> : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IKafkaProducer _dlqProducer;
    private readonly IConfiguration _configuration;
    private readonly ILogger _logger;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected abstract string Topic { get; }
    protected abstract string ConsumerGroup { get; }

    protected KafkaConsumerBase(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger logger)
    {
        _scopeFactory = scopeFactory;
        _dlqProducer = dlqProducer;
        _configuration = configuration;
        _logger = logger;
    }

    protected abstract Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<TPayload> envelope,
        CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var bootstrap = _configuration["Kafka:BootstrapServers"] ?? "kafka:9092";
        if (!KafkaClientConfigHelper.IsSaslSsl(_configuration))
        {
            await EnsureTopicsExistAsync(bootstrap, new[] { Topic, KafkaTopics.Dlq(Topic) }, stoppingToken);
        }

        var config = new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = ConsumerGroup,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            AllowAutoCreateTopics = !KafkaClientConfigHelper.IsSaslSsl(_configuration)
        };
        KafkaClientConfigHelper.ApplySecurity(config, _configuration);

        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe(Topic);
        _logger.LogInformation("Subscribed to Kafka topic {Topic} in group {Group}", Topic, ConsumerGroup);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cr = await Task.Run(() => consumer.Consume(TimeSpan.FromMilliseconds(500)), stoppingToken);
                if (cr is null || cr.IsPartitionEOF)
                {
                    continue;
                }

                await ProcessWithRetryAsync(cr, stoppingToken);
                consumer.Commit(cr);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (ConsumeException ex)
            {
                _logger.LogWarning(ex, "Kafka consume error on topic {Topic}, retrying shortly...", Topic);
                await Task.Delay(1500, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in consumer loop for {Topic}", Topic);
                await Task.Delay(2000, stoppingToken);
            }
        }

        consumer.Close();
    }

    private async Task ProcessWithRetryAsync(ConsumeResult<string, string> cr, CancellationToken ct)
    {
        const int maxAttempts = 3;
        KafkaEventEnvelope<TPayload>? envelope = null;

        try
        {
            envelope = JsonSerializer.Deserialize<KafkaEventEnvelope<TPayload>>(cr.Message.Value, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deserialize message on {Topic}; sending directly to DLQ", Topic);
            await SendToDlqAsync(cr, $"Deserialization failure: {ex.Message}", ct);
            return;
        }

        if (envelope is null)
        {
            await SendToDlqAsync(cr, "Null envelope after deserialization", ct);
            return;
        }

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await HandleEventAsync(scope.ServiceProvider, envelope, ct);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                var delayMs = (int)Math.Pow(2, attempt) * 250;
                _logger.LogWarning(ex,
                    "Attempt {Attempt}/{MaxAttempts} failed for EventId={EventId} on {Topic}; retrying in {DelayMs}ms",
                    attempt, maxAttempts, envelope.EventId, Topic, delayMs);
                await Task.Delay(delayMs, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "All {MaxAttempts} attempts failed for EventId={EventId} on {Topic}; routing to DLQ",
                    maxAttempts, envelope.EventId, Topic);
                await SendToDlqAsync(cr, ex.ToString(), ct);
            }
        }
    }

    private async Task SendToDlqAsync(ConsumeResult<string, string> cr, string error, CancellationToken ct)
    {
        var dlqTopic = KafkaTopics.Dlq(Topic);
        var payload = JsonSerializer.Serialize(new
        {
            originalTopic = Topic,
            originalKey = cr.Message.Key,
            originalValue = cr.Message.Value,
            error,
            failedAtUtc = DateTimeOffset.UtcNow
        }, JsonOptions);

        string? correlationId = null;
        if (cr.Message.Headers.TryGetLastBytes("X-Correlation-Id", out var bytes))
        {
            correlationId = Encoding.UTF8.GetString(bytes);
        }

        await _dlqProducer.PublishRawAsync(dlqTopic, cr.Message.Key ?? Guid.NewGuid().ToString(), payload, correlationId, ct);
    }

    private async Task EnsureTopicsExistAsync(string bootstrap, IEnumerable<string> topics, CancellationToken ct)
    {
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
                var specs = topics.Select(t => new TopicSpecification
                {
                    Name = t,
                    NumPartitions = 1,
                    ReplicationFactor = 1
                }).ToList();
                await admin.CreateTopicsAsync(specs);
                return;
            }
            catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists))
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Waiting for Kafka broker at {Bootstrap} ({Message})", bootstrap, ex.Message);
                await Task.Delay(2000, ct);
            }
        }
    }
}
