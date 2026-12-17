using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace StajEvrakSistemi.Filters;

// Sayfa açılmadan önce oturumdaki kullanıcının yetkili role sahip olup olmadığını denetler
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RolYetkiAttribute : ActionFilterAttribute
{
    private readonly string _gerekliRol;

    public RolYetkiAttribute(string gerekliRol)
    {
        _gerekliRol = gerekliRol;
    }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var mevcutRol = context.HttpContext.Session.GetString("Rol");

        // Kullanıcının rolü yetkisizse 403 hatası döndürür ve giriş sayfasına yönlendirir
        if (string.IsNullOrEmpty(mevcutRol) || mevcutRol != _gerekliRol)
        {
            context.HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Result = new ContentResult
            {
                StatusCode = StatusCodes.Status403Forbidden,
                ContentType = "text/html; charset=utf-8",
                Content = @"
                    <!DOCTYPE html>
                    <html lang='tr'>
                    <head>
                        <meta charset='utf-8' />
                        <meta http-equiv='refresh' content='2;url=/Hesap/Giris' />
                        <title>403 - Yetkisiz Erişim</title>
                    </head>
                    <body style='font-family:sans-serif;text-align:center;margin-top:80px;'>
                        <h2>403 - Yetkisiz Erişim</h2>
                        <p>Bu sayfaya erişim yetkiniz bulunmamaktadır. Giriş sayfasına yönlendiriliyorsunuz...</p>
                        <a href='/Hesap/Giris'>Giriş Sayfasına Git</a>
                    </body>
                    </html>"
            };
            return;
        }

        base.OnActionExecuting(context);
    }
}