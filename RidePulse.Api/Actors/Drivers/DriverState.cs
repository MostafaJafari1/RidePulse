namespace RidePulse.Api.Actors;

// مقادیر عددی وضعیت در پاسخ وب استفاده می‌شوند. ترتیب اعضا را حفظ کنید.
public enum DriverStatus
{
    Offline,
    Available,
    Busy,
    Reserved
}

public record DriverState(
    string DriverId,
    DriverStatus Status,
    double Latitude,
    double Longitude,
    string? CurrentTripId = null,
    Guid? CurrentDispatchAttemptId = null
);
