using Akka.Actor;
using RidePulse.Api.Actors;

namespace RidePulse.Api.Endpoints;

// مسیرهای وب سفر، انتخاب راننده را به اکتور سفر اعلام می‌کنند.
internal static class TripEndpoints
{
    // عملیات ایجاد، مشاهده و تخصیص سفر را در یک گروه ثبت می‌کنیم.
    public static void MapTripEndpoints(this WebApplication app, ActorDirectory actors)
    {
        // پیشوند مشترک مسیرها از تکرار آدرس پایه جلوگیری می‌کند.
        var trips = app.MapGroup("/trips");

        // پس از دریافت مرجع، وضعیت واقعی سفر را حتی برای شناسه تکراری می‌خوانیم.
        trips.MapPost("", async (CreateTrip request) =>
        {
            var trip = await actors.CreateTripAsync(request);
            return await actors.ReadTripAsync(trip);
        });

        // برای شناسه ناشناخته پاسخ ۴۰۴ می‌دهیم تا جست‌وجو سفر جدید نسازد.
        trips.MapGet("/{tripId}", async (string tripId) =>
        {
            var trip = await actors.FindTripAsync(tripId);
            if (trip is null)
                return Results.NotFound();

            return Results.Ok(await actors.ReadTripAsync(trip));
        });

        // این درخواست فقط فرایند رزرو را شروع می‌کند. تأیید نهایی بین دو اکتور انجام می‌شود.
        trips.MapPost("/{tripId}/dispatch/{driverId}", async (string tripId, string driverId) =>
        {
            var trip = await actors.FindTripAsync(tripId);
            if (trip is null)
                return Results.NotFound();

            // فقط پس از یافتن سفر، در صورت نیاز اکتور راننده را می‌سازیم.
            var driver = await actors.GetDriverAsync(driverId);
            trip.Tell(new DispatchToDriver(driverId, driver));

            // نتیجه نهایی تخصیص بعداً از وضعیت سفر خوانده می‌شود.
            return Results.Accepted();
        });
    }
}
