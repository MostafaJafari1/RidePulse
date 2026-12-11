using Akka.Actor;

namespace RidePulse.Api.Actors;

// دستور شروع تخصیص سفر به یک راننده مشخص
public record DispatchToDriver(
    string DriverId,
    IActorRef Driver
);

// پیشنهاد سفر به راننده
public record TripOffer(
    string TripId
);

// پاسخ مثبت راننده به پیشنهاد سفر
public record TripAccepted(
    string TripId,
    string DriverId
);

// پاسخ منفی راننده به پیشنهاد سفر
public record TripRejected(
    string TripId,
    string DriverId,
    string Reason
);