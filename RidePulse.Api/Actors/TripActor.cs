using Akka.Actor;

namespace RidePulse.Api.Actors;

public enum TripStatus
{
    Requested,
    Dispatching,
    Assigned,
    Completed,
    Cancelled,
    Confirming
}

public record TripState(
    string TripId,
    TripStatus Status,
    double Latitude,
    double Longitude,
    string? DriverId,
    Guid? DispatchAttemptId = null
);

public record GetTripState;

public class TripActor : ReceiveActor, IWithTimers
{
    private record DispatchTimeout(Guid DispatchAttemptId);
    private record ConfirmationTimeout(Guid DispatchAttemptId);

    private const string DispatchTimerKey = "dispatch-timeout";
    private const string ConfirmationTimerKey = "confirmation-timeout";

    private readonly TimeSpan _dispatchTimeout;
    private readonly TimeSpan _confirmationRetryInterval;

    private TripState _state;
    private string? _pendingDriverId;
    private IActorRef? _pendingDriver;

    public ITimerScheduler Timers { get; set; } = null!;

    public TripActor(string tripId, double latitude, double longitude)
        : this(tripId, latitude, longitude,
            TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2))
    {
    }

    // امکان تنظیم زمان‌بندی در تست‌ها
    public TripActor(string tripId, double latitude, double longitude,
        TimeSpan dispatchTimeout, TimeSpan confirmationRetryInterval)
    {
        if (dispatchTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(dispatchTimeout));
        if (confirmationRetryInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(confirmationRetryInterval));

        _dispatchTimeout = dispatchTimeout;
        _confirmationRetryInterval = confirmationRetryInterval;
        _state = new TripState(tripId, TripStatus.Requested, latitude, longitude, null);

        SwitchBehavior(Requested);
    }

    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            behavior();
            Common();
        });
    }

    private void Requested()
    {
        Receive<DispatchToDriver>(message =>
        {
            var attemptId = Guid.NewGuid();

            _pendingDriverId = message.DriverId;
            _pendingDriver = message.Driver;
            _state = _state with
            {
                Status = TripStatus.Dispatching,
                DispatchAttemptId = attemptId
            };

            SwitchBehavior(Dispatching);

            Timers.StartSingleTimer(
                DispatchTimerKey, new DispatchTimeout(attemptId), _dispatchTimeout);

            message.Driver.Tell(new TripOffer(_state.TripId, attemptId), Self);
        });
    }

    private void Dispatching()
    {
        Receive<TripReserved>(message =>
        {
            if (!IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                return;

            Timers.Cancel(DispatchTimerKey);

            // از این لحظه دیگر نباید با Timeout به راننده دیگری پیشنهاد بدهیم.
            _state = _state with { Status = TripStatus.Confirming };
            SwitchBehavior(Confirming);

            SendConfirmation();
        });

        Receive<TripRejected>(message =>
        {
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<ReservationExpired>(message =>
        {
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<DispatchTimeout>(message =>
        {
            if (message.DispatchAttemptId != _state.DispatchAttemptId)
                return;

            // هنوز ConfirmAssignment ارسال نشده است؛ لغو این رزرو ایمن است.
            _pendingDriver!.Tell(
                new CancelReservation(_state.TripId, message.DispatchAttemptId), Self);

            ReturnToRequested();
        });

        Receive<DispatchToDriver>(_ => { });
    }

    private void Confirming()
    {
        Receive<AssignmentConfirmed>(message =>
        {
            if (!IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                return;

            Timers.Cancel(ConfirmationTimerKey);

            _state = _state with
            {
                Status = TripStatus.Assigned,
                DriverId = message.DriverId
            };

            ClearPendingDriver();
            SwitchBehavior(Assigned);
        });

        Receive<AssignmentRejected>(message =>
        {
            // پاسخ قطعی راننده به Confirm، نه صرفاً سپری شدن زمان.
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<ReservationExpired>(message =>
        {
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<ConfirmationTimeout>(message =>
        {
            if (message.DispatchAttemptId != _state.DispatchAttemptId)
                return;

            // ممکن است راننده Busy شده باشد اما ACK گم شده باشد.
            // همان پیام با همان AttemptId دوباره ارسال می‌شود.
            SendConfirmation();
        });

        Receive<DispatchToDriver>(_ => { });
    }

    private void Assigned()
    {
        Receive<DispatchToDriver>(_ => { });
    }

    private void Common()
    {
        Receive<GetTripState>(_ => Sender.Tell(_state, Self));

        // پاسخ‌های قدیمی یا تکراری خارج از رفتار مرتبط اثری ندارند.
        Receive<TripReserved>(_ => { });
        Receive<TripRejected>(_ => { });
        Receive<AssignmentConfirmed>(_ => { });
        Receive<AssignmentRejected>(_ => { });
        Receive<ReservationExpired>(_ => { });
        Receive<ReservationCancelled>(_ => { });
    }

    private void SendConfirmation()
    {
        var attemptId = _state.DispatchAttemptId!.Value;

        Timers.StartSingleTimer(
            ConfirmationTimerKey,
            new ConfirmationTimeout(attemptId),
            _confirmationRetryInterval);

        _pendingDriver!.Tell(new ConfirmAssignment(_state.TripId, attemptId), Self);
    }

    private bool IsValidResponse(string tripId, string driverId, Guid attemptId)
    {
        return tripId == _state.TripId &&
               driverId == _pendingDriverId &&
               attemptId == _state.DispatchAttemptId &&
               Sender.Equals(_pendingDriver);
    }

    private void ReturnToRequested()
    {
        Timers.Cancel(DispatchTimerKey);
        Timers.Cancel(ConfirmationTimerKey);

        _state = _state with
        {
            Status = TripStatus.Requested,
            DriverId = null,
            DispatchAttemptId = null
        };

        ClearPendingDriver();
        SwitchBehavior(Requested);
    }

    private void ClearPendingDriver()
    {
        _pendingDriverId = null;
        _pendingDriver = null;
    }
}
