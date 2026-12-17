using Akka.Actor;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

public class DriverReservationTests : DispatchTestKit
{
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
    public void Cancellation_before_offer_closes_only_that_attempt()
    {
        var driver = OnlineDriver("101");
        var owner = CreateTestProbe();
        var attempt = Guid.NewGuid();

        owner.Send(driver, new CancelReservation("1001", attempt));
        owner.ExpectMsg<ReservationCancelled>();

        owner.Send(driver, new TripOffer("1001", attempt));
        owner.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        // لغو قبلی نباید تلاش جدید همان سفر را مسدود کند.
        var next = Guid.NewGuid();
        owner.Send(driver, new TripOffer("1001", next));
        Assert.Equal(next, owner.ExpectMsg<TripReserved>().DispatchAttemptId);
    }
}
