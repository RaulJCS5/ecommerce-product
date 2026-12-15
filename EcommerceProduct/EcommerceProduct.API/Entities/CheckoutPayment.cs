using System.ComponentModel.DataAnnotations.Schema;

namespace EcommerceProduct.API.Entities;

public sealed class CheckoutPayment
{
    internal const string SimulatorPrefix = "sim_test_";
    internal static readonly TimeSpan SimulationLifetime = TimeSpan.FromHours(1);

    public int OrderId { get; set; }
    public int CustomerId { get; set; }
    public Guid RequestKey { get; set; }
    public string Currency { get; set; } = string.Empty;
    public PaymentStatus Status { get; set; } = PaymentStatus.AwaitingPayment;
    public string? SessionId { get; set; }
    public string? SessionUrl { get; set; }

    [NotMapped]
    public bool IsSimulated => SessionId?.StartsWith(SimulatorPrefix, StringComparison.Ordinal) == true;

    public static string SimulatedSessionId(int customerId, Guid requestKey) =>
        $"{SimulatorPrefix}{customerId}_{requestKey:N}";
}

public enum PaymentStatus
{
    AwaitingPayment = 1,
    Paid = 2,
    Expired = 3
}
