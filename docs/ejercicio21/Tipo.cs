public record LabelRequested(int OrderId, string CustomerId, string Carrier);

public interface ICarrierClient {
    Task<string> CreateLabelAsync(int orderId, string carrier, CancellationToken ct);
}

public class CarrierUnavailableException(string message) : Exception(message);

public class FakeCarrierClient : ICarrierClient {
    public async Task<string> CreateLabelAsync(int orderId, string carrier, CancellationToken ct) {
        await Task.Delay(Random.Shared.Next(50, 400), ct);
        if (carrier == "Bultral")
            throw new CarrierUnavailableException($"{carrier} no responde");
        return $"{carrier[..3].ToUpperInvariant()}-{orderId}-{Random.Shared.Next(1000, 9999)}";
    }
}
