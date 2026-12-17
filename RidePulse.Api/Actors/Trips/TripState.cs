namespace RidePulse.Api.Actors;

// مقادیر عددی وضعیت در پاسخ وب استفاده می‌شوند. ترتیب اعضا را حفظ کنید.
public enum TripStatus
{
    // سفر ایجاد شده و آماده انتخاب راننده است.
    Requested,
    // پیشنهاد ارسال شده و سفر منتظر پاسخ رزرو است.
    Dispatching,
    // راننده تخصیص قطعی را تأیید کرده است.
    Assigned,
    // وضعیت پایان سفر برای مراحل بعدی تعریف شده و هنوز رفتاری ندارد.
    Completed,
    // وضعیت لغو کل سفر در این مرحله پیاده‌سازی نشده است.
    Cancelled,
    // درخواست تأیید ارسال شده اما نتیجه هنوز به سفر نرسیده است.
    Confirming
}

// تصویر وضعیت سفر شامل مختصات اولیه و نتیجه آخرین تخصیص است.
public record TripState(
    string TripId,
    TripStatus Status,
    double Latitude,
    double Longitude,
    // شناسه راننده تا پیش از دریافت تأیید قطعی خالی می‌ماند.
    string? DriverId,
    // شناسه تلاش پس از موفقیت حفظ می‌شود تا بتوان آن را با وضعیت راننده تطبیق داد.
    Guid? DispatchAttemptId = null
);
