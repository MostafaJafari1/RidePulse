namespace RidePulse.Api.Actors;

// درخواست دریافت یا ایجاد اکتور راننده
public record GetOrCreateDriver(string DriverId);

public record GoOnline;
public record GoOffline;
public record GetDriverState;
public record UpdateLocation(double Latitude, double Longitude);
