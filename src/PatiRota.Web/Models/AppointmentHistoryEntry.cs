namespace PatiRota.Web.Models;

public enum AppointmentHistoryAction { Created, Rescheduled, StatusChanged }

// A history of this appointment, removed with it. Existing records are not backfilled.
public sealed class AppointmentHistoryEntry
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;
    public DateTime OccurredAtUtc { get; set; }
    public AppointmentHistoryAction Action { get; set; }
    public string ActorName { get; set; } = "";
    public string ActorRole { get; set; } = "";
    // Event-time access scope must survive changes to the appointment's pet or vet.
    public string OwnerId { get; set; } = "";
    public string VetUserId { get; set; } = "";
    public AppointmentStatus? PreviousStatus { get; set; }
    public AppointmentStatus Status { get; set; }
    public string PetName { get; set; } = "";
    public string ServiceName { get; set; } = "";
    public string VetName { get; set; } = "";
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
}
