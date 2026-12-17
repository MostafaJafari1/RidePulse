namespace RidePulse.Api.Actors;

// درخواست ایجاد سفر
public record CreateTrip(
    string TripId,
    double Latitude,
    double Longitude
);

// درخواست دریافت اکتور سفر
public record GetTrip(string TripId);

public record GetTripState;
