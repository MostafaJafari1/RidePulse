namespace RidePulse.Api.Actors;

// مقادیر عددی وضعیت در پاسخ وب استفاده می‌شوند. ترتیب اعضا را حفظ کنید.
public enum DriverStatus
{
    // راننده در چرخه پیشنهاد نیست.
    Offline,
    // راننده آماده رزرو است.
    Available,
    // سفر راننده قطعی شده است.
    Busy,
    // راننده موقتاً برای یک تلاش کنار گذاشته شده است.
    Reserved
}

// این داده‌ها به درخواست‌کننده برمی‌گردند و مرجع داخلی مالک رزرو در آن‌ها وجود ندارد.
public record DriverState(
    string DriverId,
    DriverStatus Status,
    double Latitude,
    double Longitude,
    // شناسه سفر از زمان رزرو مقدار می‌گیرد و پس از تأیید باقی می‌ماند.
    string? CurrentTripId = null,
    // شناسه تلاش، رزروهای مختلف یک سفر را از هم جدا می‌کند.
    Guid? CurrentDispatchAttemptId = null
);
