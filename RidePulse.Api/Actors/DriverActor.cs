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
    string? CurrentTripId = null
);

public record GoOnline;
public record GoOffline;
public record GetDriverState;

public record UpdateLocation(
    double Latitude,
    double Longitude
);

public class DriverActor : ReceiveActor
{
    private DriverState _state;

    public DriverActor(string driverId)
    {
        // مقداردهی اولیه وضعیت راننده
        _state = new DriverState(
            driverId,
            DriverStatus.Offline,
            0,
            0
        );

        // تنظیم رفتار اولیه
        SwitchBehavior(Offline);
    }

    // ========================================
    // مدیریت متمرکز تغییر رفتار اکتور
    // ========================================

    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            // ثبت رفتارهای مشترک
            Common();

            // ثبت رفتارهای اختصاصی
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
            // ثبت سفر جاری
            _state = _state with
            {
                Status = DriverStatus.Busy,
                CurrentTripId = message.TripId
            };

            // تغییر رفتار راننده
            SwitchBehavior(Busy);

            // اعلام پذیرش به اکتور سفر
            Sender.Tell(new TripAccepted(
                message.TripId,
                _state.DriverId
            ));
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
            RejectTrip(message, "Driver is busy");
        });

        Receive<GoOnline>(_ => { });

        Receive<GoOffline>(_ => { });
    }

    // ========================================
    // رفتارهای مشترک در تمام وضعیت‌ها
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
            reason
        ));
    }
}