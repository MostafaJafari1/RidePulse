using Akka.Actor;
using Akka.TestKit.Xunit2;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

// هر تست سیستم اکتور مستقل دارد و وضعیت را فقط با ارسال پیام می‌خواند.
public abstract class DispatchTestKit : TestKit
{
    // این مهلت برای انتظار تست است و زمان انقضای رزرو را تعیین نمی‌کند.
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    // راننده واقعی را می‌سازیم و قبل از تحویل به تست، آزاد بودنش را بررسی می‌کنیم.
    protected IActorRef OnlineDriver(string id, TimeSpan? duration = null)
    {
        var reservationDuration = duration ?? TimeSpan.FromSeconds(20);
        var driver = Sys.ActorOf(Props.Create(() => new DriverActor(id, reservationDuration)));

        // فرستنده هر دو پیام یکی است تا درخواست وضعیت بعد از آنلاین شدن پردازش شود.
        driver.Tell(new GoOnline(), TestActor);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
        return driver;
    }

    // زمان انتظار پیشنهاد و فاصله تکرار تأیید را می‌توان برای هر سناریو جدا تنظیم کرد.
    protected IActorRef NewTrip(string id, TimeSpan? timeout = null, TimeSpan? confirmationRetry = null)
    {
        var dispatch = timeout ?? TimeSpan.FromSeconds(10);
        var retry = confirmationRetry ?? TimeSpan.FromSeconds(2);
        return Sys.ActorOf(Props.Create(() => new TripActor(id, 35.75, 51.40, dispatch, retry)));
    }

    // وضعیت راننده را از طریق پیام می‌خوانیم تا تست به فیلدهای خصوصی وابسته نباشد.
    protected DriverState ReadDriver(IActorRef driver)
    {
        driver.Tell(new GetDriverState(), TestActor);
        return ExpectMsg<DriverState>(Wait);
    }

    // پاسخ سفر به اکتور تست می‌رسد و در صورت نوع اشتباه یا پایان مهلت، تست شکست می‌خورد.
    protected TripState ReadTrip(IActorRef trip)
    {
        trip.Tell(new GetTripState(), TestActor);
        return ExpectMsg<TripState>(Wait);
    }
}
