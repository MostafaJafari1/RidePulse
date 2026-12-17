using Akka.Actor;

namespace RidePulse.Api.Actors;

// این اکتور هماهنگی تخصیص یک سفر را از پیشنهاد اولیه تا تأیید نهایی بر عهده دارد.
public class TripActor : ReceiveActor, IWithTimers
{
    // پیام داخلی پایان انتظار برای پاسخ به پیشنهاد اولیه است.
    private record DispatchTimeout(Guid DispatchAttemptId);
    // پیام داخلی تکرار درخواست تأیید است و به معنی رد سفر نیست.
    private record ConfirmationTimeout(Guid DispatchAttemptId);

    // کلید تایمر پیشنهاد برای توقف انتظار پس از دریافت رزرو استفاده می‌شود.
    private const string DispatchTimerKey = "dispatch-timeout";
    // کلید مستقل تأیید اجازه می‌دهد تکرارها را پس از پاسخ قطعی متوقف کنیم.
    private const string ConfirmationTimerKey = "confirmation-timeout";

    // حداکثر زمان انتظار برای رزرو اولیه راننده است.
    private readonly TimeSpan _dispatchTimeout;
    // فاصله میان دو ارسال درخواست تأیید به همان راننده است.
    private readonly TimeSpan _confirmationRetryInterval;

    // وضعیت عمومی سفر را برای پاسخ به درخواست‌های وب و تست نگه می‌داریم.
    private TripState _state;

    // تا دریافت تأیید قطعی، شناسه راننده در وضعیت عمومی سفر ثبت نمی‌شود.
    private DispatchToDriver? _pending;

    // زمان‌بند اکتور پیام‌های زمان‌دار را به صندوق پیام همین سفر می‌فرستد.
    public ITimerScheduler Timers { get; set; } = null!;

    // در حالت عادی ده ثانیه منتظر رزرو می‌مانیم و تأیید را هر دو ثانیه تکرار می‌کنیم.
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

    // با هر تغییر رفتار، امکان خواندن وضعیت و نادیده گرفتن پاسخ‌های قدیمی را حفظ می‌کنیم.
    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            // رفتار اختصاصی باید پیش از پاسخ‌های پیش‌فرض ثبت شود.
            behavior();
            Common();
        });
    }

    // سفر در این مرحله منتظر انتخاب راننده از بیرون است.
    private void Requested()
    {
        // هر درخواست پذیرفته‌شده یک شناسه تلاش تازه می‌گیرد.
        Receive<DispatchToDriver>(StartDispatch);
    }

    // در این مرحله تنها پیشنهاد را فرستاده‌ایم و هنوز امکان لغو امن رزرو وجود دارد.
    private void Dispatching()
    {
        // دریافت رزرو معتبر آغاز مرحله تأیید است.
        Receive<TripReserved>(BeginConfirmation);

        // رد پیشنهاد از راننده منتخب، سفر را برای تلاش بعدی آزاد می‌کند.
        Receive<TripRejected>(message =>
        {
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        // ممکن است خبر انقضا پیش از پردازش پاسخ رزرو به سفر برسد.
        Receive<ReservationExpired>(OnReservationExpired);

        // با پایان مهلت، درخواست لغو را به همان راننده می‌فرستیم.
        Receive<DispatchTimeout>(CancelTimedOutOffer);

        // درخواست دوم نباید مرجع راننده‌ای را که منتظر پاسخ او هستیم عوض کند.
        Receive<DispatchToDriver>(_ => { });
    }

    // نتیجه تأیید هنوز معلوم نیست و ممکن است راننده از قبل مشغول شده باشد.
    private void Confirming()
    {
        // فقط پاسخ معتبر راننده منتخب، تخصیص را قطعی می‌کند.
        Receive<AssignmentConfirmed>(CompleteAssignment);

        // رد صریح تأیید اجازه شروع تلاش تازه می‌دهد.
        Receive<AssignmentRejected>(message =>
        {
            // پاسخ قطعی راننده به Confirm، نه صرفاً سپری شدن زمان.
            if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
                ReturnToRequested();
        });

        // خبر معتبر انقضا نشان می‌دهد این رزرو دیگر قابل تأیید نیست.
        Receive<ReservationExpired>(OnReservationExpired);

        // اگر پاسخ نرسید، همان پیام را با همان شناسه تکرار می‌کنیم.
        Receive<ConfirmationTimeout>(RetryConfirmation);

        // تا روشن شدن نتیجه، پیشنهاد به راننده دیگری خطر تخصیص دوگانه دارد.
        Receive<DispatchToDriver>(_ => { });
    }

    // پس از تخصیص، درخواست جدید به راننده دیگری فرستاده نمی‌شود.
    private void Assigned()
    {
        Receive<DispatchToDriver>(_ => { });
    }

    // برای هر رفتار ابتدا پیام‌های اختصاصی و سپس این موارد بررسی می‌شوند.
    private void Common()
    {
        // پرس‌وجوی وضعیت نباید تایمرها یا مرحله جاری سفر را تغییر دهد.
        Receive<GetTripState>(_ => Sender.Tell(_state, Self));

        // پاسخ‌های قدیمی یا تکراری خارج از رفتار مرتبط اثری ندارند.
        Receive<TripReserved>(_ => { });
        Receive<TripRejected>(_ => { });
        Receive<AssignmentConfirmed>(_ => { });
        Receive<AssignmentRejected>(_ => { });
        Receive<ReservationExpired>(_ => { });
        Receive<ReservationCancelled>(_ => { });
    }

    // شناسه تلاش، پاسخ‌های دیررس را حتی در صورت انتخاب دوباره همان راننده متمایز می‌کند.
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

        // مهلت پاسخ را پیش از ارسال پیشنهاد فعال می‌کنیم.
        Timers.StartSingleTimer(
            DispatchTimerKey, new DispatchTimeout(attemptId), _dispatchTimeout);

        message.Driver.Tell(new TripOffer(_state.TripId, attemptId), Self);
    }

    // پس از اعتبارسنجی رزرو، انتظار پیشنهاد را متوقف و تأیید را آغاز می‌کنیم.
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

    // پیام تایمر قدیمی نباید تلاش جدید را لغو کند.
    private void CancelTimedOutOffer(DispatchTimeout message)
    {
        if (message.DispatchAttemptId != _state.DispatchAttemptId)
            return;

        // هنوز ConfirmAssignment ارسال نشده است؛ لغو این رزرو ایمن است.
        _pending!.Driver.Tell(
            new CancelReservation(_state.TripId, message.DispatchAttemptId), Self);

        ReturnToRequested();
    }

    // شناسه راننده فقط پس از پاسخ قطعی در وضعیت عمومی سفر ثبت می‌شود.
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

    // اگر فقط پاسخ گم شده باشد، راننده می‌تواند نتیجه قبلی را دوباره اعلام کند.
    private void RetryConfirmation(ConfirmationTimeout message)
    {
        if (message.DispatchAttemptId != _state.DispatchAttemptId)
            return;

        // ممکن است راننده Busy شده باشد اما ACK گم شده باشد.
        // همان پیام با همان AttemptId دوباره ارسال می‌شود.
        SendConfirmation();
    }

    // انقضا فقط وقتی معتبر است که از طرف راننده و برای تلاش جاری باشد.
    private void OnReservationExpired(ReservationExpired message)
    {
        if (IsValidResponse(message.TripId, message.DriverId, message.DispatchAttemptId))
            ReturnToRequested();
    }

    // ارسال اول و تکرارهای بعدی از یک مسیر استفاده می‌کنند تا شناسه تلاش ثابت بماند.
    private void SendConfirmation()
    {
        var attemptId = _state.DispatchAttemptId!.Value;

        // هر بار یک تایمر تک‌اجرا برای نوبت بعدی می‌سازیم.
        Timers.StartSingleTimer(
            ConfirmationTimerKey,
            new ConfirmationTimeout(attemptId),
            _confirmationRetryInterval);

        _pending!.Driver.Tell(new ConfirmAssignment(_state.TripId, attemptId), Self);
    }

    // شناسه‌های داخل پیام و مرجع واقعی فرستنده باید همگی با درخواست جاری منطبق باشند.
    private bool IsValidResponse(string tripId, string driverId, Guid attemptId)
    {
        return tripId == _state.TripId &&
               driverId == _pending?.DriverId &&
               attemptId == _state.DispatchAttemptId &&
               Sender.Equals(_pending?.Driver);
    }

    // با توقف هر دو تایمر و پاک کردن مرجع راننده، سفر آماده درخواست بعدی می‌شود.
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
