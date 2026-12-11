using Akka.Actor;

namespace RidePulse.Api.Actors;

public enum DriverStatus
{
    Offline,
    Available,
    Busy
}

public record DriverState(
    string DriverId,
    DriverStatus Status,
    double Latitude,
    double Longitude,
    string? CurrentTripId = null,
    Guid? CurrentDispatchAttemptId = null
);

public record GoOnline;
public record GoOffline;
public record GetDriverState;

public record UpdateLocation(
    double Latitude,
    double Longitude
);

public class DriverActor : ReceiveActor, IWithTimers
{
    private DriverState _state;

    // پیام داخلی برای ارسال پاسخ با تأخیر
    private record SendDelayedAcceptance(
        TripAccepted Response,
        IActorRef ReplyTo
    );

    // مدت زمان تأخیر آزمایشی
    private static readonly TimeSpan ResponseDelay =
        TimeSpan.FromSeconds(15);

    // مدیریت تایمرهای اکتور
    public ITimerScheduler Timers { get; set; } = null!;

    public DriverActor(string driverId)
    {
        // مقداردهی اولیه وضعیت راننده
        _state = new DriverState(
            driverId,
            DriverStatus.Offline,
            0,
            0
        );

        SwitchBehavior(Offline);
    }

    // ========================================
    // مدیریت متمرکز تغییر رفتار
    // ========================================

    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            Common();
            behavior();
        });
    }

    // ========================================
    // رفتار راننده آفلاین
    // ========================================

    private void Offline()
    {
        Receive<GoOnline>(_ =>
        {
            _state = _state with
            {
                Status = DriverStatus.Available
            };

            SwitchBehavior(Available);
        });

        Receive<TripOffer>(message =>
        {
            RejectTrip(message, "Driver is offline");
        });

        Receive<GoOffline>(_ => { });
    }

    // ========================================
    // رفتار راننده آماده پذیرش سفر
    // ========================================

    private void Available()
    {
        Receive<GoOffline>(_ =>
        {
            _state = _state with
            {
                Status = DriverStatus.Offline
            };

            SwitchBehavior(Offline);
        });

        Receive<TripOffer>(message =>
        {
            // ثبت سفر و شناسه تلاش تخصیص
            _state = _state with
            {
                Status = DriverStatus.Busy,
                CurrentTripId = message.TripId,
                CurrentDispatchAttemptId =
                    message.DispatchAttemptId
            };

            // تغییر رفتار راننده
            SwitchBehavior(Busy);

            // ارسال پاسخ مثبت با همان شناسه تلاش
            AcceptTrip(message);
        });

        Receive<GoOnline>(_ => { });
    }

    // ========================================
    // رفتار راننده مشغول سفر
    // ========================================

    private void Busy()
    {
        Receive<TripOffer>(message =>
        {
            // رد پیشنهاد جدید
            RejectTrip(message, "Driver is busy");
        });

        Receive<GoOnline>(_ => { });

        Receive<GoOffline>(_ => { });
    }

    // ========================================
    // ثبت Handlerهای مشترک
    // ========================================

    private void Common()
    {
        Receive<UpdateLocation>(message =>
        {
            _state = _state with
            {
                Latitude = message.Latitude,
                Longitude = message.Longitude
            };
        });

        Receive<GetDriverState>(_ =>
        {
            Sender.Tell(_state);
        });

        // ارسال پاسخ زمان‌بندی‌شده به اکتور سفر
        Receive<SendDelayedAcceptance>(message =>
        {
            message.ReplyTo.Tell(
                message.Response,
                Self
            );
        });
    }

    // ========================================
    // ارسال پاسخ مثبت به اکتور سفر
    // ========================================

    private void AcceptTrip(TripOffer message)
    {
        // ایجاد پاسخ پذیرش سفر
        var response = new TripAccepted(
            message.TripId,
            _state.DriverId,
            message.DispatchAttemptId
        );

        // ذخیره مرجع اکتور درخواست‌کننده
        var replyTo = Sender;

        // فقط راننده 101 با تأخیر پاسخ می‌دهد
        if (_state.DriverId == "101")
        {
            Timers.StartSingleTimer(
                message.DispatchAttemptId,
                new SendDelayedAcceptance(
                    response,
                    replyTo
                ),
                ResponseDelay
            );

            return;
        }

        // سایر رانندگان بلافاصله پاسخ می‌دهند
        replyTo.Tell(response, Self);
    }

    // ========================================
    // ارسال پاسخ منفی به اکتور سفر
    // ========================================

    private void RejectTrip(
        TripOffer message,
        string reason)
    {
        Sender.Tell(new TripRejected(
            message.TripId,
            _state.DriverId,
            message.DispatchAttemptId,
            reason
        ));
    }
}