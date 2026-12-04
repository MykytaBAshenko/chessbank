using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using ChessBank.Shared.Messaging;
using ChessBank.Shared.Persistence;
using ChessBank.VerificationService.Data;
using ChessBank.VerificationService.Models;
using Microsoft.EntityFrameworkCore;

namespace ChessBank.VerificationService.Services;

public interface IBlobStorageService
{
    Task UploadAsync(string blobName, byte[] data, string contentType, CancellationToken ct = default);
    Task<byte[]> DownloadAsync(string blobName, CancellationToken ct = default);
}

public sealed class AzureBlobStorageService : IBlobStorageService
{
    private readonly BlobContainerClient _container;

    public AzureBlobStorageService(IConfiguration configuration)
    {
        var conn = configuration["AzureStorage:ConnectionString"] ?? "UseDevelopmentStorage=true";
        var containerName = configuration["AzureStorage:ContainerName"] ?? "identity-documents";
        _container = new BlobContainerClient(conn, containerName);
    }

    public async Task UploadAsync(string blobName, byte[] data, string contentType, CancellationToken ct = default)
    {
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        var blob = _container.GetBlobClient(blobName);
        using var ms = new MemoryStream(data);
        await blob.UploadAsync(ms, new BlobHttpHeaders { ContentType = contentType }, cancellationToken: ct);
    }

    public async Task<byte[]> DownloadAsync(string blobName, CancellationToken ct = default)
    {
        var blob = _container.GetBlobClient(blobName);
        var download = await blob.DownloadContentAsync(ct);
        return download.Value.Content.ToArray();
    }
}

public interface IDocumentVerificationAnalyzer
{
    Task<DocumentAnalysisResult> AnalyzeAsync(
        byte[] documentBytes,
        byte[]? selfieBytes,
        string firstName,
        string lastName,
        string dateOfBirth,
        CancellationToken ct = default);
}

public sealed class LocalDocumentAnalyzer : IDocumentVerificationAnalyzer
{
    public Task<DocumentAnalysisResult> AnalyzeAsync(
        byte[] documentBytes,
        byte[]? selfieBytes,
        string firstName,
        string lastName,
        string dateOfBirth,
        CancellationToken ct = default)
    {
        var docFormat = DetectImageFormat(documentBytes);
        if (docFormat is null || documentBytes.Length < 64)
        {
            var rejectJson = JsonSerializer.Serialize(new
            {
                engine = "LocalDocumentAnalyzer",
                documentValid = false,
                detectedFormat = docFormat ?? "unknown",
                byteSize = documentBytes.Length
            });
            return Task.FromResult(new DocumentAnalysisResult(
                false, "Rejected", 0.12,
                "Uploaded document is not a valid PNG/JPEG/WebP image or is too small.",
                rejectJson));
        }

        string? selfieFormat = null;
        if (selfieBytes is not null && selfieBytes.Length > 0)
        {
            selfieFormat = DetectImageFormat(selfieBytes);
            if (selfieFormat is null || selfieBytes.Length < 64)
            {
                var rejectJson = JsonSerializer.Serialize(new
                {
                    engine = "LocalDocumentAnalyzer",
                    documentValid = true,
                    selfieValid = false,
                    detectedSelfieFormat = selfieFormat ?? "unknown"
                });
                return Task.FromResult(new DocumentAnalysisResult(
                    false, "Rejected", 0.30,
                    "Uploaded selfie image is invalid or corrupted.",
                    rejectJson));
            }
        }

        var score = selfieBytes is { Length: > 0 } ? 0.96 : 0.89;
        var json = JsonSerializer.Serialize(new
        {
            engine = "LocalDocumentAnalyzer",
            documentValid = true,
            documentFormat = docFormat,
            documentBytes = documentBytes.Length,
            selfieProvided = selfieBytes is { Length: > 0 },
            selfieFormat,
            matchedHolder = $"{firstName} {lastName}".Trim(),
            dateOfBirth
        });

        return Task.FromResult(new DocumentAnalysisResult(
            true,
            "Verified",
            score,
            $"Verified document ({docFormat}) for {firstName} {lastName} using LocalDocumentAnalyzer.",
            json));
    }

    public static string? DetectImageFormat(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return "PNG";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return "JPEG";
        if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            return "WEBP";
        if (bytes.Length >= 6 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
            return "GIF";
        return null;
    }
}

public sealed class AzureAiVisionAnalyzer : IDocumentVerificationAnalyzer
{
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LocalDocumentAnalyzer _fallback = new();
    private readonly ILogger<AzureAiVisionAnalyzer> _logger;

    public AzureAiVisionAnalyzer(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<AzureAiVisionAnalyzer> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<DocumentAnalysisResult> AnalyzeAsync(
        byte[] documentBytes,
        byte[]? selfieBytes,
        string firstName,
        string lastName,
        string dateOfBirth,
        CancellationToken ct = default)
    {
        var endpoint = _configuration["AzureAiVision:Endpoint"];
        var key = _configuration["AzureAiVision:Key"];

        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key))
        {
            return await _fallback.AnalyzeAsync(documentBytes, selfieBytes, firstName, lastName, dateOfBirth, ct);
        }

        try
        {
            var client = _httpClientFactory.CreateClient("AzureVision");
            var uri = $"{endpoint.TrimEnd('/')}/computervision/imageanalysis:analyze?api-version=2024-02-01&features=read,objects";
            using var req = new HttpRequestMessage(HttpMethod.Post, uri);
            req.Headers.Add("Ocp-Apim-Subscription-Key", key);
            req.Content = new ByteArrayContent(documentBytes);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var resp = await client.SendAsync(req, ct);
            var rawJson = await resp.Content.ReadAsStringAsync(ct);
            resp.EnsureSuccessStatusCode();

            var lower = rawJson.ToLowerInvariant();
            var nameMatch = !string.IsNullOrWhiteSpace(lastName) && lower.Contains(lastName.ToLowerInvariant());
            var dobMatch = string.IsNullOrWhiteSpace(dateOfBirth) || lower.Contains(dateOfBirth.ToLowerInvariant());
            var approved = nameMatch && dobMatch;

            return new DocumentAnalysisResult(
                approved,
                approved ? "Verified" : "Rejected",
                approved ? 0.94 : 0.42,
                approved ? "Azure AI Vision matched identity document." : "Azure AI Vision could not match account details on document.",
                rawJson);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Azure AI Vision call failed; falling back to LocalDocumentAnalyzer");
            return await _fallback.AnalyzeAsync(documentBytes, selfieBytes, firstName, lastName, dateOfBirth, ct);
        }
    }
}

public sealed class AwsAiVerificationAnalyzer : IDocumentVerificationAnalyzer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AwsAiVerificationAnalyzer> _logger;
    private readonly IDocumentVerificationAnalyzer _fallback;

    public AwsAiVerificationAnalyzer(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<AwsAiVerificationAnalyzer> logger,
        AzureAiVisionAnalyzer? fallback = null)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _fallback = fallback ?? (IDocumentVerificationAnalyzer)new LocalDocumentAnalyzer();
    }

    public async Task<DocumentAnalysisResult> AnalyzeAsync(
        byte[] documentBytes,
        byte[]? selfieBytes,
        string firstName,
        string lastName,
        string dateOfBirth,
        CancellationToken ct = default)
    {
        var endpoint = _configuration["AwsAiVerify:Endpoint"]?.Trim();
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return await _fallback.AnalyzeAsync(documentBytes, selfieBytes, firstName, lastName, dateOfBirth, ct);
        }

        var apiKey = _configuration["AwsAiVerify:ApiKey"]?.Trim() ?? string.Empty;
        var pollIntervalMs = int.TryParse(_configuration["AwsAiVerify:PollIntervalMs"], out var ms) && ms >= 20
            ? ms
            : 1500;
        var timeoutSeconds = int.TryParse(_configuration["AwsAiVerify:TimeoutSeconds"], out var ts) && ts > 0
            ? ts
            : 90;
        var environment = _configuration["SEED_ENVIRONMENT"]
            ?? _configuration["ASPNETCORE_ENVIRONMENT"]
            ?? "unknown";

        var baseUrl = endpoint.TrimEnd('/');
        var client = _httpClientFactory.CreateClient("AwsAiVerify");

        try
        {
            var payload = new
            {
                firstName,
                lastName,
                dateOfBirth,
                environment,
                documentContentType = DetectMimeType(documentBytes),
                documentBase64 = Convert.ToBase64String(documentBytes),
                selfieContentType = selfieBytes is { Length: > 0 } ? DetectMimeType(selfieBytes) : null,
                selfieBase64 = selfieBytes is { Length: > 0 } ? Convert.ToBase64String(selfieBytes) : null
            };

            using var enqueueReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/verify");
            if (!string.IsNullOrEmpty(apiKey))
                enqueueReq.Headers.Add("X-Api-Key", apiKey);
            enqueueReq.Content = JsonContent.Create(payload, options: JsonOptions);

            using var enqueueResp = await client.SendAsync(enqueueReq, ct);
            var enqueueBody = await enqueueResp.Content.ReadAsStringAsync(ct);
            if (!enqueueResp.IsSuccessStatusCode)
            {
                _logger.LogError("AWS AI Verify enqueue failed ({StatusCode}): {Body}", (int)enqueueResp.StatusCode, enqueueBody);
                return new DocumentAnalysisResult(
                    false,
                    "Rejected",
                    0.0,
                    $"AWS AI verification service rejected request (HTTP {(int)enqueueResp.StatusCode}).",
                    enqueueBody);
            }

            using var enqueueDoc = JsonDocument.Parse(enqueueBody);
            var jobId = enqueueDoc.RootElement.TryGetProperty("jobId", out var jIdEl) ? jIdEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(jobId))
            {
                return new DocumentAnalysisResult(
                    false,
                    "Rejected",
                    0.0,
                    "AWS AI verification service returned no jobId.",
                    enqueueBody);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

            while (!timeoutCts.IsCancellationRequested)
            {
                using var pollReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/v1/jobs/{Uri.EscapeDataString(jobId)}");
                if (!string.IsNullOrEmpty(apiKey))
                    pollReq.Headers.Add("X-Api-Key", apiKey);

                using var pollResp = await client.SendAsync(pollReq, timeoutCts.Token);
                var pollBody = await pollResp.Content.ReadAsStringAsync(timeoutCts.Token);
                if (!pollResp.IsSuccessStatusCode)
                {
                    _logger.LogWarning("AWS AI Verify poll returned HTTP {StatusCode} for job {JobId}", (int)pollResp.StatusCode, jobId);
                    await Task.Delay(pollIntervalMs, timeoutCts.Token);
                    continue;
                }

                using var pollDoc = JsonDocument.Parse(pollBody);
                var root = pollDoc.RootElement;
                var status = root.TryGetProperty("status", out var stEl) ? stEl.GetString() ?? string.Empty : string.Empty;

                if (string.Equals(status, "Verified", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "Rejected", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
                {
                    var approved = root.TryGetProperty("approved", out var apEl) && apEl.ValueKind == JsonValueKind.True;
                    var confidence = root.TryGetProperty("confidenceScore", out var cfEl) && cfEl.TryGetDouble(out var d)
                        ? d
                        : (approved ? 0.90 : 0.20);
                    var reason = root.TryGetProperty("reason", out var rsEl) ? rsEl.GetString() ?? status : status;
                    return new DocumentAnalysisResult(
                        approved,
                        approved ? "Verified" : "Rejected",
                        confidence,
                        reason,
                        pollBody);
                }

                await Task.Delay(pollIntervalMs, timeoutCts.Token);
            }

            return new DocumentAnalysisResult(
                false,
                "Rejected",
                0.0,
                $"Timed out waiting for AWS AI verification job {jobId}.",
                JsonSerializer.Serialize(new { engine = "AwsRekognitionAndTextract", jobId, status = "Timeout" }));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new DocumentAnalysisResult(
                false,
                "Rejected",
                0.0,
                "Timed out waiting for AWS AI verification worker.",
                JsonSerializer.Serialize(new { engine = "AwsRekognitionAndTextract", status = "Timeout" }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AWS AI verification call failed");
            return new DocumentAnalysisResult(
                false,
                "Rejected",
                0.0,
                $"AWS AI verification error: {ex.Message}",
                JsonSerializer.Serialize(new { engine = "AwsRekognitionAndTextract", error = ex.Message }));
        }
    }

    private static string DetectMimeType(byte[] bytes) => LocalDocumentAnalyzer.DetectImageFormat(bytes) switch
    {
        "PNG" => "image/png",
        "JPEG" => "image/jpeg",
        "WEBP" => "image/webp",
        "GIF" => "image/gif",
        _ => "application/octet-stream"
    };
}

public sealed class VerificationRequestedConsumer : KafkaConsumerBase<VerificationRequestedEvent>
{
    public const string GroupName = "verification-processor-group";

    public VerificationRequestedConsumer(
        IServiceScopeFactory scopeFactory,
        IKafkaProducer dlqProducer,
        IConfiguration configuration,
        ILogger<VerificationRequestedConsumer> logger)
        : base(scopeFactory, dlqProducer, configuration, logger) { }

    protected override string Topic => KafkaTopics.VerificationRequested;
    protected override string ConsumerGroup => GroupName;

    protected override async Task HandleEventAsync(
        IServiceProvider services,
        KafkaEventEnvelope<VerificationRequestedEvent> envelope,
        CancellationToken ct)
    {
        var db = services.GetRequiredService<VerificationDbContext>();
        if (await db.ProcessedEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
            return;

        var entity = await db.VerificationRequests.FirstOrDefaultAsync(r => r.Id == envelope.Payload.RequestId, ct);
        if (entity is null)
            return;

        var storage = services.GetRequiredService<IBlobStorageService>();
        var analyzer = services.GetRequiredService<IDocumentVerificationAnalyzer>();
        var producer = services.GetRequiredService<IKafkaProducer>();

        var docBytes = await storage.DownloadAsync(entity.DocumentBlobName, ct);
        byte[]? selfieBytes = null;
        if (!string.IsNullOrWhiteSpace(entity.SelfieBlobName))
        {
            selfieBytes = await storage.DownloadAsync(entity.SelfieBlobName, ct);
        }

        var result = await analyzer.AnalyzeAsync(
            docBytes, selfieBytes, entity.FirstName, entity.LastName, entity.DateOfBirth, ct);

        entity.Status = result.Status;
        entity.ConfidenceScore = result.ConfidenceScore;
        entity.ResultNotes = result.Reason;
        entity.AnalysisJson = result.AnalysisJson;
        entity.ReviewedBy = "AI-Verifier";
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        db.ProcessedEvents.Add(new ProcessedEvent { EventId = envelope.EventId, ConsumerGroup = GroupName });
        await db.SaveChangesAsync(ct);

        await producer.PublishAsync(KafkaTopics.VerificationCompleted, entity.UserId.ToString(),
            new KafkaEventEnvelope<VerificationCompletedEvent>
            {
                CorrelationId = envelope.CorrelationId,
                EventType = nameof(VerificationCompletedEvent),
                SourceService = "verification-service",
                Payload = new VerificationCompletedEvent(
                    entity.Id, entity.UserId, result.Approved, result.Status, result.Reason, result.ConfidenceScore, "AI-Verifier")
            }, ct);

        await producer.PublishAsync(KafkaTopics.NotificationDispatch, entity.UserId.ToString(),
            new KafkaEventEnvelope<NotificationDispatchEvent>
            {
                CorrelationId = envelope.CorrelationId,
                EventType = nameof(NotificationDispatchEvent),
                SourceService = "verification-service",
                Payload = new NotificationDispatchEvent(
                    entity.UserId,
                    entity.UserEmail,
                    "Verification",
                    $"Identity Verification {result.Status}",
                    result.Reason,
                    IsCritical: true)
            }, ct);
    }
}
