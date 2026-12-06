using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Trace;

public sealed class LabelConsumer(ICarrierClient carrierClient, LabelMetrics metrics, ILogger<LabelConsumer> logger) {
    private static readonly ActivitySource Source = new("Parcelo.Labels", "2.1.0");

    private static IEnumerable<string> GetHeader(IReadOnlyDictionary<string, string> h, string key) =>
        h.TryGetValue(key, out var v) ? [v] : [];

    public async Task<bool> HandleAsync( LabelRequested message, IReadOnlyDictionary<string, string> headers, CancellationToken ct) {
        var parent = Propagators.DefaultTextMapPropagator.Extract(default, headers, GetHeader);
        Baggage.Current = parent.Baggage;
        using var activity = Source.StartActivity(
            "labels process", ActivityKind.Consumer, parent.ActivityContext,
            tags: [new("parcelo.carrier", message.Carrier), new("parcelo.order_id", message.OrderId),
                   new("parcelo.customer_id", message.CustomerId)]);
        using var scope = logger.BeginScope(
            new Dictionary<string, object> { ["OrderId"] = message.OrderId, ["Carrier"] = message.Carrier });

        var start = Stopwatch.GetTimestamp();
        var success = false;
        try {
            var tracking = await carrierClient.CreateLabelAsync(message.OrderId, message.Carrier, ct);
            success = true;
            logger.LogInformation("Etiqueta generada con seguimiento {TrackingNumber} para el pedido {OrderId}",
                tracking, message.OrderId);
            return true;
        } catch (CarrierUnavailableException ex) {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.AddException(ex);
            logger.LogWarning(ex, "Transportista {Carrier} no disponible para el pedido {OrderId}",
                message.Carrier, message.OrderId);
            return false;
        } finally {
            metrics.Record(message.Carrier, success, Stopwatch.GetElapsedTime(start).TotalSeconds);
        }
    }
}
