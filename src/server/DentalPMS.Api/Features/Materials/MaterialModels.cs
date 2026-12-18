namespace DentalPMS.Api.Features.Materials;

/// <summary>A resin family. The key is the compatibility tag appliances and printers already share.</summary>
public sealed class ResinType
{
    public required string Tag { get; init; }
    public required string Name { get; set; }
    public decimal CostPerMl { get; set; }

    /// <summary>True when the price is a demo estimate rather than a published figure.</summary>
    public bool Estimate { get; set; }
}

/// <summary>One bottle in the practice's stock.</summary>
public sealed class ResinLot
{
    public Guid Id { get; init; }
    public required string ResinTag { get; init; }
    public required string LotCode { get; init; }
    public decimal VolumeMl { get; init; }
    public decimal RemainingMl { get; set; }
    public DateOnly ExpiresOn { get; init; }
}

public enum PrinterEventKind { PrintStarted, PrintFinished, PrintFailed, ResinLow, ResinEmpty, LotExpiring, TankRefilled, VatReplaced, Fault }

public enum EventSeverity { Info, Warning, Critical }

/// <summary>The hardware feed: what a printer reported or what staff did to it.</summary>
public sealed class PrinterEvent
{
    public Guid Id { get; init; }
    public Guid PrinterId { get; init; }
    public Guid? PrintJobId { get; init; }
    public PrinterEventKind Kind { get; init; }
    public EventSeverity Severity { get; init; }
    public required string Message { get; init; }
    public DateTimeOffset At { get; init; }
}
