using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("LabelService", serviceVersion: "2.1.0"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource("Parcelo.Labels")
        .AddOtlpExporter())
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter("Parcelo.Labels")
        .AddView("parcelo.labels.duration", new ExplicitBucketHistogramConfiguration
        {
            Boundaries = [0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]
        })
        .AddOtlpExporter());

builder.Logging.AddOpenTelemetry(o => {
    o.IncludeFormattedMessage = true;
    o.IncludeScopes = true;
    o.AddOtlpExporter();
});

builder.Services.AddSingleton<LabelMetrics>();
builder.Services.AddSingleton<ICarrierClient, FakeCarrierClient>();
builder.Services.AddSingleton<LabelConsumer>();

builder.Build().Run();
