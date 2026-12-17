using Akka.Actor;

namespace RidePulse.Api.Actors;

// هر نمونه مسئول وضعیت، موقعیت و تنها رزرو فعال یک راننده است.
public class DriverActor : ReceiveActor, IWithTimers
{
    // تایمر این پیام داخلی را با شناسه تلاش به خود راننده می‌فرستد.
    private record ReservationTimeout(Guid DispatchAttemptId);

    // کلید ثابت اجازه می‌دهد هنگام قطعی شدن سفر، تایمر رزرو را لغو کنیم.
    private const string ReservationTimerKey = "reservation-timeout";
    // مدت زمانی که راننده برای تأیید سفر منتظر می‌ماند.
    private readonly TimeSpan _reservationDuration;

    // آخرین وضعیت قابل مشاهده راننده را با هر تغییر جایگزین می‌کنیم.
    private DriverState _state;
    // مرجع فرستنده پیشنهاد را نگه می‌داریم تا فقط صاحب رزرو بتواند آن را قطعی کند.
    private IActorRef? _reservationOwner;

    // تلاش‌های بسته‌شده نباید با دریافت مجدد پیام فعال شوند.
    // این تاریخچه فقط در حافظه و برای طول عمر همین نمونه اکتور است.
    private readonly HashSet<(string TripId, Guid AttemptId, IActorRef Owner)> _closedAttempts = new();

    // زمان‌بند را خود آکا در اختیار اکتور قرار می‌دهد.
    public ITimerScheduler Timers { get; set; } = null!;

    // در اجرای عادی، رزرو تا بیست ثانیه برای تأیید فرصت دارد.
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

        // راننده تازه‌ساخته‌شده تا دریافت فرمان آنلاین شدن پیشنهاد نمی‌پذیرد.
        SwitchBehavior(Offline);
    }

    // هنگام تغییر رفتار، پیام‌های مشترک را هم دوباره ثبت می‌کنیم.
    private void SwitchBehavior(Action behavior)
    {
        Become(() =>
        {
            // رفتار اختصاصی باید پیش از پاسخ‌های پیش‌فرض ثبت شود.
            behavior();
            Common();
        });
    }

    // راننده آفلاین پیشنهاد را رد می‌کند تا سفر بی‌دلیل منتظر نماند.
    private void Offline()
    {
        // با آنلاین شدن، هم وضعیت گزارش‌شده و هم رفتار دریافت پیام تغییر می‌کنند.
        Receive<GoOnline>(_ =>
        {
            _state = _state with { Status = DriverStatus.Available };
            SwitchBehavior(Available);
        });

        // علت رد پیشنهاد را به همان سفر برمی‌گردانیم.
        Receive<TripOffer>(message => RejectOffer(message, "Driver is offline"));
    }

    // فقط راننده آزاد می‌تواند وارد یک رزرو تازه شود.
    private void Available()
    {
        // راننده آزاد می‌تواند بدون لغو سفر آفلاین شود.
        Receive<GoOffline>(_ =>
        {
            _state = _state with { Status = DriverStatus.Offline };
            SwitchBehavior(Offline);
        });

        // پیش از رزرو، سابقه لغو یا رد این تلاش را بررسی می‌کنیم.
        Receive<TripOffer>(TryReserve);
    }

    // تا تعیین تکلیف رزرو، پیشنهاد سفر دیگر پذیرفته نمی‌شود.
    private void Reserved()
    {
        // پیشنهاد تکراری مالک را از پیشنهاد رقیب جدا می‌کنیم.
        Receive<TripOffer>(message =>
        {
            // پیشنهاد تکراری همان تلاش، رزرو جدید نمی‌سازد و مهلت را تمدید نمی‌کند.
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyReserved(message);
            else
                RejectOffer(message, "Driver is reserved");
        });

        // فقط مالک همین تلاش می‌تواند رزرو را به تخصیص قطعی تبدیل کند.
        Receive<ConfirmAssignment>(ConfirmReservation);

        // اگر تأیید نرسد، تایمر راننده را آزاد می‌کند.
        Receive<ReservationTimeout>(ExpireReservation);
    }

    // پس از تخصیص، پیام تکراری همان تلاش باید نتیجه قطعی قبلی را بگیرد.
    private void Busy()
    {
        // پیشنهاد مجدد همان سفر نباید تایمر رزرو تازه‌ای بسازد.
        Receive<TripOffer>(message =>
        {
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
            else
                RejectOffer(message, "Driver is busy");
        });

        // هنگام تکرار تأیید، مالک و شناسه تلاش را دوباره بررسی می‌کنیم.
        Receive<ConfirmAssignment>(message =>
        {
            // اگر ACK قبلی گم شده باشد، همان نتیجه را دوباره می‌فرستیم.
            if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
            else
                RejectConfirmation(message, "Driver is busy with another assignment");
        });
    }

    // این پیام‌ها در همه وضعیت‌ها قابل دریافت‌اند و پس از رفتار اختصاصی بررسی می‌شوند.
    private void Common()
    {
        // تغییر موقعیت نباید شناسه سفر یا وضعیت رزرو را پاک کند.
        Receive<UpdateLocation>(message =>
        {
            _state = _state with
            {
                Latitude = message.Latitude,
                Longitude = message.Longitude
            };
        });

        // پاسخ را به فرستنده همین درخواست می‌دهیم که ممکن است با مالک رزرو فرق داشته باشد.
        Receive<GetDriverState>(_ => Sender.Tell(_state, Self));

        // در Offline و Available رزروی برای تأیید وجود ندارد.
        Receive<ConfirmAssignment>(message =>
            RejectConfirmation(message, "Reservation is not active"));

        // لغو در هر وضعیت ممکن است برسد، حتی پیش از خود پیشنهاد.
        Receive<CancelReservation>(Cancel);
        // فرمان‌های تکراری یا نامعتبر تغییر وضعیت نباید رزرو یا سفر جاری را قطع کنند.
        Receive<GoOnline>(_ => { });
        Receive<GoOffline>(_ => { });
    }

    // اگر این تلاش قبلاً بسته نشده باشد، راننده را موقتاً برای فرستنده کنار می‌گذاریم.
    private void TryReserve(TripOffer message)
    {
        // یک پیام قدیمی ممکن است بعد از آزاد شدن راننده دوباره تحویل شود.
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

        // شمارش مهلت قبل از اعلام رزرو شروع می‌شود تا گم‌شدن پاسخ راننده را معطل نگذارد.
        Timers.StartSingleTimer(
            ReservationTimerKey,
            new ReservationTimeout(message.DispatchAttemptId),
            _reservationDuration);

        ReplyReserved(message);
    }

    // پس از تطبیق مالک و شناسه‌ها، راننده مشغول می‌شود و به سفر پاسخ می‌دهد.
    private void ConfirmReservation(ConfirmAssignment message)
    {
        if (!MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
        {
            RejectConfirmation(message, "Reservation does not match");
            return;
        }

        // با قطعی شدن سفر دیگر انقضای رزرو نباید راننده را آزاد کند.
        Timers.Cancel(ReservationTimerKey);
        _state = _state with { Status = DriverStatus.Busy };
        SwitchBehavior(Busy);

        ReplyConfirmed(message.TripId, message.DispatchAttemptId);
    }

    // فقط تایمر مربوط به رزرو جاری اجازه آزاد کردن راننده را دارد.
    private void ExpireReservation(ReservationTimeout message)
    {
        if (message.DispatchAttemptId != _state.CurrentDispatchAttemptId)
            return;

        // پیش از پاک شدن اطلاعات رزرو، مقصد پیام انقضا را نگه می‌داریم.
        var owner = _reservationOwner!;
        var tripId = _state.CurrentTripId!;

        ReleaseReservation();

        owner.Tell(new ReservationExpired(
            tripId, _state.DriverId, message.DispatchAttemptId), Self);
    }

    // نتیجه لغو به مالک درخواست و قطعی شدن یا نشدن تخصیص بستگی دارد.
    private void Cancel(CancelReservation message)
    {
        if (MatchesCurrentAssignment(message.TripId, message.DispatchAttemptId))
        {
            // لغو دیررس نباید راننده‌ای را که سفرش قطعی شده آزاد کند.
            if (_state.Status == DriverStatus.Busy)
            {
                ReplyConfirmed(message.TripId, message.DispatchAttemptId);
                return;
            }

            ReleaseReservation();
        }
        else
        {
            // ممکن است لغو زودتر از پیشنهاد برسد. فقط همان تلاش را می‌بندیم.
            CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
        }

        Sender.Tell(new ReservationCancelled(
            message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
    }

    // حتی دانستن هر دو شناسه به فرستنده دیگری اجازه تغییر رزرو نمی‌دهد.
    private bool MatchesCurrentAssignment(string tripId, Guid attemptId)
    {
        return _state.CurrentTripId == tripId &&
               _state.CurrentDispatchAttemptId == attemptId &&
               Sender.Equals(_reservationOwner);
    }

    // با بستن تلاش و پاک کردن اطلاعات سفر، راننده دوباره آماده دریافت پیشنهاد است.
    private void ReleaseReservation()
    {
        // در لغو صریح، تایمر ممکن است هنوز فعال باشد.
        Timers.Cancel(ReservationTimerKey);

        CloseAttempt(_state.CurrentTripId!,
            _state.CurrentDispatchAttemptId!.Value, _reservationOwner!);

        // اطلاعات موقعیت راننده را حفظ می‌کنیم تا برای سفر بعدی قابل استفاده باشد.
        _reservationOwner = null;
        _state = _state with
        {
            Status = DriverStatus.Available,
            CurrentTripId = null,
            CurrentDispatchAttemptId = null
        };

        SwitchBehavior(Available);
    }

    // کلید ترکیبی مانع اثرگذاری لغو یک فرستنده روی تلاش فرستنده دیگر می‌شود.
    private void CloseAttempt(string tripId, Guid attemptId, IActorRef owner)
    {
        _closedAttempts.Add((tripId, attemptId, owner));
    }

    // پاسخ رزرو فقط آمادگی موقت راننده را اعلام می‌کند.
    private void ReplyReserved(TripOffer message)
    {
        Sender.Tell(new TripReserved(
            message.TripId, _state.DriverId, message.DispatchAttemptId), Self);
    }

    // پاسخ قطعی برای اولین تأیید و تکرار همان تأیید یکسان است.
    private void ReplyConfirmed(string tripId, Guid attemptId)
    {
        Sender.Tell(new AssignmentConfirmed(tripId, _state.DriverId, attemptId), Self);
    }

    // تلاش ردشده را می‌بندیم تا تکرار همان پیشنهاد بعداً موفق نشود.
    private void RejectOffer(TripOffer message, string reason)
    {
        CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
        Sender.Tell(new TripRejected(
            message.TripId, _state.DriverId, message.DispatchAttemptId, reason), Self);
    }

    // رد تأیید را با دلیل و شناسه‌های همان درخواست به سفر برمی‌گردانیم.
    private void RejectConfirmation(ConfirmAssignment message, string reason)
    {
        CloseAttempt(message.TripId, message.DispatchAttemptId, Sender);
        Sender.Tell(new AssignmentRejected(
            message.TripId, _state.DriverId, message.DispatchAttemptId, reason), Self);
    }
}
