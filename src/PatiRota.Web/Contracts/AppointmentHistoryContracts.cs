using System.Text.Json.Serialization;
using PatiRota.Web.Models;

namespace PatiRota.Web.Contracts;

public sealed record AppointmentHistoryDto(int Id, AppointmentHistoryAction Action, DateTimeOffset OccurredAt,
    string ActorName, string ActorRole,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] AppointmentStatus? PreviousStatus,
    AppointmentStatus Status, string PetName, string ServiceName, string VetName, DateTime StartsAt, DateTime EndsAt);
