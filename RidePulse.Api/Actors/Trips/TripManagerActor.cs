using Akka.Actor;

namespace RidePulse.Api.Actors;

// این مدیر مرجع سفرها را پیدا می‌کند و تصمیم تخصیص را به خود سفر می‌سپارد.
public class TripManagerActor : ReceiveActor
{
    // فرمان ایجاد و درخواست جست‌وجو دو مسیر جدا دارند.
    public TripManagerActor()
    {
        // ایجاد اکتور سفر
        Receive<CreateTrip>(message =>
        {
            var actorName = $"trip-{message.TripId}";

            // ابتدا فرزند موجود را می‌یابیم تا ایجاد تکراری وضعیت سفر را بازنشانی نکند.
            var trip = Context.Child(actorName);

            // جلوگیری از ایجاد سفر تکراری
            if (trip.Equals(ActorRefs.Nobody))
            {
                trip = Context.ActorOf(
                    Props.Create(() => new TripActor(
                        message.TripId,
                        message.Latitude,
                        message.Longitude
                    )),
                    actorName
                );
            }

            // مرجع سفر را برمی‌گردانیم تا درخواست‌کننده مستقیماً با آن ارتباط بگیرد.
            Sender.Tell(trip);
        });

        // پیدا کردن اکتور سفر
        Receive<GetTrip>(message =>
        {
            // اگر فرزند وجود نداشته باشد، جست‌وجو بدون ایجاد سفر پایان می‌یابد.
            var trip = Context.Child(
                $"trip-{message.TripId}"
            );

            Sender.Tell(trip);
        });
    }
}
