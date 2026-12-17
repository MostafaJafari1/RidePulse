using Akka.Actor;

namespace RidePulse.Api.Actors;

public class TripManagerActor : ReceiveActor
{
    public TripManagerActor()
    {
        // ایجاد اکتور سفر
        Receive<CreateTrip>(message =>
        {
            var actorName = $"trip-{message.TripId}";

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

            Sender.Tell(trip);
        });

        // پیدا کردن اکتور سفر
        Receive<GetTrip>(message =>
        {
            var trip = Context.Child(
                $"trip-{message.TripId}"
            );

            Sender.Tell(trip);
        });
    }
}
