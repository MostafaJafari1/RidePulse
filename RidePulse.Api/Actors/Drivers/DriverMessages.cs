namespace RidePulse.Api.Actors;

// درخواست دریافت یا ایجاد اکتور راننده
public record GetOrCreateDriver(string DriverId);

// راننده آفلاین با این فرمان آماده دریافت پیشنهاد می‌شود.
public record GoOnline;
// فقط راننده آزاد می‌تواند با این فرمان از چرخه پیشنهاد خارج شود.
public record GoOffline;
// فرستنده یک نسخه از وضعیت فعلی راننده دریافت می‌کند.
public record GetDriverState;
// آخرین مختصات راننده را در هر وضعیت جایگزین می‌کند.
public record UpdateLocation(double Latitude, double Longitude);
