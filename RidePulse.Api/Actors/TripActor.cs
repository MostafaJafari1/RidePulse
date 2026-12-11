using Akka.Actor;

namespace RidePulse.Api.Actors;

public enum TripStatus
{
    Requested,
    Dispatching,
    Assigned,
    Completed,
    Cancelled
}

public record TripState(
    string TripId,
    TripStatus Status,
    double Latitude,
    double Longitude,
    string? DriverId
);

public record GetTripState;

public class TripActor : ReceiveActor
{
    private TripState _state;

    private string? _pendingDriverId;
    private IActorRef? _pendingDriver;

    public TripActor(
        string tripId,
        double latitude,
        double longitude)
    {
        _state = new TripState(
            tripId,
            TripStatus.Requested,
            latitude,
            longitude,
            null
        );

        SwitchBehavior(Requested);
    }

    // مدیریت متمرکز تغییر رفتار
    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            Common();
            behavior();
        });
    }

    // رفتار سفر ثبت‌شده
    private void Requested()
    {
        Receive<DispatchToDriver>(message =>
        {
            // نگهداری اطلاعات راننده پیشنهادی
            _pendingDriverId = message.DriverId;
            _pendingDriver = message.Driver;

            _state = _state with
            {
                Status = TripStatus.Dispatching
            };

            SwitchBehavior(Dispatching);

            // ارسال پیشنهاد سفر به اکتور راننده
            message.Driver.Tell(
                new TripOffer(_state.TripId),
                Self
            );
        });
    }

    // رفتار سفر در حال تخصیص
    private void Dispatching()
    {
        Receive<TripAccepted>(message =>
        {
            if (!IsValidResponse(
                message.TripId,
                message.DriverId))
                return;

            _state = _state with
            {
                Status = TripStatus.Assigned,
                DriverId = message.DriverId
            };

            ClearPendingDriver();

            SwitchBehavior(Assigned);
        });

        Receive<TripRejected>(message =>
        {
            if (!IsValidResponse(
                message.TripId,
                message.DriverId))
                return;

            _state = _state with
            {
                Status = TripStatus.Requested
            };

            ClearPendingDriver();

            SwitchBehavior(Requested);
        });

        // جلوگیری از تخصیص هم‌زمان
        Receive<DispatchToDriver>(_ => { });
    }

    // رفتار سفر تخصیص‌یافته
    private void Assigned()
    {
        // جلوگیری از تخصیص مجدد
        Receive<DispatchToDriver>(_ => { });
    }

    // ثبت Handlerهای مشترک
    private void Common()
    {
        Receive<GetTripState>(_ =>
        {
            Sender.Tell(_state);
        });
    }

    // اعتبارسنجی پاسخ راننده
    private bool IsValidResponse(
        string tripId,
        string driverId)
    {
        return tripId == _state.TripId &&
               driverId == _pendingDriverId &&
               Sender.Equals(_pendingDriver);
    }

    // پاک کردن اطلاعات راننده پیشنهادی
    private void ClearPendingDriver()
    {
        _pendingDriverId = null;
        _pendingDriver = null;
    }
}