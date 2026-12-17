using StajEvrakSistemi.Data;
using StajEvrakSistemi.Models;
using StajEvrakSistemi.Services;

var builder = WebApplication.CreateBuilder(args);

// MVC (Controller ve View) desteğini ekler
builder.Services.AddControllersWithViews();

// Dış servislere (Google Form vb.) istek göndermek için HttpClient ekler
builder.Services.AddHttpClient();

// Google Form aktarım servisini sisteme tanıtır
builder.Services.AddScoped<IFormAktarimServisi, GoogleFormServisi>();
// Belge okuma ve EK-17 Excel üretim servislerini sisteme tanıtır
builder.Services.AddScoped<IBelgeOkuyucuServisi, GelismisBelgeOkuyucu>();
builder.Services.AddScoped<IBelgeUretici, Ek17Uretici>();

// Oturum (Session) süresini ve çerez güvenliğini ayarlar
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

var app = builder.Build();

// Uygulama başlarken veritabanı tablolarını ve varsayılan hesapları oluşturur
VeritabaniServisi.Baslat();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

// Oturum yönetimi yetkilendirmeden önce çalışmalıdır
app.UseSession();
app.UseAuthorization();

// Uygulama açıldığında ilk olarak giriş sayfasını gösterir
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Hesap}/{action=Giris}/{id?}");

app.Run();