using Akka.Actor;
using Akka.TestKit.Xunit2;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

public class ActorCoordinationTests : TestKit
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public void Normal_dispatch_assigns_the_trip_and_driver_to_the_same_attempt()
    {
        var driver = OnlineDriver("101");
        var trip = NewTrip("1001");

        trip.Tell(new DispatchToDriver("101", driver), TestActor);

        AwaitAssert(() =>
        {
            var state = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, state.Status);
            Assert.Equal("101", state.DriverId);

            var driverState = ReadDriver(driver);
            Assert.Equal(DriverStatus.Busy, driverState.Status);
            Assert.Equal(state.TripId, driverState.CurrentTripId);
            Assert.Equal(state.DispatchAttemptId, driverState.CurrentDispatchAttemptId);
        }, Wait);
    }

    [Fact]
    public void Reservation_is_exclusive_and_duplicate_or_stale_messages_are_safe()
    {
        var driver = OnlineDriver("101");
        var first = CreateTestProbe();
        var second = CreateTestProbe();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var offer = new TripOffer("1001", a);

        first.Send(driver, offer);
        first.ExpectMsg<TripReserved>();
        first.Send(driver, offer);
        first.ExpectMsg<TripReserved>();
        Assert.Equal(DriverStatus.Reserved, ReadDriver(driver).Status);

        // راننده هم‌زمان نمی‌تواند برای سفر دوم رزرو شود.
        second.Send(driver, new TripOffer("1002", b));
        second.ExpectMsg<TripRejected>();

        // حتی با شناسه درست، فرستنده متفاوت حق تأیید ندارد.
        second.Send(driver, new ConfirmAssignment("1001", a));
        second.ExpectMsg<AssignmentRejected>();

        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();
        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();

        // تلاش بسته‌شده دوباره فعال نمی‌شود.
        first.Send(driver, offer);
        first.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        var c = Guid.NewGuid();
        second.Send(driver, new TripOffer("1002", c));
        second.ExpectMsg<TripReserved>();

        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();
        Assert.Equal<Guid?>(c, ReadDriver(driver).CurrentDispatchAttemptId);

        var confirm = new ConfirmAssignment("1002", c);
        second.Send(driver, confirm);
        second.ExpectMsg<AssignmentConfirmed>();
        second.Send(driver, confirm);
        second.ExpectMsg<AssignmentConfirmed>();

        // یک CancelReservation قدیمی نباید راننده Busy را آزاد کند.
        second.Send(driver, new CancelReservation("1002", c));
        second.ExpectMsg<AssignmentConfirmed>();
        Assert.Equal(DriverStatus.Busy, ReadDriver(driver).Status);
    }

    [Fact]
    public void Reservation_expiry_releases_driver_and_rejects_late_confirmation()
    {
        var driver = OnlineDriver("101", TimeSpan.FromMilliseconds(500));
        var owner = CreateTestProbe();
        var attempt = Guid.NewGuid();
        var offer = new TripOffer("1001", attempt);

        owner.Send(driver, offer);
        owner.ExpectMsg<TripReserved>();

        var expired = owner.ExpectMsg<ReservationExpired>(Wait);
        Assert.Equal(attempt, expired.DispatchAttemptId);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        owner.Send(driver, new ConfirmAssignment("1001", attempt));
        owner.ExpectMsg<AssignmentRejected>();
        owner.Send(driver, offer);
        owner.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
    }

    [Fact]
    public void Offer_timeout_and_late_reservation_cannot_assign_trip_to_two_drivers()
    {
        var first = OnlineDriver("101");
        var second = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001", TimeSpan.FromSeconds(1));

        // پروب نقش شبکه را دارد؛ پاسخ واقعی راننده اول را نگه می‌داریم.
        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        var offer = relay.ExpectMsg<TripOffer>();
        relay.Send(first, offer);
        var delayedReservation = relay.ExpectMsg<TripReserved>();

        // سفر فقط پیشنهاد داده بود و هنوز Confirm نفرستاده است.
        var cancel = relay.ExpectMsg<CancelReservation>(Wait);
        Assert.Equal(offer.DispatchAttemptId, cancel.DispatchAttemptId);
        // حتی اگر لغو نیز دیر برسد، راننده اول فقط Reserved است.
        Assert.Equal(DriverStatus.Reserved, ReadDriver(first).Status);

        AwaitAssert(() => Assert.Equal(TripStatus.Requested, ReadTrip(trip).Status), Wait);

        trip.Tell(new DispatchToDriver("102", second), TestActor);

        AwaitAssert(() => Assert.Equal(TripStatus.Assigned, ReadTrip(trip).Status), Wait);
        relay.Send(trip, delayedReservation);
        // این پرس‌وجو از همان فرستنده است؛ پس پاسخ دیررس پیش از آن پردازش می‌شود.
        relay.Send(trip, new GetTripState());
        var final = relay.ExpectMsg<TripState>();

        Assert.Equal("102", final.DriverId);
        Assert.NotEqual<Guid?>(offer.DispatchAttemptId, final.DispatchAttemptId);
        Assert.Equal(DriverStatus.Reserved, ReadDriver(first).Status);
        Assert.Equal(DriverStatus.Busy, ReadDriver(second).Status);

        relay.Send(first, cancel);
        relay.ExpectMsg<ReservationCancelled>();
        Assert.Equal(DriverStatus.Available, ReadDriver(first).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lost_confirmation_or_ack_retries_the_same_attempt_without_redispatch(bool loseAck)
    {
        var first = OnlineDriver("101");
        var second = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001", confirmationRetry: TimeSpan.FromSeconds(1));

        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        var offer = relay.ExpectMsg<TripOffer>();
        relay.Send(first, offer);
        relay.Send(trip, relay.ExpectMsg<TripReserved>());

        var confirm = relay.ExpectMsg<ConfirmAssignment>();
        Assert.Equal(offer.DispatchAttemptId, confirm.DispatchAttemptId);

        if (loseAck)
        {
            relay.Send(first, confirm);
            relay.ExpectMsg<AssignmentConfirmed>(); // پاسخ عمداً به سفر منتقل نمی‌شود.
            Assert.Equal(DriverStatus.Busy, ReadDriver(first).Status);
        }
        // در حالت دیگر، اولین درخواست Confirm عمداً منتقل نمی‌شود.

        trip.Tell(new DispatchToDriver("102", second), TestActor);
        Assert.Equal(TripStatus.Confirming, ReadTrip(trip).Status);
        Assert.Equal(DriverStatus.Available, ReadDriver(second).Status);

        var retry = relay.ExpectMsg<ConfirmAssignment>(Wait);
        Assert.Equal(confirm, retry);
        relay.Send(first, retry);
        relay.Send(trip, relay.ExpectMsg<AssignmentConfirmed>());

        AwaitAssert(() =>
        {
            var final = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, final.Status);
            Assert.Equal("101", final.DriverId);
            Assert.Equal<Guid?>(confirm.DispatchAttemptId, final.DispatchAttemptId);
        }, Wait);

        Assert.Equal(DriverStatus.Busy, ReadDriver(first).Status);
        Assert.Equal(DriverStatus.Available, ReadDriver(second).Status);
    }

    [Fact]
    public void Expiry_during_confirmation_allows_a_new_dispatch_only_after_definitive_response()
    {
        var driver = OnlineDriver("101", TimeSpan.FromSeconds(1));
        var other = OnlineDriver("102");
        var relay = CreateTestProbe();
        var trip = NewTrip("1001");

        trip.Tell(new DispatchToDriver("101", relay.Ref), TestActor);
        relay.Send(driver, relay.ExpectMsg<TripOffer>());
        relay.Send(trip, relay.ExpectMsg<TripReserved>());
        relay.ExpectMsg<ConfirmAssignment>(); // درخواست را عمداً به راننده نمی‌رسانیم.

        var expired = relay.ExpectMsg<ReservationExpired>(Wait);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
        Assert.Equal(TripStatus.Confirming, ReadTrip(trip).Status);

        relay.Send(trip, expired);
        AwaitAssert(() => Assert.Equal(TripStatus.Requested, ReadTrip(trip).Status), Wait);

        trip.Tell(new DispatchToDriver("102", other), TestActor);
        AwaitAssert(() =>
        {
            var state = ReadTrip(trip);
            Assert.Equal(TripStatus.Assigned, state.Status);
            Assert.Equal("102", state.DriverId);
        }, Wait);
    }

    [Fact]
    public void Trip_ignores_reservation_and_confirmation_from_wrong_attempt_or_sender()
    {
        var driver = CreateTestProbe();
        var stranger = CreateTestProbe();
        var trip = NewTrip("1001");

        trip.Tell(new DispatchToDriver("101", driver.Ref), TestActor);
        var offer = driver.ExpectMsg<TripOffer>();
        var reserved = new TripReserved("1001", "101", offer.DispatchAttemptId);

        stranger.Send(trip, reserved);
        stranger.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Dispatching, stranger.ExpectMsg<TripState>().Status);

        driver.Send(trip, reserved with { DispatchAttemptId = Guid.NewGuid() });
        driver.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Dispatching, driver.ExpectMsg<TripState>().Status);

        driver.Send(trip, reserved);
        driver.ExpectMsg<ConfirmAssignment>();

        var confirmed = new AssignmentConfirmed("1001", "101", offer.DispatchAttemptId);
        stranger.Send(trip, confirmed);
        stranger.Send(trip, new GetTripState());
        Assert.Equal(TripStatus.Confirming, stranger.ExpectMsg<TripState>().Status);

        driver.Send(trip, confirmed);
        AwaitAssert(() => Assert.Equal(TripStatus.Assigned, ReadTrip(trip).Status), Wait);
    }

    private IActorRef OnlineDriver(string id, TimeSpan? duration = null)
    {
        var reservationDuration = duration ?? TimeSpan.FromSeconds(20);
        var driver = Sys.ActorOf(Props.Create(() => new DriverActor(id, reservationDuration)));

        driver.Tell(new GoOnline(), TestActor);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
        return driver;
    }

    private IActorRef NewTrip(string id, TimeSpan? timeout = null, TimeSpan? confirmationRetry = null)
    {
        var dispatch = timeout ?? TimeSpan.FromSeconds(10);
        var retry = confirmationRetry ?? TimeSpan.FromSeconds(2);
        return Sys.ActorOf(Props.Create(() => new TripActor(id, 35.75, 51.40, dispatch, retry)));
    }

    private DriverState ReadDriver(IActorRef driver)
    {
        driver.Tell(new GetDriverState(), TestActor);
        return ExpectMsg<DriverState>(Wait);
    }

    private TripState ReadTrip(IActorRef trip)
    {
        trip.Tell(new GetTripState(), TestActor);
        return ExpectMsg<TripState>(Wait);
    }
}
