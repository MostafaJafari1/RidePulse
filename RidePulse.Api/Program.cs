using Akka.Actor;
using Akka.Hosting;
using RidePulse.Api.Actors;
using RidePulse.Api.Endpoints;

// تنظیمات و سرویس‌های مورد نیاز میزبان وب را آماده می‌کنیم.
var builder = WebApplication.CreateBuilder(args);
// چرخه عمر سیستم اکتورها را به شروع و توقف برنامه وب متصل می‌کنیم.
builder.Services.AddAkka("RidePulseSystem", _ => { });

// پس از ثبت سرویس‌ها، میزبان وب را می‌سازیم.
var app = builder.Build();
// مدیران سفر و راننده را یک بار برای همه درخواست‌ها ایجاد می‌کنیم.
var actors = new ActorDirectory(app.Services.GetRequiredService<ActorSystem>());

// مسیرهای وضعیت و موقعیت راننده را ثبت می‌کنیم.
app.MapDriverEndpoints(actors);
// مسیرهای ایجاد، مشاهده و تخصیص سفر را ثبت می‌کنیم.
app.MapTripEndpoints(actors);

// میزبان از این نقطه درخواست‌های وب را می‌پذیرد.
app.Run();
