using ADF247.Api.Data;
using ADF247.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace ADF247.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/vehicle-maintenance")]
public sealed class VehicleMaintenanceController(Adf247DbContext database) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record ItvRequest(DateOnly? ItvDate);
    public sealed record KmsRequest(decimal Kms);
    public sealed record NoteRequest(string? Text);
    public sealed record CompleteRequest(bool Completed);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (await CarnetIfAllowedAsync(ct) is null) return Forbid();
        var vehicles = await database.Vehicles.AsNoTracking().OrderBy(v => v.Indicatiu).ToListAsync(ct);
        var open = await database.VehicleNotes.AsNoTracking().Where(n => !n.IsCompleted)
            .GroupBy(n => n.VehicleId).Select(g => new { VehicleId = g.Key, Count = g.Count() }).ToListAsync(ct);
        return Ok(vehicles.Select(v => new
        {
            v.Id, v.Indicatiu, v.Modelo, v.Matricula, v.Litres, v.Kms,
            itvDate = v.ItvDate?.ToString("yyyy-MM-dd"),
            openNotes = open.FirstOrDefault(o => o.VehicleId == v.Id)?.Count ?? 0
        }));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        if (await CarnetIfAllowedAsync(ct) is null) return Forbid();
        var vehicle = await database.Vehicles.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, ct);
        if (vehicle is null) return NotFound();
        var notes = await database.VehicleNotes.AsNoTracking().Where(n => n.VehicleId == id)
            .OrderBy(n => n.IsCompleted).ThenByDescending(n => n.CreatedAt).ToListAsync(ct);

        var forms = await database.CampaignForms.AsNoTracking()
            .OrderByDescending(f => f.UpdatedAt).Take(300).ToListAsync(ct);
        CampaignForm? lastForm = forms.FirstOrDefault(f => UsesVehicle(f.VehiclesJson, vehicle.Indicatiu));

        var carnets = notes.Select(n => n.CreatedByNCarnet)
            .Concat(notes.Where(n => n.CompletedByNCarnet != null).Select(n => n.CompletedByNCarnet!))
            .Append(lastForm?.CreatedByNCarnet ?? "")
            .Append(vehicle.ItvUpdatedByNCarnet ?? "").Append(vehicle.KmsUpdatedByNCarnet ?? "")
            .Where(c => c.Length > 0).Distinct().ToList();
        var names = await database.Users.AsNoTracking().IgnoreQueryFilters().Where(u => carnets.Contains(u.NCarnet))
            .Select(u => new { u.NCarnet, u.Name, u.LastName }).ToListAsync(ct);
        string? NameOf(string? c) => c is null ? null
            : names.Where(u => u.NCarnet == c).Select(u => $"{u.Name} {u.LastName}".Trim()).FirstOrDefault() ?? c;

        return Ok(new
        {
            vehicle.Id, vehicle.Indicatiu, vehicle.Modelo, vehicle.Matricula, vehicle.Litres, vehicle.Kms,
            itvDate = vehicle.ItvDate?.ToString("yyyy-MM-dd"),
            itvUpdatedAt = vehicle.ItvUpdatedAt, itvUpdatedBy = NameOf(vehicle.ItvUpdatedByNCarnet),
            kmsUpdatedAt = vehicle.KmsUpdatedAt, kmsUpdatedBy = NameOf(vehicle.KmsUpdatedByNCarnet),
            lastForm = lastForm is null ? null : new { at = lastForm.UpdatedAt, by = NameOf(lastForm.CreatedByNCarnet), lastForm.ConvocatoriaId },
            notes = notes.Select(n => new
            {
                n.Id, n.Text, n.CreatedAt, createdBy = NameOf(n.CreatedByNCarnet), n.CreatedByNCarnet,
                n.IsCompleted, n.CompletedAt, completedBy = NameOf(n.CompletedByNCarnet)
            })
        });
    }

    [HttpPut("{id:int}/itv")]
    public async Task<IActionResult> SetItv(int id, [FromBody] ItvRequest request, CancellationToken ct)
    {
        var carnet = await CarnetIfAllowedAsync(ct);
        if (carnet is null) return Forbid();
        var vehicle = await database.Vehicles.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (vehicle is null) return NotFound();
        vehicle.ItvDate = request.ItvDate;
        vehicle.ItvUpdatedAt = DateTime.UtcNow;
        vehicle.ItvUpdatedByNCarnet = carnet;
        await database.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:int}/kms")]
    public async Task<IActionResult> SetKms(int id, [FromBody] KmsRequest request, CancellationToken ct)
    {
        var carnet = await CarnetIfAllowedAsync(ct);
        if (carnet is null) return Forbid();
        if (request.Kms < 0) return BadRequest(new { message = "Els km no poden ser negatius." });
        var vehicle = await database.Vehicles.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (vehicle is null) return NotFound();
        vehicle.Kms = request.Kms;
        vehicle.KmsUpdatedAt = DateTime.UtcNow;
        vehicle.KmsUpdatedByNCarnet = carnet;
        await database.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:int}/notes")]
    public async Task<IActionResult> AddNote(int id, [FromBody] NoteRequest request, CancellationToken ct)
    {
        var carnet = await CarnetIfAllowedAsync(ct);
        if (carnet is null) return Forbid();
        var text = request.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return BadRequest(new { message = "La nota no pot estar buida." });
        var vehicle = await database.Vehicles.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (vehicle is null) return NotFound();
        database.VehicleNotes.Add(new VehicleNote
        {
            AdfId = vehicle.AdfId,
            VehicleId = id,
            Text = text.Length > 1000 ? text[..1000] : text,
            CreatedByNCarnet = carnet,
            CreatedAt = DateTime.UtcNow
        });
        await database.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("notes/{noteId:int}/complete")]
    public async Task<IActionResult> Complete(int noteId, [FromBody] CompleteRequest request, CancellationToken ct)
    {
        var carnet = await CarnetIfAllowedAsync(ct);
        if (carnet is null) return Forbid();
        var note = await database.VehicleNotes.FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null) return NotFound();
        note.IsCompleted = request.Completed;
        note.CompletedAt = request.Completed ? DateTime.UtcNow : null;
        note.CompletedByNCarnet = request.Completed ? carnet : null;
        await database.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("notes/{noteId:int}")]
    public async Task<IActionResult> DeleteNote(int noteId, CancellationToken ct)
    {
        var carnet = await CarnetIfAllowedAsync(ct);
        if (carnet is null) return Forbid();
        var note = await database.VehicleNotes.FirstOrDefaultAsync(n => n.Id == noteId, ct);
        if (note is null) return NotFound();
        if (!string.Equals(note.CreatedByNCarnet, carnet, StringComparison.Ordinal)) return Forbid();
        database.VehicleNotes.Remove(note);
        await database.SaveChangesAsync(ct);
        return NoContent();
    }

    private static bool UsesVehicle(string vehiclesJson, string indicatiu)
    {
        try
        {
            using var doc = JsonDocument.Parse(vehiclesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                foreach (var prop in item.EnumerateObject())
                {
                    if (prop.Name.Equals("vehicleName", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(prop.Value.GetString(), indicatiu, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        catch (JsonException) { }
        return false;
    }

    private async Task<string?> CarnetIfAllowedAsync(CancellationToken ct)
    {
        var carnet = User.FindFirst("nCarnet")?.Value;
        if (string.IsNullOrWhiteSpace(carnet)) return null;
        var allowed = await database.Roles.AnyAsync(r => r.NCarnet == carnet
            && (r.IsAdmin || r.IsDeveloper || r.IsCapOperatiu || r.IsCapColla || r.IsManteniment), ct);
        return allowed ? carnet : null;
    }
}
