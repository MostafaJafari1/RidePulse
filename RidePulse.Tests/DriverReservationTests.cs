using Akka.Actor;
using RidePulse.Api.Actors;
using Xunit;

namespace RidePulse.Tests;

// در این تست‌ها پروب‌ها نقش سفرها را دارند تا تصمیم راننده را مستقل از اکتور سفر ببینیم.
public class DriverReservationTests : DispatchTestKit
{
    // رزرو انحصاری است و تکرار پیام یا رسیدن لغو قدیمی نباید مالک آن را تغییر دهد.
    [Fact]
    public void Reservation_is_exclusive_and_duplicate_or_stale_messages_are_safe()
    {
        // دو سفر را با فرستنده‌ها و شناسه‌های تلاش مستقل شبیه‌سازی می‌کنیم.
        var driver = OnlineDriver("101");
        var first = CreateTestProbe();
        var second = CreateTestProbe();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var offer = new TripOffer("1001", a);

        // سفر اول رزرو می‌گیرد و با تکرار همان پیشنهاد دوباره همان پاسخ را می‌گیرد.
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

        // تکرار لغو باید دوباره پاسخ موفق بدهد و رزرو را بسته نگه دارد.
        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();
        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();

        // تلاش بسته‌شده دوباره فعال نمی‌شود.
        first.Send(driver, offer);
        first.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        // سفر دوم با شناسه تازه دوباره تلاش می‌کند چون تلاش قبلی رد شده است.
        var c = Guid.NewGuid();
        second.Send(driver, new TripOffer("1002", c));
        second.ExpectMsg<TripReserved>();

        // لغو قدیمی سفر اول نباید شناسه رزرو جدید را پاک کند.
        first.Send(driver, new CancelReservation("1001", a));
        first.ExpectMsg<ReservationCancelled>();
        Assert.Equal<Guid?>(c, ReadDriver(driver).CurrentDispatchAttemptId);

        // تکرار تأیید باید همان نتیجه قطعی را برگرداند.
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

    // پس از انقضا، تأیید دیررس و پیشنهاد تکراری نباید راننده را دوباره درگیر کنند.
    [Fact]
    public void Reservation_expiry_releases_driver_and_rejects_late_confirmation()
    {
        // زمان رزرو را فقط برای این تست به نیم ثانیه کاهش می‌دهیم.
        var driver = OnlineDriver("101", TimeSpan.FromMilliseconds(500));
        var owner = CreateTestProbe();
        var attempt = Guid.NewGuid();
        var offer = new TripOffer("1001", attempt);

        // پیشنهاد را می‌فرستیم ولی عمداً تأیید نمی‌کنیم.
        owner.Send(driver, offer);
        owner.ExpectMsg<TripReserved>();

        // به‌جای مکث ثابت منتظر پیام انقضا می‌مانیم و شناسه تلاش را تطبیق می‌دهیم.
        var expired = owner.ExpectMsg<ReservationExpired>(Wait);
        Assert.Equal(attempt, expired.DispatchAttemptId);
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        // هر دو پیام به تلاش منقضی‌شده تعلق دارند و باید رد شوند.
        owner.Send(driver, new ConfirmAssignment("1001", attempt));
        owner.ExpectMsg<AssignmentRejected>();
        owner.Send(driver, offer);
        owner.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);
    }

    // لغو زودهنگام باید فقط همان تلاش را ببندد و راه تلاش بعدی را باز بگذارد.
    [Fact]
    public void Cancellation_before_offer_closes_only_that_attempt()
    {
        // یک فرستنده ثابت نگه می‌داریم تا تفاوت نتیجه فقط به شناسه تلاش مربوط باشد.
        var driver = OnlineDriver("101");
        var owner = CreateTestProbe();
        var attempt = Guid.NewGuid();

        // این بار ترتیب معمول را برعکس می‌کنیم و ابتدا لغو را تحویل می‌دهیم.
        owner.Send(driver, new CancelReservation("1001", attempt));
        owner.ExpectMsg<ReservationCancelled>();

        // پیشنهاد دیررس نباید راننده آزاد را رزرو کند.
        owner.Send(driver, new TripOffer("1001", attempt));
        owner.ExpectMsg<TripRejected>();
        Assert.Equal(DriverStatus.Available, ReadDriver(driver).Status);

        // لغو قبلی نباید تلاش جدید همان سفر را مسدود کند.
        var next = Guid.NewGuid();
        owner.Send(driver, new TripOffer("1001", next));
        Assert.Equal(next, owner.ExpectMsg<TripReserved>().DispatchAttemptId);
    }
}
