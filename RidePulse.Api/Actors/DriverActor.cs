using Akka.Actor;

namespace RidePulse.Api.Actors;

public enum DriverStatus
{
    Offline,
    Available,
    Busy,
    Reserved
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
public record UpdateLocation(double Latitude, double Longitude);

public class DriverActor : ReceiveActor, IWithTimers
{
    private record ReservationTimeout(Guid DispatchAttemptId);

    private const string ReservationTimerKey = "reservation-timeout";
    private readonly TimeSpan _reservationDuration;

    private DriverState _state;
    private IActorRef? _reservationOwner;

    // تلاش‌های بسته‌شده نباید با دریافت مجدد پیام فعال شوند.
    // این تاریخچه فقط در حافظه و برای طول عمر همین نمونه اکتور است.
    private readonly HashSet<(string TripId, Guid AttemptId, IActorRef Owner)> _closedAttempts = new();

    public ITimerScheduler Timers { get; set; } = null!;

    public DriverActor(string driverId)
        : this(driverId, TimeSpan.FromSeconds(20))
    {
    }

    // امکان کوتاه‌کردن زمان رزرو در تست‌ها
    public DriverActor(string driverId, TimeSpan reservationDuration)
    {
        if (reservationDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(reservationDuration));

        _reservationDuration = reservationDuration;
        _state = new DriverState(driverId, DriverStatus.Offline, 0, 0);

        SwitchBehavior(Offline);
    }

    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            behavior();
            Common();
        });
    }

    private void Offline()
    {
        Receive<GoOnline>(_ =>
        {
            _state = _state with { Status = DriverStatus.Available };
            SwitchBehavior(Available);
        });

        Receive<TripOffer>(message => RejectOffer(message, "Driver is offline"));
        Receive<GoOffline>(_ => { });
    }

    private void Available()
    {
        Receive<GoOffline>(_ =>
        {
            _state = _state with { Status = DriverStatus.Offline };
            SwitchBehavior(Offline);
        });

        Receive<TripOffer>(message =>
        {
            if (_closedAttempts.Contains((message.TripId, message.DispatchAttemptId, Sender)))
            {
                RejectOffer(message, "Dispatch attempt is already closed");
                return;
            }

            // پذیرش اولیه فقط رزرو است، نه تخصیص قطعی.
            _reservationOwner = Sender;
            _state = _state with
            {
                Status = DriverStatus.Reserved,
                CurrentTripId = message.TripId,
                CurrentDispatchAttemptId = message.DispatchAttemptId
            };

            SwitchBehavior(Reserved);

            Timers.StartSingleTimer(
                ReservationTimerKey,
                new ReservationTimeout(message.DispatchAttemptId),
                _reservationDuration);

            ReplyReserved(message);
        });

        Receive<GoOnline>(_ => { });
    }

    private void Reserved()
    {
        Receive<TripOffer>(message =>
        {
            // پیشنهاد تکراری همان تلاش، رزرو جدید نمی‌سازد و مهلت را تمدید نمی‌کند.
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyReserved(message);
            else
                RejectOffer(message, "Driver is reserved");
        });

        Receive<ConfirmAssignment>(message =>
        {
            if (!MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
            {
                RejectConfirmation(message, "Reservation does not match");
                return;
            }

            Timers.Cancel(ReservationTimerKey);
            _state = _state with { Status = DriverStatus.Busy };
            SwitchBehavior(Busy);

            ReplyConfirmed(message.TripId, message.DispatchAttemptId);
        });

        Receive<CancelReservation>(message =>
        {
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReleaseReservation();
            else
                CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);

            Sender.Tell(new ReservationCancelled(
                message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
        });

        Receive<ReservationTimeout>(message =>
        {
            if (message.DispatchAttemptId != _state.CurrentDispatchAttemptId)
                return;

            var owner = _reservationOwner!;
            var tripId = _state.CurrentTripId!;

            ReleaseReservation();

            owner.Tell(new ReservationExpired(
                tripId, _state.DriverId, message.DispatchAttemptId), Self);
        });

        Receive<GoOnline>(_ => { });
        Receive<GoOffline>(_ => { });
    }

    private void Busy()
    {
        Receive<TripOffer>(message =>
        {
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
            else
                RejectOffer(message, "Driver is busy");
        });

        Receive<ConfirmAssignment>(message =>
        {
            // اگر ACK قبلی گم شده باشد، همان نتیجه را دوباره می‌فرستیم.
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
            else
                RejectConfirmation(message, "Driver is busy with another assignment");
        });

        Receive<CancelReservation>(message =>
        {
            // لغو رزرو حق ندارد یک تخصیص قطعی را آزاد کند.
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
            {
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
                return;
            }

            CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
            Sender.Tell(new ReservationCancelled(
                message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
        });

        Receive<GoOnline>(_ => { });
        Receive<GoOffline>(_ => { });
    }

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

        Receive<GetDriverState>(_ => Sender.Tell(_state, Self));

        // در Offline و Available رزروی برای تأیید وجود ندارد.
        Receive<ConfirmAssignment>(message =>
            RejectConfirmation(message, "Reservation is not active"));

        // لغو تکراری، یا لغوی که پیش از دریافت پیشنهاد رسیده است.
        Receive<CancelReservation>(message =>
        {
            CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
            Sender.Tell(new ReservationCancelled(
                message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
        });
    }

    private bool MatchesCurrentAssignment(string tripId, Guid attemptId)
    {
        return _state.CurrentTripId == tripId &&
               _state.CurrentDispatchAttemptId == attemptId &&
               Sender.Equals(_reservationOwner);
    }

    private void ReleaseReservation()
    {
        Timers.Cancel(ReservationTimerKey);

        CloseAttempt(_state.CurrentTripId!,
            _state.CurrentDispatchAttemptId!.Value, _reservationOwner!);

        _reservationOwner = null;
        _state = _state with
        {
            Status = DriverStatus.Available,
            CurrentTripId = null,
            CurrentDispatchAttemptId = null
        };

        SwitchBehavior(Available);
    }

    private void CloseAttempt(string tripId, Guid attemptId, IActorRef owner)
    {
        _closedAttempts.Add((tripId, attemptId, owner));
    }

    private void ReplyReserved(TripOffer message)
    {
        Sender.Tell(new TripReserved(
            message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
    }

    private void ReplyConfirmed(string tripId, Guid attemptId)
    {
        Sender.Tell(new AssignmentConfirmed(tripId, _state.DriverId, attemptId), Self);
    }

    private void RejectOffer(TripOffer message, string reason)
    {
        CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
        Sender.Tell(new TripRejected(
            message.TripId, _state.DriverId, message.DispatchAttemptId, reason), Self);
    }

    private void RejectConfirmation(ConfirmAssignment message, string reason)
    {
        CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
        Sender.Tell(new AssignmentRejected(
            message.TripId, _state.DriverId, message.DispatchAttemptId, reason), Self);
    }
}
