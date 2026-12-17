using Akka.Actor;

namespace RidePulse.Api.Actors;

// هر دو گروه مسیرها از همین دو مدیر استفاده می‌کنند تا برای هر شناسه یک اکتور داشته باشیم.
internal sealed class ActorDirectory(ActorSystem system)
{
    // مدیر رانندگان مرجع فرزندان را بر اساس شناسه راننده پیدا می‌کند.
    private readonly IActorRef _drivers = system.ActorOf(Props.Create<DriverManagerActor>(), "drivers");
    // مدیر سفرها ایجاد سفر را از جست‌وجوی سفر موجود جدا می‌کند.
    private readonly IActorRef _trips = system.ActorOf(Props.Create<TripManagerActor>(), "trips");

    // این مهلت فقط برای پاسخ به درخواست وب است و روی زمان رزرو اثری ندارد.
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(5);

    // اگر راننده هنوز اکتور نداشته باشد، مدیر آن را در وضعیت آفلاین می‌سازد.
    public Task<IActorRef> GetDriverAsync(string id) =>
        _drivers.Ask<IActorRef>(new GetOrCreateDriver(id), AskTimeout);

    // مدیر برای شناسه تکراری همان مرجع قبلی را بازمی‌گرداند.
    public Task<IActorRef> CreateTripAsync(CreateTrip request) =>
        _trips.Ask<IActorRef>(request, AskTimeout);

    // نبود سفر را به مقدار تهی تبدیل می‌کنیم تا مسیر وب پاسخ ۴۰۴ بدهد.
    public async Task<IActorRef?> FindTripAsync(string id)
    {
        var trip = await _trips.Ask<IActorRef>(new GetTrip(id), AskTimeout);
        return trip.Equals(ActorRefs.Nobody) ? null : trip;
    }

    // برای خواندن وضعیت، پاسخ خود راننده را با مهلت محدود می‌گیریم.
    public Task<DriverState> ReadDriverAsync(IActorRef driver) =>
        driver.Ask<DriverState>(new GetDriverState(), AskTimeout);

    // وضعیت فعلی را می‌خوانیم و منتظر اتمام فرایند تخصیص نمی‌مانیم.
    public Task<TripState> ReadTripAsync(IActorRef trip) =>
        trip.Ask<TripState>(new GetTripState(), AskTimeout);
}
