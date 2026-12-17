using Akka.Actor;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

// این تست‌ها تصمیم سفر را در برابر تأخیر، گم‌شدن پیام و پاسخ نامعتبر بررسی می‌کنند.
public class TripCoordinationTests : DispatchTestKit
{
    // در مسیر عادی، سفر و راننده باید روی شناسه سفر و شناسه تلاش به توافق برسند.
    [Fact]
    public void Normal_dispatch_assigns_the_trip_and_driver_to_the_same_attempt()
    {
        // دو اکتور واقعی می‌سازیم تا همه پیام‌های رزرو و تأیید بین خودشان ردوبدل شود.
        var driver = OnlineDriver("101");
        var trip = NewTrip("1001");

        // تست فقط پیشنهاد اولیه را آغاز می‌کند و در تأیید دخالت ندارد.
        trip.Tell(new DispatchToDriver("101", driver), TestActor);

        // ارسال پیام منتظر پایان تخصیص نمی‌ماند. تا پایان مهلت، وضعیت هر دو طرف را دوباره می‌خوانیم.
        AwaitAssert(() =>
        {
            var state = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, state.Status);
            Assert.Equal("101", state.DriverId);

            // مشغول بودن راننده به‌تنهایی کافی نیست. ممکن است برای سفر دیگری مشغول باشد.
            var driverState = ReadDriver(driver);
            Assert.Equal(DriverStatus.Busy, driverState.Status);
            Assert.Equal(state.TripId, driverState.CurrentTripId);
            Assert.Equal(state.DispatchAttemptId, driverState.CurrentDispatchAttemptId);
        }, Wait);
    }

    // پاسخ دیررس راننده اول نباید تخصیص قطعی راننده دوم را تغییر دهد.
    [Fact]
    public void Offer_timeout_and_late_reservation_cannot_assign_trip_to_two_drivers()
    {
        // دو راننده آزادند. برای کنترل ترتیب تحویل پیام‌ها، یک پروب بین سفر و راننده اول می‌گذاریم.
        var first = OnlineDriver("101");
        var second = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001", TimeSpan.FromSeconds(1));

        // پروب نقش شبکه را دارد؛ پاسخ واقعی راننده اول را نگه می‌داریم.
        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        var offer = relay.ExpectMsg<TripOffer>();
        relay.Send(first, offer);
        // پاسخ را نگه می‌داریم تا تایمر سفر پیش از دریافت آن فعال شود.
        var delayedReservation = relay.ExpectMsg<TripReserved>();

        // سفر فقط پیشنهاد داده بود و هنوز Confirm نفرستاده است.
        var cancel = relay.ExpectMsg<CancelReservation>(Wait);
        Assert.Equal(offer.DispatchAttemptId, cancel.DispatchAttemptId);
        // حتی اگر لغو نیز دیر برسد، راننده اول فقط Reserved است.
        Assert.Equal(DriverStatus.Reserved, ReadDriver(first).Status);

        // سفر پیش از ارسال تأیید می‌تواند بدون انتظار برای پاسخ لغو، به حالت اولیه برگردد.
        AwaitAssert(() => Assert.Equal(TripStatus.Requested, ReadTrip(trip).Status), Wait);

        // درخواست جدید را خود تست می‌فرستد. انتخاب راننده بعدی در این نسخه خودکار نیست.
        trip.Tell(new DispatchToDriver("102", second), TestActor);

        AwaitAssert(() => Assert.Equal(TripStatus.Assigned, ReadTrip(trip).Status), Wait);
        // حالا پاسخ قدیمی را پس از قطعی شدن سفر با راننده دوم تحویل می‌دهیم.
        relay.Send(trip, delayedReservation);
        // این پرس‌وجو از همان فرستنده است؛ پس پاسخ دیررس پیش از آن پردازش می‌شود.
        relay.Send(trip, new GetTripState());
        var final = relay.ExpectMsg<TripState>();

        // شناسه تلاش باید عوض شده باشد و فقط راننده دوم مشغول باشد.
        Assert.Equal("102", final.DriverId);
        Assert.NotEqual<Guid?>(offer.DispatchAttemptId, final.DispatchAttemptId);
        Assert.Equal(DriverStatus.Reserved, ReadDriver(first).Status);
        Assert.Equal(DriverStatus.Busy, ReadDriver(second).Status);

        // با تحویل لغو معوق، راننده اول هم باید دوباره آزاد شود.
        relay.Send(first, cancel);
        relay.ExpectMsg<ReservationCancelled>();
        Assert.Equal(DriverStatus.Available, ReadDriver(first).Status);
    }

    // هر دو حالت گم‌شدن پیام باید با تکرار همان تلاش روی راننده اول حل شوند.
    [Theory]
    // مقدار درست یعنی راننده تأیید را پردازش کرده ولی پاسخ به سفر نرسیده است.
    [InlineData(true)]
    // مقدار نادرست یعنی خود درخواست تأیید به راننده نرسیده است.
    [InlineData(false)]
    public void Lost_confirmation_or_ack_retries_the_same_attempt_without_redispatch(bool loseAck)
    {
        // فاصله تکرار را کوتاه می‌کنیم و مسیر راننده اول را از پروب عبور می‌دهیم.
        var first = OnlineDriver("101");
        var second = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001", confirmationRetry: TimeSpan.FromSeconds(1));

        // پیشنهاد و پاسخ رزرو را عبور می‌دهیم تا سفر وارد مرحله تأیید شود.
        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        var offer = relay.ExpectMsg<TripOffer>();
        relay.Send(first, offer);
        relay.Send(trip, relay.ExpectMsg<TripReserved>());

        // شناسه تأیید باید همان شناسه‌ای باشد که راننده رزرو کرده است.
        var confirm = relay.ExpectMsg<ConfirmAssignment>();
        Assert.Equal(offer.DispatchAttemptId, confirm.DispatchAttemptId);

        // فقط در حالت گم‌شدن پاسخ، راننده پیش از تکرار پیام مشغول شده است.
        if (loseAck)
        {
            relay.Send(first, confirm);
            relay.ExpectMsg<AssignmentConfirmed>(); // پاسخ عمداً به سفر منتقل نمی‌شود.
            Assert.Equal(DriverStatus.Busy, ReadDriver(first).Status);
        }
        // در حالت دیگر، اولین درخواست Confirm عمداً منتقل نمی‌شود.

        // تا نتیجه نامعلوم است، درخواست تخصیص به راننده دوم باید بی‌اثر بماند.
        trip.Tell(new DispatchToDriver("102", second), TestActor);
        Assert.Equal(TripStatus.Confirming, ReadTrip(trip).Status);
        Assert.Equal(DriverStatus.Available, ReadDriver(second).Status);

        // برابری دو پیام نشان می‌دهد سفر برای تکرار تأیید شناسه تازه نساخته است.
        var retry = relay.ExpectMsg<ConfirmAssignment>(Wait);
        Assert.Equal(confirm, retry);
        // این بار درخواست و پاسخ را کامل عبور می‌دهیم.
        relay.Send(first, retry);
        relay.Send(trip, relay.ExpectMsg<AssignmentConfirmed>());

        // سفر باید همان تلاش اولیه را با راننده اول قطعی کند.
        AwaitAssert(() =>
        {
            var final = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, final.Status);
            Assert.Equal("101", final.DriverId);
            Assert.Equal<Guid?>(confirm.DispatchAttemptId, final.DispatchAttemptId);
        }, Wait);

        // وضعیت واقعی هر دو راننده را مستقل از گزارش سفر بررسی می‌کنیم.
        Assert.Equal(DriverStatus.Busy, ReadDriver(first).Status);
        Assert.Equal(DriverStatus.Available, ReadDriver(second).Status);
    }

    // سفر فقط پس از دریافت خبر انقضا اجازه دارد به راننده بعدی پیشنهاد بدهد.
    [Fact]
    public void Expiry_during_confirmation_allows_a_new_dispatch_only_after_definitive_response()
    {
        // مهلت رزرو راننده اول را کوتاه می‌کنیم تا پیش از تکرار عادی تأیید منقضی شود.
        var driver = OnlineDriver("101", TimeSpan.FromSeconds(1));
        var other = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001");

        // پروب پیام رزرو را عبور می‌دهد و اولین تأیید را نگه می‌دارد.
        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        relay.Send(driver, relay.ExpectMsg<TripOffer>());
        relay.Send(trip, relay.ExpectMsg<TripReserved>());
        relay.ExpectMsg<ConfirmAssignment>(); // درخواست را عمداً به راننده نمی‌رسانیم.

        // راننده آزاد شده اما سفر هنوز خبر ندارد و باید در حالت انتظار تأیید بماند.
        var expired = relay.ExpectMsg<ReservationExpired>(Wait);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
        Assert.Equal(TripStatus.Confirming, ReadTrip(trip).Status);

        // با رسیدن پیام انقضا، سفر مجاز به پذیرش درخواست جدید می‌شود.
        relay.Send(trip, expired);
        AwaitAssert(() => Assert.Equal(TripStatus.Requested, ReadTrip(trip).Status), Wait);

        // اکنون راننده دوم باید بتواند همین سفر را بگیرد.
        trip.Tell(new DispatchToDriver("102", other), TestActor);
        AwaitAssert(() =>
        {
            var state = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, state.Status);
            Assert.Equal("102", state.DriverId);
        }, Wait);
    }

    // سفر باید هم فرستنده و هم شناسه تلاش را پیش از پذیرش پاسخ بررسی کند.
    [Fact]
    public void Trip_ignores_reservation_and_confirmation_from_wrong_attempt_or_sender()
    {
        // دو پروب آدرس متفاوت دارند و می‌توانند پیام‌هایی با محتوای یکسان بفرستند.
        var driver = CreateTestProbe();
        var stranger = CreateTestProbe();
        var trip = NewTrip("1001");

        // شناسه واقعی تلاش را از پیشنهاد می‌خوانیم تا فقط یک عامل را در هر گام تغییر دهیم.
        trip.Tell(new DispatchToDriver("101", driver.Ref), TestActor);
        var offer = driver.ExpectMsg<TripOffer>();
        var reserved = new TripReserved("1001", "101", offer.DispatchAttemptId);

        // پیام درست از آدرس اشتباه نباید سفر را وارد مرحله تأیید کند.
        stranger.Send(trip, reserved);
        stranger.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Dispatching, stranger.ExpectMsg<TripState>().Status);

        // این بار آدرس درست است ولی شناسه تلاش را عوض می‌کنیم.
        driver.Send(trip, reserved with { DispatchAttemptId = Guid.NewGuid() });
        driver.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Dispatching, driver.ExpectMsg<TripState>().Status);

        // فقط پاسخ معتبر باید باعث ارسال درخواست تأیید شود.
        driver.Send(trip, reserved);
        driver.ExpectMsg<ConfirmAssignment>();

        // حتی پس از رزرو، فرستنده دیگر نمی‌تواند تخصیص را قطعی کند.
        var confirmed = new AssignmentConfirmed("1001", "101", offer.DispatchAttemptId);
        stranger.Send(trip, confirmed);
        stranger.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Confirming, stranger.ExpectMsg<TripState>().Status);

        // همان پاسخ از راننده منتخب باید سفر را به وضعیت تخصیص‌یافته ببرد.
        driver.Send(trip, confirmed);
        AwaitAssert(() => Assert.Equal(TripStatus.Assigned, ReadTrip(trip).Status), Wait);
    }
}
