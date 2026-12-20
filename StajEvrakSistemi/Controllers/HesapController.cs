using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using StajEvrakSistemi.Data;
using StajEvrakSistemi.Models;

namespace StajEvrakSistemi.Controllers;

public class HesapController : Controller
{
    // Giriş ekranını görüntüler
    [HttpGet]
    public IActionResult Giris() => View();

    // Kullanıcı adı ve şifreyi doğrulayıp oturum açar
    [HttpPost]
    public IActionResult Giris(string? kullaniciAdi, string? sifre)
    {
        kullaniciAdi = (kullaniciAdi ?? string.Empty).Trim();
        sifre = sifre ?? string.Empty;

        if (string.IsNullOrWhiteSpace(kullaniciAdi) || string.IsNullOrWhiteSpace(sifre))
        {
            ViewBag.Hata = "Kullanıcı adı ve şifre alanları boş bırakılamaz.";
            return View();
        }

        string ipAdresi = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Bilinmiyor";
        string hashliSifre = VeritabaniServisi.SifreHashle(sifre);

        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        // Kullanıcı hesabının 5 hatalı deneme sonucu kilitlenip kilitlenmediğini kontrol eder
        var kilitKomut = new SqliteCommand(
            "SELECT KilitliMi FROM GirisKilitleri WHERE KullaniciAdi=@k", baglanti);
        kilitKomut.Parameters.AddWithValue("@k", kullaniciAdi);
        var genelKilit = kilitKomut.ExecuteScalar();

        var kullaniciKilitKomut = new SqliteCommand(
            "SELECT HesapKilitliMi FROM Kullanicilar WHERE KullaniciAdi=@k", baglanti);
        kullaniciKilitKomut.Parameters.AddWithValue("@k", kullaniciAdi);
        var hesapKilit = kullaniciKilitKomut.ExecuteScalar();

        if ((genelKilit != null && Convert.ToInt32(genelKilit) == 1) ||
            (hesapKilit != null && Convert.ToInt32(hesapKilit) == 1))
        {
            BasarisizGirisLogla(baglanti, kullaniciAdi, ipAdresi, "Kilitli hesaba giriş denemesi");
            ViewBag.Hata = "Hesabınız 5 hatalı giriş denemesi nedeniyle kilitlenmiştir!";
            return View();
        }

        // Kullanıcı adı ve şifre özetini veritabanında kontrol eder
        var komut = new SqliteCommand(
            "SELECT Id, AdSoyad, Rol, SifreHash FROM Kullanicilar WHERE KullaniciAdi=@k AND SifreHash=@s",
            baglanti);
        komut.Parameters.AddWithValue("@k", kullaniciAdi);
        komut.Parameters.AddWithValue("@s", hashliSifre);

        using var okuyucu = komut.ExecuteReader();
        if (okuyucu.Read())
        {
            int id = okuyucu.GetInt32(0);
            string adSoyad = okuyucu.IsDBNull(1) ? kullaniciAdi : okuyucu.GetString(1);
            string rol = okuyucu.GetString(2);
            string dbHash = okuyucu.GetString(3);
            okuyucu.Close();

            // Giriş başarılı olduğunda eski hatalı giriş sayaçlarını sıfırlar
            using (var sifirla = new SqliteCommand(@"
                UPDATE Kullanicilar SET HataliGirisSayisi = 0, HesapKilitliMi = 0 WHERE KullaniciAdi=@k;
                DELETE FROM GirisKilitleri WHERE KullaniciAdi=@k;", baglanti))
            {
                sifirla.Parameters.AddWithValue("@k", kullaniciAdi);
                sifirla.ExecuteNonQuery();
            }

            // Kullanıcının rolüne göre Admin veya Öğrenci nesnesi oluşturur
            Kullanici aktifKullanici = rol == "Admin"
                ? new Admin { Id = id, KullaniciAdi = kullaniciAdi, AdSoyad = adSoyad, SifreHash = dbHash }
                : new Ogrenci { Id = id, KullaniciAdi = kullaniciAdi, OgrenciNo = kullaniciAdi, AdSoyad = adSoyad, SifreHash = dbHash };

            // Oturum bilgilerini Session içine kaydeder
            HttpContext.Session.SetString("KullaniciAdi", aktifKullanici.KullaniciAdi);
            HttpContext.Session.SetString("AdSoyad", aktifKullanici.AdSoyad);
            HttpContext.Session.SetString("Rol", aktifKullanici.Rol);
            HttpContext.Session.SetString("KullaniciOzeti", aktifKullanici.OzetBilgiGetir());

            return LocalRedirect(aktifKullanici.AnaSayfaGetir());
        }
        okuyucu.Close();

        // Hatalı giriş denemesini loglar ve hata sayacını 1 artırır
        BasarisizGirisLogla(baglanti, kullaniciAdi, ipAdresi, "Hatalı kullanıcı adı veya şifre");

        var takipKomut = new SqliteCommand(@"
            INSERT INTO GirisKilitleri (KullaniciAdi, HataliGirisSayisi, KilitliMi, SonDenemeTarihi)
            VALUES (@k, 1, 0, @t)
            ON CONFLICT(KullaniciAdi) DO UPDATE SET
                HataliGirisSayisi = HataliGirisSayisi + 1,
                KilitliMi = CASE WHEN HataliGirisSayisi + 1 >= 5 THEN 1 ELSE 0 END,
                SonDenemeTarihi = @t;
            SELECT HataliGirisSayisi FROM GirisKilitleri WHERE KullaniciAdi=@k;", baglanti);
        takipKomut.Parameters.AddWithValue("@k", kullaniciAdi);
        takipKomut.Parameters.AddWithValue("@t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        int guncelHataSayisi = Convert.ToInt32(takipKomut.ExecuteScalar());

        // Kullanıcı veritabanında kayıtlıysa hata sayısını kullanıcı tablosuna da işler
        using (var kullaniciGuncelle = new SqliteCommand(@"
            UPDATE Kullanicilar
            SET HataliGirisSayisi = @sayi,
                HesapKilitliMi = CASE WHEN @sayi >= 5 THEN 1 ELSE 0 END
            WHERE KullaniciAdi=@k;", baglanti))
        {
            kullaniciGuncelle.Parameters.AddWithValue("@sayi", guncelHataSayisi);
            kullaniciGuncelle.Parameters.AddWithValue("@k", kullaniciAdi);
            kullaniciGuncelle.ExecuteNonQuery();
        }

        int kalanHak = 5 - guncelHataSayisi;
        ViewBag.Hata = kalanHak > 0
            ? $"Kullanıcı adı veya şifre hatalı! Kalan deneme hakkınız: {kalanHak}"
            : "Art arda 5 hatalı giriş yaptınız. Hesabınız güvenlik amacıyla kilitlenmiştir!";

        return View();
    }

    // Başarısız giriş denemelerini tarih, IP ve sebep bilgisiyle log tablosuna kaydeder
    private static void BasarisizGirisLogla(SqliteConnection baglanti, string kullaniciAdi, string ipAdresi, string sebep)
    {
        using var logKomut = new SqliteCommand(@"
            INSERT INTO BasarisizGirisLoglari (KullaniciAdi, DenemeTarihi, IpAdresi, Sebep)
            VALUES (@k, @t, @ip, @s)", baglanti);
        logKomut.Parameters.AddWithValue("@k", kullaniciAdi);
        logKomut.Parameters.AddWithValue("@t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        logKomut.Parameters.AddWithValue("@ip", ipAdresi);
        logKomut.Parameters.AddWithValue("@s", sebep);
        logKomut.ExecuteNonQuery();
    }

    // Kayıt sayfasını görüntüler
    [HttpGet]
    public IActionResult KayitOl() => View();

    // Yeni öğrenci hesabını veritabanına kaydeder
    [HttpPost]
    public IActionResult KayitOl(string? kullaniciAdi, string? adSoyad, string? sifre)
    {
        kullaniciAdi = (kullaniciAdi ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(kullaniciAdi) || string.IsNullOrWhiteSpace(sifre))
        {
            ViewBag.Hata = "Öğrenci numarası ve şifre zorunludur.";
            return View();
        }

        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        // Aynı kullanıcı adıyla daha önce kayıt yapılıp yapılmadığını kontrol eder
        var kontrol = new SqliteCommand("SELECT COUNT(*) FROM Kullanicilar WHERE KullaniciAdi=@k", baglanti);
        kontrol.Parameters.AddWithValue("@k", kullaniciAdi);
        if (Convert.ToInt32(kontrol.ExecuteScalar()) > 0)
        {
            ViewBag.Hata = "Bu öğrenci numarası / kullanıcı adı zaten kayıtlı!";
            return View();
        }

        var yeniOgrenci = new Ogrenci
        {
            KullaniciAdi = kullaniciAdi,
            OgrenciNo = kullaniciAdi,
            AdSoyad = adSoyad?.Trim() ?? string.Empty,
            SifreHash = VeritabaniServisi.SifreHashle(sifre)
        };

        var ekle = new SqliteCommand(
            "INSERT INTO Kullanicilar (KullaniciAdi, AdSoyad, SifreHash, Rol) VALUES (@k, @ad, @s, @rol)",
            baglanti);
        ekle.Parameters.AddWithValue("@k", yeniOgrenci.KullaniciAdi);
        ekle.Parameters.AddWithValue("@ad", yeniOgrenci.AdSoyad);
        ekle.Parameters.AddWithValue("@s", yeniOgrenci.SifreHash);
        ekle.Parameters.AddWithValue("@rol", yeniOgrenci.Rol);
        ekle.ExecuteNonQuery();
        using (var kilitTemizle = new SqliteCommand("DELETE FROM GirisKilitleri WHERE KullaniciAdi=@k", baglanti))
        {
            kilitTemizle.Parameters.AddWithValue("@k", yeniOgrenci.KullaniciAdi);
            kilitTemizle.ExecuteNonQuery();
        }
        TempData["Mesaj"] = $"Kaydınız oluşturuldu! ({yeniOgrenci.OzetBilgiGetir()})";
        return RedirectToAction("Giris");
    }

    // Oturumu sonlandırır ve oturum çerezini siler
    public IActionResult Cikis()
    {
        HttpContext.Session.Clear();
        Response.Cookies.Delete(".AspNetCore.Session");
        return RedirectToAction("Giris");
    }
}