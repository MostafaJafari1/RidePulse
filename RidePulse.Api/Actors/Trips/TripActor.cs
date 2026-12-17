using Akka.Actor;

namespace RidePulse.Api.Actors;

public class TripActor : ReceiveActor, IWithTimers
{
    private record DispatchTimeout(Guid DispatchAttemptId);
    private record ConfirmationTimeout(Guid DispatchAttemptId);

    private const string DispatchTimerKey = "dispatch-timeout";
    private const string ConfirmationTimerKey = "confirmation-timeout";

    private readonly TimeSpan _dispatchTimeout;
    private readonly TimeSpan _confirmationRetryInterval;

    private TripState _state;

    // تا دریافت تأیید قطعی، شناسه راننده در وضعیت عمومی سفر ثبت نمی‌شود.
    private DispatchToDriver? _pending;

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
            // رفتار اختصاصی باید پیش از پاسخ‌های پیش‌فرض ثبت شود.
            behavior();
            Common();
        });
    }

    private void Requested()
    {
        Receive<DispatchToDriver>(StartDispatch);
    }

    private void Dispatching()
    {
        Receive<TripReserved>(BeginConfirmation);

        Receive<TripRejected>(message =>
        {
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<ReservationExpired>(OnReservationExpired);

        Receive<DispatchTimeout>(CancelTimedOutOffer);

        Receive<DispatchToDriver>(_ => { });
    }

    private void Confirming()
    {
        Receive<AssignmentConfirmed>(CompleteAssignment);

        Receive<AssignmentRejected>(message =>
        {
            // پاسخ قطعی راننده به Confirm، نه صرفاً سپری شدن زمان.
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        Receive<ReservationExpired>(OnReservationExpired);

        Receive<ConfirmationTimeout>(RetryConfirmation);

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

    private void StartDispatch(DispatchToDriver message)
    {
        var attemptId = Guid.NewGuid();

        _pending = message;
        _state = _state with
        {
            Status = TripStatus.Dispatching,
            DispatchAttemptId = attemptId
        };

        SwitchBehavior(Dispatching);

        Timers.StartSingleTimer(
            DispatchTimerKey, new DispatchTimeout(attemptId), _dispatchTimeout);

        message.Driver.Tell(new TripOffer(_state.TripId, attemptId), Self);
    }

    private void BeginConfirmation(TripReserved message)
    {
        if (!IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
            return;

        Timers.Cancel(DispatchTimerKey);

        // از این لحظه دیگر نباید با Timeout به راننده دیگری پیشنهاد بدهیم.
        _state = _state with { Status = TripStatus.Confirming };
        SwitchBehavior(Confirming);

        SendConfirmation();
    }

    private void CancelTimedOutOffer(DispatchTimeout message)
    {
        if (message.DispatchAttemptId != _state.DispatchAttemptId)
            return;

        // هنوز ConfirmAssignment ارسال نشده است؛ لغو این رزرو ایمن است.
        _pending!.Driver.Tell(
            new CancelReservation(_state.TripId, message.DispatchAttemptId), Self);

        ReturnToRequested();
    }

    private void CompleteAssignment(AssignmentConfirmed message)
    {
        if (!IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
            return;

        Timers.Cancel(ConfirmationTimerKey);

        _state = _state with
        {
            Status = TripStatus.Assigned,
            DriverId = message.DriverId
        };

        _pending = null;
        SwitchBehavior(Assigned);
    }

    private void RetryConfirmation(ConfirmationTimeout message)
    {
        if (message.DispatchAttemptId != _state.DispatchAttemptId)
            return;

        // ممکن است راننده Busy شده باشد اما ACK گم شده باشد.
        // همان پیام با همان AttemptId دوباره ارسال می‌شود.
        SendConfirmation();
    }

    private void OnReservationExpired(ReservationExpired message)
    {
        if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
            ReturnToRequested();
    }

    private void SendConfirmation()
    {
        var attemptId = _state.DispatchAttemptId!.Value;

        Timers.StartSingleTimer(
            ConfirmationTimerKey,
            new ConfirmationTimeout(attemptId),
            _confirmationRetryInterval);

        _pending!.Driver.Tell(new ConfirmAssignment(_state.TripId, attemptId), Self);
    }

    private bool IsValidResponse(string tripId, string driverId, Guid attemptId)
    {
        return tripId == _state.TripId &&
               driverId == _pending?.DriverId &&
               attemptId == _state.DispatchAttemptId &&
               Sender.Equals(_pending?.Driver);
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

        _pending = null;
        SwitchBehavior(Requested);
    }
}
