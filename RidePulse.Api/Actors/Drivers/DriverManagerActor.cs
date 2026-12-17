using Akka.Actor;

namespace RidePulse.Api.Actors;

// مدیر برای هر شناسه راننده یک فرزند در همین سیستم اکتور نگه می‌دارد.
public class DriverManagerActor : ReceiveActor
{
    // سازنده نحوه پاسخ به درخواست دریافت مرجع راننده را ثبت می‌کند.
    public DriverManagerActor()
    {
        // نام ثابت فرزند باعث می‌شود درخواست‌های تکراری به همان اکتور برسند.
        Receive<GetOrCreateDriver>(message =>
        {
            var actorName = $"driver-{message.DriverId}";

            // بررسی وجود اکتور در میان فرزندان
            var driver = Context.Child(actorName);

            // اگر اکتور وجود ندارد، آن را ایجاد می‌کنیم
            if (driver.Equals(ActorRefs.Nobody))
            {
                driver = Context.ActorOf(
                    Props.Create(() =>
                        new DriverActor(message.DriverId)),
                    actorName
                );
            }

            // بازگرداندن مرجع اکتور راننده
            Sender.Tell(driver);
        });
    }
}
