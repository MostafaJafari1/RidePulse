using Akka.Actor;

namespace RidePulse.Api.Actors;

// هر دو گروه مسیرها از همین دو مدیر استفاده می‌کنند تا برای هر شناسه یک اکتور داشته باشیم.
internal sealed class ActorDirectory(ActorSystem system)
{
    private readonly IActorRef _drivers = system.ActorOf(Props.Create<DriverManagerActor>(), "drivers");
    private readonly IActorRef _trips = system.ActorOf(Props.Create<TripManagerActor>(), "trips");

    // این مهلت فقط برای پاسخ به درخواست وب است و روی زمان رزرو اثری ندارد.
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(5);

    public Task<IActorRef> GetDriverAsync(string id) =>
        _drivers.Ask<IActorRef>(new GetOrCreateDriver(id), AskTimeout);

    public Task<IActorRef> CreateTripAsync(CreateTrip request) =>
        _trips.Ask<IActorRef>(request, AskTimeout);

    public async Task<IActorRef?> FindTripAsync(string id)
    {
        var trip = await _trips.Ask<IActorRef>(new GetTrip(id), AskTimeout);
        return trip.Equals(ActorRefs.Nobody) ? null : trip;
    }

    public Task<DriverState> ReadDriverAsync(IActorRef driver) =>
        driver.Ask<DriverState>(new GetDriverState(), AskTimeout);

    public Task<TripState> ReadTripAsync(IActorRef trip) =>
        trip.Ask<TripState>(new GetTripState(), AskTimeout);
}
