using Akka.Actor;

namespace RidePulse.Api.Actors;

public class DriverManagerActor : ReceiveActor
{
    public DriverManagerActor()
    {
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
