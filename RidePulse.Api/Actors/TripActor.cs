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

    // مشخصات راننده‌ای که منتظر پاسخ او هستیم
    private string? _pendingDriverId;
    private IActorRef? _pendingDriver;

    public TripActor(
        string tripId,
        double latitude,
        double longitude)
    {
        // مقداردهی اولیه وضعیت سفر
        _state = new TripState(
            tripId,
            TripStatus.Requested,
            latitude,
            longitude,
            null
        );

        // شروع فرایند تخصیص سفر
        Receive<DispatchToDriver>(message =>
        {
            if (_state.Status != TripStatus.Requested)
                return;

            _state = _state with
            {
                Status = TripStatus.Dispatching
            };

            // نگهداری مشخصات راننده پیشنهادی
            _pendingDriverId = message.DriverId;
            _pendingDriver = message.Driver;

            // ارسال پیشنهاد به اکتور راننده
            message.Driver.Tell(
                new TripOffer(_state.TripId),
                Self
            );
        });

        // دریافت پاسخ مثبت راننده
        Receive<TripAccepted>(message =>
        {
            // اعتبارسنجی پاسخ دریافتی
            if (_state.Status != TripStatus.Dispatching ||
                message.TripId != _state.TripId ||
                message.DriverId != _pendingDriverId ||
                !Sender.Equals(_pendingDriver))
                return;

            // ثبت تخصیص موفق
            _state = _state with
            {
                Status = TripStatus.Assigned,
                DriverId = message.DriverId
            };

            _pendingDriverId = null;
            _pendingDriver = null;
        });

        // دریافت پاسخ منفی راننده
        Receive<TripRejected>(message =>
        {
            if (_state.Status != TripStatus.Dispatching ||
                message.TripId != _state.TripId ||
                message.DriverId != _pendingDriverId ||
                !Sender.Equals(_pendingDriver))
                return;

            // بازگرداندن سفر به وضعیت اولیه
            _state = _state with
            {
                Status = TripStatus.Requested
            };

            _pendingDriverId = null;
            _pendingDriver = null;
        });

        // دریافت وضعیت فعلی سفر
        Receive<GetTripState>(_ =>
        {
            Sender.Tell(_state);
        });
    }
}