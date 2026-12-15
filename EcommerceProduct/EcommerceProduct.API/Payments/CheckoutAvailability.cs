using Microsoft.Extensions.Options;

namespace EcommerceProduct.API.Payments;

public sealed class CheckoutAvailability(IWebHostEnvironment environment, IConfiguration configuration,
    IOptions<StripeCheckoutSettings> stripe)
{
    public bool SimulatorEnabled => environment.IsDevelopment() &&
        (configuration.GetValue<bool?>("Checkout:SimulatorEnabled") ?? !StripeEnabled);

    public bool StripeEnabled => stripe.Value.IsConfigured;

    public bool Enabled => SimulatorEnabled || StripeEnabled;
}
