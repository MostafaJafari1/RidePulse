using Akka.Actor;

namespace RidePulse.Api.Actors;

// درخواست شروع تخصیص سفر به راننده
public record DispatchToDriver(
    string DriverId,
    IActorRef Driver
);

// پیشنهاد سفر همراه با شناسه تلاش تخصیص
public record TripOffer(
    string TripId,
    Guid DispatchAttemptId
);

// پاسخ مثبت راننده به یک تلاش مشخص
public record TripAccepted(
    string TripId,
    string DriverId,
    Guid DispatchAttemptId
);

// پاسخ منفی راننده به یک تلاش مشخص
public record TripRejected(
    string TripId,
    string DriverId,
    Guid DispatchAttemptId,
    string Reason
);