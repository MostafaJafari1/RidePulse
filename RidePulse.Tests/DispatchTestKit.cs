using Akka.Actor;
using Akka.TestKit.Xunit2;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

// هر تست سیستم اکتور مستقل دارد و وضعیت را فقط با ارسال پیام می‌خواند.
public abstract class DispatchTestKit : TestKit
{
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    protected IActorRef OnlineDriver(string id, TimeSpan? duration = null)
    {
        var reservationDuration = duration ?? TimeSpan.FromSeconds(20);
        var driver = Sys.ActorOf(Props.Create(() => new DriverActor(id, reservationDuration)));

        driver.Tell(new GoOnline(), TestActor);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
        return driver;
    }

    protected IActorRef NewTrip(string id, TimeSpan? timeout = null, TimeSpan? confirmationRetry = null)
    {
        var dispatch = timeout ?? TimeSpan.FromSeconds(10);
        var retry = confirmationRetry ?? TimeSpan.FromSeconds(2);
        return Sys.ActorOf(Props.Create(() => new TripActor(id, 35.75, 51.40, dispatch, retry)));
    }

    protected DriverState ReadDriver(IActorRef driver)
    {
        driver.Tell(new GetDriverState(), TestActor);
        return ExpectMsg<DriverState>(Wait);
    }

    protected TripState ReadTrip(IActorRef trip)
    {
        trip.Tell(new GetTripState(), TestActor);
        return ExpectMsg<TripState>(Wait);
    }
}
