namespace ADF247.Api.Models;

public sealed class VehicleNote
{
    public int Id { get; set; }
    public int AdfId { get; set; }
    public int VehicleId { get; set; }
    public required string Text { get; set; }
    public required string CreatedByNCarnet { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsCompleted { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? CompletedByNCarnet { get; set; }
}
