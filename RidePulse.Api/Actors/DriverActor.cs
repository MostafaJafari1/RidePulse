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

        // آنلاین شدن راننده
        Receive<GoOnline>(_ =>
        {
            if (_state.Status == DriverStatus.Offline)
            {
                _state = _state with
                {
                    Status = DriverStatus.Available
                };
            }
        });

        // آفلاین شدن راننده
        Receive<GoOffline>(_ =>
        {
            if (_state.Status == DriverStatus.Available)
            {
                _state = _state with
                {
                    Status = DriverStatus.Offline
                };
            }
        });

        // به‌روزرسانی موقعیت راننده
        Receive<UpdateLocation>(message =>
        {
            _state = _state with
            {
                Latitude = message.Latitude,
                Longitude = message.Longitude
            };
        });

        // دریافت پیشنهاد سفر
        Receive<TripOffer>(message =>
        {
            // بررسی امکان پذیرش سفر
            if (_state.Status != DriverStatus.Available)
            {
                Sender.Tell(new TripRejected(
                    message.TripId,
                    _state.DriverId,
                    "Driver is not available"
                ));

                return;
            }

            // تخصیص سفر و تغییر وضعیت راننده
            _state = _state with
            {
                Status = DriverStatus.Busy,
                CurrentTripId = message.TripId
            };

            // اعلام پذیرش به اکتور سفر
            Sender.Tell(new TripAccepted(
                message.TripId,
                _state.DriverId
            ));
        });

        // دریافت وضعیت فعلی راننده
        Receive<GetDriverState>(_ =>
        {
            Sender.Tell(_state);
        });
    }
}