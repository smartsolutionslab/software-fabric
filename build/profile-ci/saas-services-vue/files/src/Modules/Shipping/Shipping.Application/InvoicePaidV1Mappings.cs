using Shop.Contracts.Billing;
using Shop.Modules.Shipping.Application.Commands.CreateSample;
using Shop.Modules.Shipping.Domain.Samples;

namespace Shop.Modules.Shipping.Application;

/// <summary>The event as the command that records it: a sample named after the invoice.</summary>
public static class InvoicePaidV1Mappings
{
    extension(InvoicePaidV1 message)
    {
        public CreateSample ToCreateSample() => new(SampleName.From($"Invoice {message.InvoiceId} paid"));
    }
}
