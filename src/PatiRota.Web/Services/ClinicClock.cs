namespace PatiRota.Web.Services;

public sealed class ClinicClock(TimeProvider timeProvider)
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    public DateTime Now => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), Istanbul).DateTime, DateTimeKind.Unspecified);
    public DateOnly Today => DateOnly.FromDateTime(Now);
    public DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;
    public static DateTimeOffset InIstanbul(DateTime utc)
        => TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), Istanbul);
}
