using Akka.Actor;
using Akka.Hosting;
using RidePulse.Api.Actors;

var builder = WebApplication.CreateBuilder(args);

// راه‌اندازی ActorSystem
builder.Services.AddAkka("RidePulseSystem", akka =>
{
});

var app = builder.Build();

var actorSystem = app.Services
    .GetRequiredService<ActorSystem>();

var timeout = TimeSpan.FromSeconds(5);

// ایجاد اکتور مدیریتی رانندگان
var driverManager = actorSystem.ActorOf(
    Props.Create<DriverManagerActor>(),
    "drivers"
);

// ایجاد اکتور مدیریتی سفرها
var tripManager = actorSystem.ActorOf(
    Props.Create<TripManagerActor>(),
    "trips"
);

// دریافت یا ایجاد اکتور راننده
async Task<IActorRef> GetDriver(string driverId)
{
    return await driverManager.Ask<IActorRef>(
        new GetOrCreateDriver(driverId),
        timeout
    );
}

// پیدا کردن اکتور سفر
async Task<IActorRef> FindTrip(string tripId)
{
    return await tripManager.Ask<IActorRef>(
        new GetTrip(tripId),
        timeout
    );
}

// آنلاین شدن راننده
app.MapPost("/drivers/{driverId}/online",
    async (string driverId) =>
    {
        var driver = await GetDriver(driverId);

        driver.Tell(new GoOnline());

        return Results.Accepted();
    });

// آفلاین شدن راننده
app.MapPost("/drivers/{driverId}/offline",
    async (string driverId) =>
    {
        var driver = await GetDriver(driverId);

        driver.Tell(new GoOffline());

        return Results.Accepted();
    });

// به‌روزرسانی موقعیت راننده
app.MapPut("/drivers/{driverId}/location",
    async (string driverId, UpdateLocation message) =>
    {
        var driver = await GetDriver(driverId);

        driver.Tell(message);

        return Results.Accepted();
    });

// دریافت وضعیت راننده
app.MapGet("/drivers/{driverId}",
    async (string driverId) =>
    {
        var driver = await GetDriver(driverId);

        return await driver.Ask<DriverState>(
            new GetDriverState(),
            timeout
        );
    });

// ایجاد سفر جدید
app.MapPost("/trips", async (CreateTrip message) =>
{
    var trip = await tripManager.Ask<IActorRef>(
        message,
        timeout
    );

    return await trip.Ask<TripState>(
        new GetTripState(),
        timeout
    );
});

// شروع فرایند تخصیص سفر به راننده
app.MapPost("/trips/{tripId}/dispatch/{driverId}",
    async (string tripId, string driverId) =>
    {
        // پیدا کردن اکتور سفر
        var trip = await FindTrip(tripId);

        if (trip.Equals(ActorRefs.Nobody))
            return Results.NotFound();

        // دریافت مرجع اکتور راننده
        var driver = await GetDriver(driverId);

        // ارسال دستور شروع تخصیص به اکتور سفر
        trip.Tell(new DispatchToDriver(
            driverId,
            driver
        ));

        return Results.Accepted();
    });

// دریافت وضعیت سفر
app.MapGet("/trips/{tripId}",
    async (string tripId) =>
    {
        var trip = await FindTrip(tripId);

        if (trip.Equals(ActorRefs.Nobody))
            return Results.NotFound();

        var state = await trip.Ask<TripState>(
            new GetTripState(),
            timeout
        );

        return Results.Ok(state);
    });

app.Run();