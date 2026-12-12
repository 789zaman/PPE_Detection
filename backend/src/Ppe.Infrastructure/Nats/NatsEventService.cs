using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Ppe.Application;

namespace Ppe.Infrastructure.Nats;

public sealed class NatsEventService(
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    ILogger<NatsEventService> logger) : BackgroundService, INatsPublisher
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Only violations (and configuration changes) are durable. Heartbeats are plain NATS
    // messages: on the durable queue they piled up behind live alerts (hundreds of
    // thousands in the VAPT replica) and delayed every new violation.
    private static readonly string[] DurableSubjects = ["ppe.v1.violation.>", "ppe.v1.configuration.>"];
    private static readonly string[] StatusSubjects = ["ppe.v1.worker.status", "ppe.v1.camera.status"];
    private NatsConnection? _connection;
    private NatsJSContext? _js;
    public bool IsConnected { get; private set; }

    public async Task PublishAsync(string subject, object payload, CancellationToken cancellationToken)
    {
        if (_js is null || !IsConnected)
        {
            logger.LogWarning("nats_publish_skipped {Subject}", subject);
            return;
        }

        var json = JsonSerializer.Serialize(payload, Json);
        await _js.PublishAsync(subject, json, cancellationToken: cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Nats:Enabled", true))
        {
            logger.LogInformation("nats_disabled");
            return;
        }

        var url = configuration["Nats:Url"] ?? "nats://127.0.0.1:4222";
        var backoff = 1;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_connection is not null)
                    await _connection.DisposeAsync();
                // VAPT F-2: the NATS server requires a token; it is never optional.
                var token = configuration["Nats:Token"];
                if (string.IsNullOrWhiteSpace(token))
                    throw new InvalidOperationException("Nats:Token is not configured (NATS_TOKEN).");
                _connection = new NatsConnection(new NatsOpts
                {
                    Url = url,
                    Name = "ppe-backend",
                    AuthOpts = new NatsAuthOpts { Token = token }
                });
                await _connection.ConnectAsync();
                _js = new NatsJSContext(_connection);
                await _js.CreateOrUpdateStreamAsync(new StreamConfig
                {
                    Name = "PPE",
                    Subjects = DurableSubjects,
                    MaxAge = TimeSpan.FromDays(7)
                }, stoppingToken);
                // Drop heartbeats that older builds stored durably.
                foreach (var subject in StatusSubjects)
                    await _js.PurgeStreamAsync("PPE", new StreamPurgeRequest { Filter = subject }, stoppingToken);
                // VAPT O-9: the consumer name must be set and equal the durable name,
                // otherwise JetStream rejects it ("consumer name in subject does not match
                // durable name") and no detection is ever ingested.
                var consumer = await _js.CreateOrUpdateConsumerAsync("PPE", new ConsumerConfig("ppe-backend")
                {
                    FilterSubject = "ppe.v1.violation.>",
                    MaxDeliver = 8
                }, stoppingToken);
                IsConnected = true;
                backoff = 1;
                logger.LogInformation("nats_connected {Url}", url);
                await Task.WhenAll(
                    ConsumeAsync(consumer, stoppingToken),
                    ConsumeStatusAsync(_connection, stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                IsConnected = false;
                logger.LogWarning(ex, "nats_reconnect {Delay}s", backoff);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoff), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                backoff = Math.Min(30, backoff * 2);
            }
        }

        IsConnected = false;
        if (_connection is not null)
            await _connection.DisposeAsync();
    }

    private async Task ConsumeStatusAsync(NatsConnection connection, CancellationToken stoppingToken)
    {
        await foreach (var msg in connection.SubscribeAsync<string>("ppe.v1.*.status", cancellationToken: stoppingToken))
        {
            var subject = msg.Subject ?? "";
            try
            {
                using var scope = scopes.CreateScope();
                var ingest = scope.ServiceProvider.GetRequiredService<IViolationIngestion>();
                if (subject == "ppe.v1.worker.status"
                    && JsonSerializer.Deserialize<WorkerStatusEvent>(msg.Data ?? "", Json) is { } worker)
                    await ingest.IngestWorkerStatusAsync(worker, stoppingToken);
                else if (subject == "ppe.v1.camera.status"
                    && JsonSerializer.Deserialize<CameraStatusEvent>(msg.Data ?? "", Json) is { } camera)
                    await ingest.IngestCameraStatusAsync(camera, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Heartbeats are best effort; the next one replaces a lost one.
                logger.LogWarning(ex, "nats_status_failed {Subject}", subject);
            }
        }
    }

    private async Task ConsumeAsync(INatsJSConsumer consumer, CancellationToken stoppingToken)
    {
        await foreach (var msg in consumer.ConsumeAsync<string>().WithCancellation(stoppingToken))
        {
            var subject = msg.Subject ?? "";
            var body = msg.Data ?? "";
            try
            {
                using var scope = scopes.CreateScope();
                var ingest = scope.ServiceProvider.GetRequiredService<IViolationIngestion>();
                if (subject.Contains("violation", StringComparison.OrdinalIgnoreCase))
                {
                    var evt = JsonSerializer.Deserialize<ViolationEvent>(body, Json)
                        ?? throw new InvalidOperationException("empty violation event");
                    await ingest.IngestAsync(evt, stoppingToken);
                }
                else if (subject.Contains("worker.status", StringComparison.OrdinalIgnoreCase))
                {
                    var evt = JsonSerializer.Deserialize<WorkerStatusEvent>(body, Json)
                        ?? throw new InvalidOperationException("empty worker status");
                    await ingest.IngestWorkerStatusAsync(evt, stoppingToken);
                }
                else if (subject.Contains("camera.status", StringComparison.OrdinalIgnoreCase))
                {
                    var evt = JsonSerializer.Deserialize<CameraStatusEvent>(body, Json)
                        ?? throw new InvalidOperationException("empty camera status");
                    await ingest.IngestCameraStatusAsync(evt, stoppingToken);
                }

                await msg.AckAsync(cancellationToken: stoppingToken);
            }
            catch (AppException ex) when (ex.Status is 400 or 404)
            {
                logger.LogError(ex, "nats_poison {Subject}", subject);
                await msg.AckTerminateAsync(cancellationToken: stoppingToken);
            }
            catch (Exception ex)
            {
                var delivered = msg.Metadata?.NumDelivered ?? 0;
                logger.LogError(ex, "nats_handler_failed {Subject} {Delivered}", subject, delivered);
                if (delivered >= 8)
                    await msg.AckTerminateAsync(cancellationToken: stoppingToken);
                else
                    await msg.NakAsync(delay: TimeSpan.FromSeconds(2), cancellationToken: stoppingToken);
            }
        }
    }
}
