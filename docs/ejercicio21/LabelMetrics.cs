using System.Diagnostics.Metrics;

public sealed class LabelMetrics {
    private readonly Counter<long> _generated;
    private readonly Histogram<double> _duration;

    public LabelMetrics(IMeterFactory meterFactory) {
        var meter = meterFactory.Create("Parcelo.Labels");
        _generated = meter.CreateCounter<long>(
            "parcelo.labels.generated", unit: "{label}",
            description: "Etiquetas solicitadas, por transportista y resultado.");
        _duration = meter.CreateHistogram<double>(
            "parcelo.labels.duration", unit: "s",
            description: "Duración de la generación de la etiqueta.");
    }

    public void Record(string carrier, bool success, double seconds) {
        _generated.Add(1,
            new KeyValuePair<string, object?>("carrier", carrier),
            new KeyValuePair<string, object?>("label.result", success ? "success" : "failure"));
        _duration.Record(seconds,
            new KeyValuePair<string, object?>("carrier", carrier));
    }
}
