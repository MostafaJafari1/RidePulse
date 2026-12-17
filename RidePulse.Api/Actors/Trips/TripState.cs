namespace RidePulse.Api.Actors;

// مقادیر عددی وضعیت در پاسخ وب استفاده می‌شوند. ترتیب اعضا را حفظ کنید.
public enum TripStatus
{
    Requested,
    Dispatching,
    Assigned,
    Completed,
    Cancelled,
    Confirming
}

public record TripState(
    string TripId,
    TripStatus Status,
    double Latitude,
    double Longitude,
    string? DriverId,
    Guid? DispatchAttemptId = null
);
