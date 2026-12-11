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
    string? DriverId,
    Guid? DispatchAttemptId = null
);

public record GetTripState;

public class TripActor : ReceiveActor, IWithTimers
{
    // پیام داخلی پایان مهلت یک تلاش مشخص
    private record DispatchTimeout(Guid DispatchAttemptId);

    private const string DispatchTimerKey = "dispatch-timeout";

    private static readonly TimeSpan DispatchTimeoutDuration =
        TimeSpan.FromSeconds(10);

    private TripState _state;

    private string? _pendingDriverId;
    private IActorRef? _pendingDriver;

    public ITimerScheduler Timers { get; set; } = null!;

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

    // ========================================
    // مدیریت متمرکز تغییر رفتار
    // ========================================

    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            behavior();
            Common();
        });
    }

    // ========================================
    // رفتار سفر ثبت‌شده
    // ========================================

    private void Requested()
    {
        Receive<DispatchToDriver>(message =>
        {
            // تولید شناسه مستقل برای تلاش جدید
            var attemptId = Guid.NewGuid();

            // ثبت اطلاعات راننده پیشنهادی
            _pendingDriverId = message.DriverId;
            _pendingDriver = message.Driver;

            // ثبت وضعیت و شناسه تلاش جاری
            _state = _state with
            {
                Status = TripStatus.Dispatching,
                DispatchAttemptId = attemptId
            };

            SwitchBehavior(Dispatching);

            // فعال‌سازی تایمر برای همین تلاش
            Timers.StartSingleTimer(
                DispatchTimerKey,
                new DispatchTimeout(attemptId),
                DispatchTimeoutDuration
            );

            // ارسال پیشنهاد همراه با شناسه تلاش
            message.Driver.Tell(
                new TripOffer(
                    _state.TripId,
                    attemptId
                ),
                Self
            );

            Console.WriteLine(
                $"Dispatch started: " +
                $"Trip={_state.TripId}, " +
                $"Driver={message.DriverId}, " +
                $"Attempt={attemptId}"
            );
        });
    }

    // ========================================
    // رفتار سفر در حال تخصیص
    // ========================================

    private void Dispatching()
    {
        // دریافت پاسخ مثبت راننده
        Receive<TripAccepted>(message =>
        {
            if (!IsValidResponse(
                message.TripId,
                message.DriverId,
                message.DispatchAttemptId))
            {
                LogInvalidResponse(
                    message.DispatchAttemptId
                );

                return;
            }

            // لغو تایمر تلاش جاری
            Timers.Cancel(DispatchTimerKey);

            // ثبت تخصیص موفق
            _state = _state with
            {
                Status = TripStatus.Assigned,
                DriverId = message.DriverId
            };

            ClearPendingDriver();

            SwitchBehavior(Assigned);
        });

        // دریافت پاسخ منفی راننده
        Receive<TripRejected>(message =>
        {
            if (!IsValidResponse(
                message.TripId,
                message.DriverId,
                message.DispatchAttemptId))
            {
                LogInvalidResponse(
                    message.DispatchAttemptId
                );

                return;
            }

            Timers.Cancel(DispatchTimerKey);

            ReturnToRequested();
        });

        // پایان مهلت تلاش جاری
        Receive<DispatchTimeout>(message =>
        {
            // جلوگیری از پردازش تایم‌اوت نامعتبر
            if (message.DispatchAttemptId !=
                _state.DispatchAttemptId)
                return;

            Console.WriteLine(
                $"Dispatch timeout: " +
                $"Trip={_state.TripId}, " +
                $"Driver={_pendingDriverId}, " +
                $"Attempt={message.DispatchAttemptId}"
            );

            ReturnToRequested();
        });

        // جلوگیری از شروع تخصیص هم‌زمان
        Receive<DispatchToDriver>(_ => { });
    }

    // ========================================
    // رفتار سفر تخصیص‌یافته
    // ========================================

    private void Assigned()
    {
        // جلوگیری از تخصیص مجدد
        Receive<DispatchToDriver>(_ => { });
    }

    // ========================================
    // ثبت Handlerهای مشترک
    // ========================================

    private void Common()
    {
        Receive<GetTripState>(_ =>
        {
            Sender.Tell(_state);
        });

        // پاسخ مثبت خارج از رفتار Dispatching
        Receive<TripAccepted>(message =>
        {
            LogInvalidResponse(
                message.DispatchAttemptId
            );
        });

        // پاسخ منفی خارج از رفتار Dispatching
        Receive<TripRejected>(message =>
        {
            LogInvalidResponse(
                message.DispatchAttemptId
            );
        });
    }

    // ========================================
    // اعتبارسنجی پاسخ راننده
    // ========================================

    private bool IsValidResponse(
        string tripId,
        string driverId,
        Guid attemptId)
    {
        return tripId == _state.TripId &&
               driverId == _pendingDriverId &&
               attemptId == _state.DispatchAttemptId &&
               Sender.Equals(_pendingDriver);
    }

    // ========================================
    // بازگشت سفر به وضعیت اولیه
    // ========================================

    private void ReturnToRequested()
    {
        _state = _state with
        {
            Status = TripStatus.Requested,
            DriverId = null,
            DispatchAttemptId = null
        };

        ClearPendingDriver();

        SwitchBehavior(Requested);
    }

    // ========================================
    // پاک کردن اطلاعات راننده پیشنهادی
    // ========================================

    private void ClearPendingDriver()
    {
        _pendingDriverId = null;
        _pendingDriver = null;
    }

    // ========================================
    // ثبت پاسخ نامعتبر یا دیررس
    // ========================================

    private void LogInvalidResponse(Guid attemptId)
    {
        Console.WriteLine(
            $"Unexpected dispatch response: " +
            $"Trip={_state.TripId}, " +
            $"ReceivedAttempt={attemptId}, " +
            $"CurrentAttempt={_state.DispatchAttemptId}"
        );
    }
}