using Akka.Actor;
using RidePulse.Api.Actors;

namespace RidePulse.Api.Endpoints;

internal static class TripEndpoints
{
    public static void MapTripEndpoints(this WebApplication app, ActorDirectory actors)
    {
        var trips = app.MapGroup("/trips");

        trips.MapPost("", async (CreateTrip request) =>
        {
            var trip = await actors.CreateTripAsync(request);
            return await actors.ReadTripAsync(trip);
        });

        trips.MapGet("/{tripId}", async (string tripId) =>
        {
            var trip = await actors.FindTripAsync(tripId);
            if (trip is null)
                return Results.NotFound();

            return Results.Ok(await actors.ReadTripAsync(trip));
        });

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
