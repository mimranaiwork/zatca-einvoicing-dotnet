namespace Zatca.EInvoicing.Models;

/// <summary>Calculated amounts for one line.</summary>
public sealed record LineTotals(
    InvoiceLine Line,
    decimal NetAmount,
    decimal VatRate,
    decimal VatAmount,
    decimal AmountWithVat);

/// <summary>VAT breakdown for one category and rate.</summary>
public sealed record VatSubtotal(
    VatCategory Category,
    decimal Rate,
    decimal TaxableAmount,
    decimal VatAmount,
    string? ExemptionReasonCode,
    string? ExemptionReason);

/// <summary>
/// Invoice totals computed the way ZATCA validates them: line amounts rounded to two decimals,
/// VAT per category calculated on the category's taxable amount (BR-CO-17).
/// </summary>
public sealed record InvoiceTotals(
    IReadOnlyList<LineTotals> Lines,
    IReadOnlyList<VatSubtotal> Subtotals,
    decimal LineExtensionAmount,
    decimal TaxExclusiveAmount,
    decimal VatAmount,
    decimal TaxInclusiveAmount,
    decimal PayableAmount)
{
    public static InvoiceTotals Calculate(Invoice invoice)
    {
        var lines = invoice.Lines.Select(l =>
        {
            var rate = l.VatCategory == VatCategory.S ? l.VatRate : 0m;
            var net = Round(l.Quantity * l.UnitPrice);
            var vat = Round(net * rate / 100m);
            return new LineTotals(l, net, rate, vat, net + vat);
        }).ToList();

        var subtotals = lines
            .GroupBy(l => (l.Line.VatCategory, l.VatRate))
            .Select(g =>
            {
                var taxable = g.Sum(x => x.NetAmount);
                var first = g.First().Line;
                return new VatSubtotal(
                    g.Key.VatCategory,
                    g.Key.VatRate,
                    taxable,
                    Round(taxable * g.Key.VatRate / 100m),
                    first.ExemptionReasonCode,
                    first.ExemptionReason);
            })
            .OrderBy(s => s.Category).ThenByDescending(s => s.Rate)
            .ToList();

        var lineExtension = lines.Sum(l => l.NetAmount);
        var vatTotal = subtotals.Sum(s => s.VatAmount);
        var inclusive = lineExtension + vatTotal;

        return new InvoiceTotals(lines, subtotals, lineExtension, lineExtension, vatTotal, inclusive, inclusive);
    }

    internal static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
