using Akka.Actor;
using RidePulse.Api.Actors;

namespace RidePulse.Api.Endpoints;

internal static class DriverEndpoints
{
    public static void MapDriverEndpoints(this WebApplication app, ActorDirectory actors)
    {
        var drivers = app.MapGroup("/drivers/{driverId}");

        drivers.MapPost("/online", (string driverId) => SendAsync(driverId, new GoOnline()));
        drivers.MapPost("/offline", (string driverId) => SendAsync(driverId, new GoOffline()));
        drivers.MapPut("/location", (string driverId, UpdateLocation message) => SendAsync(driverId, message));

        drivers.MapGet("", async (string driverId) =>
        {
            var driver = await actors.GetDriverAsync(driverId);
            return await actors.ReadDriverAsync(driver);
        });

        async Task<IResult> SendAsync(string driverId, object command)
        {
            var driver = await actors.GetDriverAsync(driverId);
            driver.Tell(command);
            return Results.Accepted();
        }
    }
}
