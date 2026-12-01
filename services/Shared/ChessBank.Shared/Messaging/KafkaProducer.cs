using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ChessBank.Shared.Messaging;

public interface IKafkaProducer
{
    Task PublishAsync<T>(string topic, string key, KafkaEventEnvelope<T> envelope, CancellationToken ct = default);
    Task PublishRawAsync(string topic, string key, string jsonPayload, string? correlationId = null, CancellationToken ct = default);
}

public sealed class KafkaProducer : IKafkaProducer, IDisposable
{
    private readonly IProducer<string, string> _producer;
    private readonly ILogger<KafkaProducer> _logger;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public KafkaProducer(IConfiguration configuration, ILogger<KafkaProducer> logger)
    {
        _logger = logger;
        var bootstrap = configuration["Kafka:BootstrapServers"] ?? "kafka:9092";
        var config = new ProducerConfig
        {
            BootstrapServers = bootstrap,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageSendMaxRetries = 5,
            RetryBackoffMs = 200
        };
        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public Task PublishAsync<T>(string topic, string key, KafkaEventEnvelope<T> envelope, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(envelope, JsonOptions);
        return PublishRawAsync(topic, key, json, envelope.CorrelationId, ct);
    }

    public async Task PublishRawAsync(string topic, string key, string jsonPayload, string? correlationId = null, CancellationToken ct = default)
    {
        var message = new Message<string, string>
        {
            Key = key,
            Value = jsonPayload,
            Headers = new Headers()
        };

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            message.Headers.Add("X-Correlation-Id", Encoding.UTF8.GetBytes(correlationId));
        }

        var result = await _producer.ProduceAsync(topic, message, ct);
        _logger.LogInformation("Published Kafka message to {Topic} [Partition {Partition}, Offset {Offset}] CorrelationId={CorrelationId}",
            topic, result.Partition.Value, result.Offset.Value, correlationId);
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }
}
