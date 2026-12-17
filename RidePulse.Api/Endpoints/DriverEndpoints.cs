using Akka.Actor;
using RidePulse.Api.Actors;

namespace RidePulse.Api.Endpoints;

// مسیرهای وب راننده فرمان‌ها را به اکتور همان راننده می‌رسانند.
internal static class DriverEndpoints
{
    // مسیرها از یک نمونه مشترک برای دسترسی به مدیر راننده استفاده می‌کنند.
    public static void MapDriverEndpoints(this WebApplication app, ActorDirectory actors)
    {
        // شناسه راننده از بخش مشترک آدرس خوانده می‌شود.
        var drivers = app.MapGroup("/drivers/{driverId}");

        // درخواست آنلاین شدن برای راننده ارسال می‌شود.
        drivers.MapPost("/online", (string driverId) => SendAsync(driverId, new GoOnline()));
        // تصمیم مجاز بودن خروج از چرخه بر عهده رفتار جاری راننده است.
        drivers.MapPost("/offline", (string driverId) => SendAsync(driverId, new GoOffline()));
        // مختصات بدنه درخواست مستقیماً به پیام به‌روزرسانی تبدیل می‌شود.
        drivers.MapPut("/location", (string driverId, UpdateLocation message) => SendAsync(driverId, message));

        // با خواندن وضعیت، نتیجه پردازش فرمان‌های قبلی را می‌توان بررسی کرد.
        drivers.MapGet("", async (string driverId) =>
        {
            var driver = await actors.GetDriverAsync(driverId);
            return await actors.ReadDriverAsync(driver);
        });

        // پاسخ ۲۰۲ فقط ارسال فرمان را نشان می‌دهد و تغییر وضعیت را تضمین نمی‌کند.
        async Task<IResult> SendAsync(string driverId, object command)
        {
            var driver = await actors.GetDriverAsync(driverId);
            driver.Tell(command);
            return Results.Accepted();
        }
    }
}
