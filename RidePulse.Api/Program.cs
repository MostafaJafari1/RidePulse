using Akka.Actor;
using Akka.Hosting;
using RidePulse.Api.Actors;
using RidePulse.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAkka("RidePulseSystem", _ => { });

var app = builder.Build();
var actors = new ActorDirectory(app.Services.GetRequiredService<ActorSystem>());

app.MapDriverEndpoints(actors);
app.MapTripEndpoints(actors);

app.Run();
