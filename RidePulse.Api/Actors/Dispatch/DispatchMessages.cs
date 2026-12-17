using Akka.Actor;

namespace RidePulse.Api.Actors;

// ورود به فرایند تخصیص؛ همان قرارداد مرحله ششم
// انتخاب راننده از بیرون انجام می‌شود و سفر برای ارسال پیشنهاد به مرجع او نیاز دارد.
public record DispatchToDriver(string DriverId, IActorRef Driver);

// مرحله اول: پیشنهاد و رزرو موقت
// سفر برای هر تلاش تازه یک شناسه می‌سازد و آن را همراه پیشنهاد می‌فرستد.
public record TripOffer(string TripId, Guid DispatchAttemptId);
// راننده تا پایان مهلت منتظر تأیید همین سفر می‌ماند.
public record TripReserved(string TripId, string DriverId, Guid DispatchAttemptId);
// راننده علت نپذیرفتن پیشنهاد را با شناسه تلاش برمی‌گرداند.
public record TripRejected(string TripId, string DriverId, Guid DispatchAttemptId, string Reason);

// مرحله دوم: تأیید نهایی
// سفر از راننده رزروشده می‌خواهد همان تلاش را قطعی کند.
public record ConfirmAssignment(string TripId, Guid DispatchAttemptId);
// راننده اعلام می‌کند که برای همین سفر مشغول شده است.
public record AssignmentConfirmed(string TripId, string DriverId, Guid DispatchAttemptId);
// راننده اعلام می‌کند که این تلاش قابل تأیید نیست.
public record AssignmentRejected(string TripId, string DriverId, Guid DispatchAttemptId, string Reason);

// لغو یا انقضای رزرو قبل از تأیید قطعی
// سفر پیش از تأیید از راننده می‌خواهد تلاش مشخص‌شده را ببندد.
public record CancelReservation(string TripId, Guid DispatchAttemptId);
// راننده بسته شدن تلاش را اعلام می‌کند. این پاسخ ممکن است پس از شروع تلاش بعدی برسد.
public record ReservationCancelled(string TripId, string DriverId, Guid DispatchAttemptId);
// راننده پس از پایان مهلت و آزاد شدن، صاحب رزرو را مطلع می‌کند.
public record ReservationExpired(string TripId, string DriverId, Guid DispatchAttemptId);
