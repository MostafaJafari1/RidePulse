using Akka.Actor;

namespace RidePulse.Api.Actors;

// ورود به فرایند تخصیص؛ همان قرارداد مرحله ششم
public record DispatchToDriver(string DriverId, IActorRef Driver);

// مرحله اول: پیشنهاد و رزرو موقت
public record TripOffer(string TripId, Guid DispatchAttemptId);
public record TripReserved(string TripId, string DriverId, Guid DispatchAttemptId);
public record TripRejected(string TripId, string DriverId, Guid DispatchAttemptId, string Reason);

// مرحله دوم: تأیید نهایی
public record ConfirmAssignment(string TripId, Guid DispatchAttemptId);
public record AssignmentConfirmed(string TripId, string DriverId, Guid DispatchAttemptId);
public record AssignmentRejected(string TripId, string DriverId, Guid DispatchAttemptId, string Reason);

// لغو یا انقضای رزرو قبل از تأیید قطعی
public record CancelReservation(string TripId, Guid DispatchAttemptId);
public record ReservationCancelled(string TripId, string DriverId, Guid DispatchAttemptId);
public record ReservationExpired(string TripId, string DriverId, Guid DispatchAttemptId);
