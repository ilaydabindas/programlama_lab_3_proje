using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using StajEvrakSistemi.Data;
using StajEvrakSistemi.Filters;
using StajEvrakSistemi.Models;
using StajEvrakSistemi.Services;
using System.IO;
using System.Linq;
using System;

namespace StajEvrakSistemi.Controllers;

// Yalnızca Öğrenci rolündeki kullanıcıların sayfaya erişebilmesini sağlar (yetkisiz erişimde 403 döner)
[RolYetki("Ogrenci")]
public class OgrenciController : Controller
{
    private readonly IBelgeOkuyucuServisi _belgeOkuyucu;
    private readonly IFormAktarimServisi _formServisi;

    public OgrenciController(IBelgeOkuyucuServisi belgeOkuyucu, IFormAktarimServisi formServisi)
    {
        _belgeOkuyucu = belgeOkuyucu;
        _formServisi = formServisi;
    }

    [HttpGet]
    public IActionResult Index()
    {
        var ogrenciNo = HttpContext.Session.GetString("KullaniciAdi") ?? string.Empty;
        StajBasvurusu? basvuru = null;

        // Öğrencinin daha önce yaptığı bir başvuru var mı kontrol et
        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            var komut = new SqliteCommand(BasvuruSecSorgusu(), baglanti);
            komut.Parameters.AddWithValue("@no", ogrenciNo);
            using var okuyucu = komut.ExecuteReader();

            if (okuyucu.Read())
            {
                basvuru = BasvuruOkuyucudanGetir(okuyucu, bosAdMetni: "Belirtilmemiş");
            }
        }

        ViewBag.KullaniciOzeti = HttpContext.Session.GetString("KullaniciOzeti");
        ViewBag.BasvuruOzeti = basvuru?.OzetBilgiGetir();
        return View(basvuru);
    }

    [HttpGet]
    public IActionResult EvrakYukle()
    {
        TempData.Remove("Hata");

        var ogrenciNo = HttpContext.Session.GetString("KullaniciAdi") ?? string.Empty;
        StajBasvurusu? mevcutBasvuru = null;

        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            var komut = new SqliteCommand(BasvuruSecSorgusu(), baglanti);
            komut.Parameters.AddWithValue("@no", ogrenciNo);
            using var okuyucu = komut.ExecuteReader();

            if (okuyucu.Read())
            {
                string statu = okuyucu.GetString(40);

                // GÜVENLİK: Öğrencinin başvurusu Tamamlandı ise sayfaya girmesini engelle
                if (statu == "Tamamlandı")
                {
                    TempData["Hata"] = "Başvurunuz 'Tamamlandı' statüsüne geçtiği için yeni evrak yükleyemez veya mevcut bilgilerinizde değişiklik yapamazsınız.";
                    return RedirectToAction("Index");
                }

                // Statü uygunsa (düzeltme yapılıyorsa) mevcut bilgileri ekrana göndermek için doldur
                mevcutBasvuru = BasvuruOkuyucudanGetir(okuyucu, bosAdMetni: "");
            }
        }

        // Mevcut başvuru varsa içini dolu olarak, ilk kez giriyorsa boş olarak sayfaya gönderir
        return View(mevcutBasvuru);
    }

    [HttpPost]
    public async Task<IActionResult> EvrakYukle(
        StajBasvurusu formVerisi,
        string[]? secilenGunler,
        IFormFile? evrakBelgesi)
    {
        var ogrenciNo = HttpContext.Session.GetString("KullaniciAdi") ?? string.Empty;
        formVerisi.OgrenciNo = ogrenciNo;

        // Günler checkbox dizisi olarak gelirse virgülle birleştirir, tek metin gelirse mevcut halini korur
        if (secilenGunler != null && secilenGunler.Length > 0)
        {
            formVerisi.StajGunleri = string.Join(", ", secilenGunler);
        }

        bool ilkBasvuruMu = true;
        string? mevcutStatu = null;
        string? eskiDosyaAdi = null;

        // 1. Veritabanında mevcut kayıt, statü ve varsa daha önce yüklenmiş dosya adını çek
        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            var kontrolKomut = new SqliteCommand("SELECT Statu, DosyaAdi FROM Basvurular WHERE OgrenciNo=@no", baglanti);
            kontrolKomut.Parameters.AddWithValue("@no", ogrenciNo);

            using var okuyucu = kontrolKomut.ExecuteReader();
            if (okuyucu.Read())
            {
                ilkBasvuruMu = false;
                mevcutStatu = okuyucu.IsDBNull(0) ? null : okuyucu.GetString(0);
                eskiDosyaAdi = okuyucu.IsDBNull(1) ? null : okuyucu.GetString(1);
            }
        }

        // GÜVENLİK KONTROLÜ
        if (mevcutStatu == "Tamamlandı")
        {
            TempData["Hata"] = "Başvurunuz 'Tamamlandı' statüsünde olduğu için güncelleme işlemi reddedildi.";
            return RedirectToAction("Index");
        }

        // Google Form URL'sinin geçerli ve erişilebilir olduğunu kontrol et
        var (urlGecerli, urlMesaj) = await _formServisi.UrlGecerliMiAsync(formVerisi.GoogleFormUrl);
        if (!urlGecerli)
        {
            formVerisi.DosyaAdi = eskiDosyaAdi ?? string.Empty;
            TempData["GoogleFormPopupHata"] = urlMesaj;
            TempData["Hata"] = urlMesaj;
            ViewBag.DogrulamaHatalari = new List<string> { urlMesaj };
            return View(formVerisi);
        }

        // 2. İlk başvuruysa ve evrak yüklenmemişse işlemi durdur
        if (ilkBasvuruMu && (evrakBelgesi == null || evrakBelgesi.Length == 0))
        {
            string hata = "İlk başvurunuzda staj evrakınızı yüklemeniz zorunludur.";
            TempData["Hata"] = hata;
            ViewBag.DogrulamaHatalari = new List<string> { hata };
            return View(formVerisi);
        }

        var klasorYolu = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
        if (!Directory.Exists(klasorYolu))
        {
            Directory.CreateDirectory(klasorYolu);
        }

        string analizRaporu = "";
        string benzersizDosyaAdi = "";
        string yeniDosyaYolu = "";
        string kontrolEdilecekDosyaYolu = "";
        string kontrolEdilecekUzanti = "";

        // 3. Yeni dosya yüklendiyse kaydet ve onu analize hazırla; yüklenmediyse eski dosyayı analize hazırla
        if (evrakBelgesi != null && evrakBelgesi.Length > 0)
        {
            var izinVerilenUzantilar = new[] { ".pdf", ".doc", ".docx", ".jpg", ".jpeg", ".png" };
            kontrolEdilecekUzanti = Path.GetExtension(evrakBelgesi.FileName).ToLowerInvariant();

            if (!izinVerilenUzantilar.Contains(kontrolEdilecekUzanti))
            {
                formVerisi.DosyaAdi = eskiDosyaAdi ?? string.Empty;
                string hata = "Geçersiz format! Staj belgesi yalnızca Word (.doc/.docx), PDF, JPEG ve PNG formatında kabul edilir.";
                TempData["Hata"] = hata;
                ViewBag.DogrulamaHatalari = new List<string> { hata };
                return View(formVerisi);
            }

            benzersizDosyaAdi = $"{ogrenciNo}_{Guid.NewGuid():N}{kontrolEdilecekUzanti}";
            yeniDosyaYolu = Path.Combine(klasorYolu, benzersizDosyaAdi);
            kontrolEdilecekDosyaYolu = yeniDosyaYolu;

            using (var stream = new FileStream(yeniDosyaYolu, FileMode.Create))
            {
                await evrakBelgesi.CopyToAsync(stream);
            }
        }
        else if (!string.IsNullOrEmpty(eskiDosyaAdi))
        {
            // Yeni dosya yüklenmediyse mevcut dosyayı sunucudan bul
            kontrolEdilecekDosyaYolu = Path.Combine(klasorYolu, eskiDosyaAdi);
            kontrolEdilecekUzanti = Path.GetExtension(eskiDosyaAdi).ToLowerInvariant();
        }

        // 4. Belge metnini oku ve formdaki (güncellenmiş) bilgilerle karşılaştır
        Ek16OkumaSonucu okumaSonucu;
        if (!string.IsNullOrEmpty(kontrolEdilecekDosyaYolu) && System.IO.File.Exists(kontrolEdilecekDosyaYolu))
        {
            okumaSonucu = await _belgeOkuyucu.BelgeyiAnalizEtAsync(kontrolEdilecekDosyaYolu, kontrolEdilecekUzanti);
        }
        else
        {
            okumaSonucu = new Ek16OkumaSonucu { OkumaBasarili = false };
        }

        // Test veri setindeki 12 sütunluk resmi öğrenci kaydını çek ve tüm kurallara göre doğrula
        var testKaydi = TestVerisiGetir(ogrenciNo);
        var dogrulama = DogrulamaMotoru.Dogrula(formVerisi, testKaydi, okumaSonucu);

        // Doğrulama veya belge karşılaştırma hatası varsa kayıt yapılmaz, yeni yüklenen dosya silinir
        if (!dogrulama.GecerliMi)
        {
            if (!string.IsNullOrEmpty(yeniDosyaYolu) && System.IO.File.Exists(yeniDosyaYolu))
            {
                System.IO.File.Delete(yeniDosyaYolu);
            }

            formVerisi.DosyaAdi = eskiDosyaAdi ?? string.Empty;
            TempData["Hata"] = string.Join(" | ", dogrulama.Hatalar);
            ViewBag.DogrulamaHatalari = dogrulama.Hatalar;
            ViewBag.DogrulamaUyarilari = dogrulama.Uyarilar;
            ViewBag.OnerilenTeslimTarihi = dogrulama.OnerilenTeslimTarihi;
            ViewBag.MuhendisBolumuSor = dogrulama.MuhendisBolumuSorulsunMu;
            ViewBag.OkumaYontemi = okumaSonucu.KullanilanYontem;
            return View(formVerisi);
        }

        // Hesaplanan iş günü, devam edilmeyen günler ve analiz raporunu hazırla
        formVerisi.StajGunSayisi = dogrulama.HesaplananIsGunu;
        formVerisi.DevamEtmedigiGunler = dogrulama.DevamEtmedigiGunler;
        formVerisi.TeslimTarihi = string.IsNullOrWhiteSpace(formVerisi.TeslimTarihi)
            ? DateTime.Today.ToString("yyyy-MM-dd")
            : formVerisi.TeslimTarihi;

        analizRaporu =
            $"Okuma Yöntemi: {okumaSonucu.KullanilanYontem} | " +
            $"İşveren İmza/Kaşe: {(okumaSonucu.IsverenKaseImzaVarMi ? "Var" : "Eksik")} | " +
            $"Öğrenci Onayı: {(okumaSonucu.OgrenciOnayiBosMu ? "Boş (Uygun)" : "Dolu")} | " +
            $"Danışman Onayı: {(okumaSonucu.DanismanOnayiBosMu ? "Boş (Uygun)" : "Dolu")} | " +
            dogrulama.OzetRaporMetni;
        formVerisi.OcrRaporu = analizRaporu;

        // 5. Başvuruyu tüm detaylarıyla veritabanına kaydet veya güncelle
        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();

            if (!ilkBasvuruMu)
            {
                string guncelleSorgu = @"
                    UPDATE Basvurular SET
                        AdSoyad=@ad, TcKimlik=@tc, Uyruk=@uyruk, DogumTarihi=@dogum, OkuduguBolum=@bolum,
                        TeslimYili=@yil, OncekiStajGunSayisi=@onceki, SaglikYardimiStatusu=@saglik,
                        Telefon=@tel, Eposta=@ep, Adres=@adres,
                        IsletmeAdi=@isAd, IsletmeHizmetAlani=@isHiz, IsletmeTelefon=@isTel,
                        IsletmeFax=@isFax, IsletmeEposta=@isEp, IsletmeWeb=@isWeb, IsletmeAdresi=@isAdr,
                        YurtdisiStajiMi=@yurt, HaftaSonuCalisiliyorMu=@hsonu, CalisanSayisi=@calisan,
                        UcretAliyorMu=@ucret, BaslangicTarihi=@bas, BitisTarihi=@bit, TeslimTarihi=@teslim,
                        StajGunSayisi=@gunSayi, StajGunleri=@gunler, DevamEtmedigiGunler=@devam,
                        MuhendisSayisi=@muh, MuhendisBolumu=@muhBolum,
                        IsverenAdSoyad=@isvAd, IsverenUnvan=@isvUnvan, IsverenEposta=@isvEp, IsverenTelefon=@isvTel,
                        GoogleFormUrl=@url, GoogleFormGonderildiMi=0, OcrRaporu=@ocr,
                        Statu='İnceleniyor', HataMesaji=''";

                if (!string.IsNullOrEmpty(benzersizDosyaAdi))
                {
                    guncelleSorgu += ", DosyaAdi=@dosya";
                }

                guncelleSorgu += " WHERE OgrenciNo=@no";

                var guncelleKomut = new SqliteCommand(guncelleSorgu, baglanti);
                BasvuruParametreleriniEkle(guncelleKomut, formVerisi, ogrenciNo);

                if (!string.IsNullOrEmpty(benzersizDosyaAdi))
                {
                    guncelleKomut.Parameters.AddWithValue("@dosya", benzersizDosyaAdi);
                }

                guncelleKomut.ExecuteNonQuery();

                // Yeni evrak yüklendiyse eski fiziksel dosyayı sunucudan sil
                if (!string.IsNullOrEmpty(benzersizDosyaAdi) && !string.IsNullOrEmpty(eskiDosyaAdi) && eskiDosyaAdi != benzersizDosyaAdi)
                {
                    var eskiYol = Path.Combine(klasorYolu, eskiDosyaAdi);
                    if (System.IO.File.Exists(eskiYol))
                    {
                        System.IO.File.Delete(eskiYol);
                    }
                }
            }
            else
            {
                var ekleKomut = new SqliteCommand(@"
                    INSERT INTO Basvurular (
                        OgrenciNo, AdSoyad, TcKimlik, Uyruk, DogumTarihi, OkuduguBolum,
                        TeslimYili, OncekiStajGunSayisi, SaglikYardimiStatusu, Telefon, Eposta, Adres,
                        IsletmeAdi, IsletmeHizmetAlani, IsletmeTelefon, IsletmeFax, IsletmeEposta,
                        IsletmeWeb, IsletmeAdresi, YurtdisiStajiMi, HaftaSonuCalisiliyorMu,
                        CalisanSayisi, UcretAliyorMu, BaslangicTarihi, BitisTarihi, TeslimTarihi,
                        StajGunSayisi, StajGunleri, DevamEtmedigiGunler, MuhendisSayisi, MuhendisBolumu,
                        IsverenAdSoyad, IsverenUnvan, IsverenEposta, IsverenTelefon,
                        GoogleFormUrl, GoogleFormGonderildiMi, DosyaAdi, OcrRaporu, Statu, HataMesaji, OlusturulmaTarihi
                    ) VALUES (
                        @no, @ad, @tc, @uyruk, @dogum, @bolum,
                        @yil, @onceki, @saglik, @tel, @ep, @adres,
                        @isAd, @isHiz, @isTel, @isFax, @isEp,
                        @isWeb, @isAdr, @yurt, @hsonu,
                        @calisan, @ucret, @bas, @bit, @teslim,
                        @gunSayi, @gunler, @devam, @muh, @muhBolum,
                        @isvAd, @isvUnvan, @isvEp, @isvTel,
                        @url, 0, @dosya, @ocr, 'İnceleniyor', '', @tarih
                    )", baglanti);

                BasvuruParametreleriniEkle(ekleKomut, formVerisi, ogrenciNo);
                ekleKomut.Parameters.AddWithValue("@dosya", benzersizDosyaAdi);
                ekleKomut.Parameters.AddWithValue("@tarih", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

                ekleKomut.ExecuteNonQuery();
            }
        }

        TempData.Remove("Hata");
        TempData["Mesaj"] = $"Staj bilgi formunuz ve evrakınız başarıyla sisteme kaydedildi. {analizRaporu}";
        return RedirectToAction("Index");
    }

    // Tamamlandı statüsünde olmayan başvuruyu öğrencinin silmesini sağlar
    [HttpPost]
    public IActionResult BasvuruSil()
    {
        var ogrenciNo = HttpContext.Session.GetString("KullaniciAdi") ?? string.Empty;
        string? mevcutStatu = null;
        string? dosyaAdi = null;

        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            using var kontrol = new SqliteCommand("SELECT Statu, DosyaAdi FROM Basvurular WHERE OgrenciNo=@no", baglanti);
            kontrol.Parameters.AddWithValue("@no", ogrenciNo);
            using var okuyucu = kontrol.ExecuteReader();
            if (!okuyucu.Read())
                return RedirectToAction("Index");

            mevcutStatu = okuyucu.IsDBNull(0) ? null : okuyucu.GetString(0);
            dosyaAdi = okuyucu.IsDBNull(1) ? null : okuyucu.GetString(1);
        }

        if (mevcutStatu == "Tamamlandı")
        {
            TempData["Hata"] = "Başvurunuz 'Tamamlandı' statüsünde olduğu için silinemez.";
            return RedirectToAction("Index");
        }

        if (!string.IsNullOrEmpty(dosyaAdi))
        {
            var yol = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", dosyaAdi);
            if (System.IO.File.Exists(yol))
                System.IO.File.Delete(yol);
        }

        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            using var silKomut = new SqliteCommand("DELETE FROM Basvurular WHERE OgrenciNo=@no", baglanti);
            silKomut.Parameters.AddWithValue("@no", ogrenciNo);
            silKomut.ExecuteNonQuery();
        }

        TempData["Mesaj"] = "Başvurunuz başarıyla silindi.";
        return RedirectToAction("Index");
    }

    // Arayüzden anlık Google Form URL kontrolü yapmak için JSON yanıt döndürür
    [HttpGet]
    public async Task<IActionResult> GoogleFormUrlKontrol(string url)
    {
        var (gecerli, mesaj) = await _formServisi.UrlGecerliMiAsync(url);
        return Json(new { gecerli, mesaj });
    }

    // Başvuru tablosundaki tüm sütunları okuyan ortak sorgu
    private static string BasvuruSecSorgusu() => @"
        SELECT Id, OgrenciNo, AdSoyad, TcKimlik, Uyruk, DogumTarihi, OkuduguBolum,
               TeslimYili, OncekiStajGunSayisi, SaglikYardimiStatusu, Telefon, Eposta, Adres,
               IsletmeAdi, IsletmeHizmetAlani, IsletmeTelefon, IsletmeFax, IsletmeEposta,
               IsletmeWeb, IsletmeAdresi, YurtdisiStajiMi, HaftaSonuCalisiliyorMu,
               CalisanSayisi, UcretAliyorMu, BaslangicTarihi, BitisTarihi, TeslimTarihi,
               StajGunSayisi, StajGunleri, DevamEtmedigiGunler, MuhendisSayisi, MuhendisBolumu,
               IsverenAdSoyad, IsverenUnvan, IsverenEposta, IsverenTelefon, DosyaAdi,
               GoogleFormUrl, GoogleFormGonderildiMi, OcrRaporu, Statu, HataMesaji
        FROM Basvurular
        WHERE OgrenciNo=@no";

    // Veritabanından okunan satırı StajBasvurusu nesnesine aktarır
    private static StajBasvurusu BasvuruOkuyucudanGetir(SqliteDataReader okuyucu, string bosAdMetni) => new()
    {
        Id = okuyucu.GetInt32(0),
        OgrenciNo = okuyucu.GetString(1),
        AdSoyad = okuyucu.IsDBNull(2) ? bosAdMetni : okuyucu.GetString(2),
        TcKimlik = okuyucu.IsDBNull(3) ? "" : okuyucu.GetString(3),
        Uyruk = okuyucu.IsDBNull(4) ? "" : okuyucu.GetString(4),
        DogumTarihi = okuyucu.IsDBNull(5) ? "" : okuyucu.GetString(5),
        OkuduguBolum = okuyucu.IsDBNull(6) ? "" : okuyucu.GetString(6),
        TeslimYili = okuyucu.IsDBNull(7) ? "" : okuyucu.GetString(7),
        OncekiStajGunSayisi = okuyucu.IsDBNull(8) ? 0 : okuyucu.GetInt32(8),
        SaglikYardimiStatusu = okuyucu.IsDBNull(9) ? "" : okuyucu.GetString(9),
        Telefon = okuyucu.IsDBNull(10) ? "" : okuyucu.GetString(10),
        Eposta = okuyucu.IsDBNull(11) ? "" : okuyucu.GetString(11),
        Adres = okuyucu.IsDBNull(12) ? "" : okuyucu.GetString(12),
        IsletmeAdi = okuyucu.IsDBNull(13) ? "" : okuyucu.GetString(13),
        IsletmeHizmetAlani = okuyucu.IsDBNull(14) ? "" : okuyucu.GetString(14),
        IsletmeTelefon = okuyucu.IsDBNull(15) ? "" : okuyucu.GetString(15),
        IsletmeFax = okuyucu.IsDBNull(16) ? "" : okuyucu.GetString(16),
        IsletmeEposta = okuyucu.IsDBNull(17) ? "" : okuyucu.GetString(17),
        IsletmeWeb = okuyucu.IsDBNull(18) ? "" : okuyucu.GetString(18),
        IsletmeAdresi = okuyucu.IsDBNull(19) ? "" : okuyucu.GetString(19),
        YurtdisiStajiMi = okuyucu.IsDBNull(20) ? "H" : okuyucu.GetString(20),
        HaftaSonuCalisiliyorMu = okuyucu.IsDBNull(21) ? "H" : okuyucu.GetString(21),
        CalisanSayisi = okuyucu.IsDBNull(22) ? 0 : okuyucu.GetInt32(22),
        UcretAliyorMu = okuyucu.IsDBNull(23) ? "H" : okuyucu.GetString(23),
        BaslangicTarihi = okuyucu.IsDBNull(24) ? "" : okuyucu.GetString(24),
        BitisTarihi = okuyucu.IsDBNull(25) ? "" : okuyucu.GetString(25),
        TeslimTarihi = okuyucu.IsDBNull(26) ? "" : okuyucu.GetString(26),
        StajGunSayisi = okuyucu.IsDBNull(27) ? 0 : okuyucu.GetInt32(27),
        StajGunleri = okuyucu.IsDBNull(28) ? "" : okuyucu.GetString(28),
        DevamEtmedigiGunler = okuyucu.IsDBNull(29) ? "" : okuyucu.GetString(29),
        MuhendisSayisi = okuyucu.IsDBNull(30) ? 0 : okuyucu.GetInt32(30),
        MuhendisBolumu = okuyucu.IsDBNull(31) ? "" : okuyucu.GetString(31),
        IsverenAdSoyad = okuyucu.IsDBNull(32) ? "" : okuyucu.GetString(32),
        IsverenUnvan = okuyucu.IsDBNull(33) ? "" : okuyucu.GetString(33),
        IsverenEposta = okuyucu.IsDBNull(34) ? "" : okuyucu.GetString(34),
        IsverenTelefon = okuyucu.IsDBNull(35) ? "" : okuyucu.GetString(35),
        DosyaAdi = okuyucu.IsDBNull(36) ? "" : okuyucu.GetString(36),
        GoogleFormUrl = okuyucu.IsDBNull(37) ? "" : okuyucu.GetString(37),
        GoogleFormGonderildiMi = !okuyucu.IsDBNull(38) && okuyucu.GetInt32(38) == 1,
        OcrRaporu = okuyucu.IsDBNull(39) ? "" : okuyucu.GetString(39),
        Statu = okuyucu.GetString(40),
        HataMesaji = okuyucu.IsDBNull(41) ? "" : okuyucu.GetString(41)
    };

    // INSERT ve UPDATE sorguları için ortak SQL parametrelerini doldurur
    private static void BasvuruParametreleriniEkle(SqliteCommand komut, StajBasvurusu b, string ogrenciNo)
    {
        komut.Parameters.AddWithValue("@no", ogrenciNo);
        komut.Parameters.AddWithValue("@ad", string.IsNullOrWhiteSpace(b.AdSoyad) ? "Belirtilmemiş" : b.AdSoyad);
        komut.Parameters.AddWithValue("@tc", b.TcKimlik ?? "");
        komut.Parameters.AddWithValue("@uyruk", b.Uyruk ?? "");
        komut.Parameters.AddWithValue("@dogum", b.DogumTarihi ?? "");
        komut.Parameters.AddWithValue("@bolum", b.OkuduguBolum ?? "");
        komut.Parameters.AddWithValue("@yil", b.TeslimYili ?? "");
        komut.Parameters.AddWithValue("@onceki", b.OncekiStajGunSayisi);
        komut.Parameters.AddWithValue("@saglik", b.SaglikYardimiStatusu ?? "");
        komut.Parameters.AddWithValue("@tel", b.Telefon ?? "");
        komut.Parameters.AddWithValue("@ep", b.Eposta ?? "");
        komut.Parameters.AddWithValue("@adres", b.Adres ?? "");
        komut.Parameters.AddWithValue("@isAd", b.IsletmeAdi ?? "");
        komut.Parameters.AddWithValue("@isHiz", b.IsletmeHizmetAlani ?? "");
        komut.Parameters.AddWithValue("@isTel", b.IsletmeTelefon ?? "");
        komut.Parameters.AddWithValue("@isFax", b.IsletmeFax ?? "");
        komut.Parameters.AddWithValue("@isEp", b.IsletmeEposta ?? "");
        komut.Parameters.AddWithValue("@isWeb", b.IsletmeWeb ?? "");
        komut.Parameters.AddWithValue("@isAdr", b.IsletmeAdresi ?? "");
        komut.Parameters.AddWithValue("@yurt", string.IsNullOrWhiteSpace(b.YurtdisiStajiMi) ? "H" : b.YurtdisiStajiMi);
        komut.Parameters.AddWithValue("@hsonu", string.IsNullOrWhiteSpace(b.HaftaSonuCalisiliyorMu) ? "H" : b.HaftaSonuCalisiliyorMu);
        komut.Parameters.AddWithValue("@calisan", b.CalisanSayisi);
        komut.Parameters.AddWithValue("@ucret", string.IsNullOrWhiteSpace(b.UcretAliyorMu) ? "H" : b.UcretAliyorMu);
        komut.Parameters.AddWithValue("@bas", b.BaslangicTarihi ?? "");
        komut.Parameters.AddWithValue("@bit", b.BitisTarihi ?? "");
        komut.Parameters.AddWithValue("@teslim", b.TeslimTarihi ?? "");
        komut.Parameters.AddWithValue("@gunSayi", b.StajGunSayisi);
        komut.Parameters.AddWithValue("@gunler", b.StajGunleri ?? "");
        komut.Parameters.AddWithValue("@devam", b.DevamEtmedigiGunler ?? "");
        komut.Parameters.AddWithValue("@muh", b.MuhendisSayisi);
        komut.Parameters.AddWithValue("@muhBolum", b.MuhendisBolumu ?? "");
        komut.Parameters.AddWithValue("@isvAd", b.IsverenAdSoyad ?? "");
        komut.Parameters.AddWithValue("@isvUnvan", b.IsverenUnvan ?? "");
        komut.Parameters.AddWithValue("@isvEp", b.IsverenEposta ?? "");
        komut.Parameters.AddWithValue("@isvTel", b.IsverenTelefon ?? "");
        komut.Parameters.AddWithValue("@url", b.GoogleFormUrl ?? "");
        komut.Parameters.AddWithValue("@ocr", b.OcrRaporu ?? "");
    }

    // Test veri setinden öğrencinin 12 sütunluk resmi kaydını getirir
    private static TestOgrenciKaydi? TestVerisiGetir(string ogrenciNo)
    {
        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        using var komut = new SqliteCommand(@"
            SELECT OgrenciNo, AdSoyad, TcKimlik, Uyruk, DogumTarihi, IkametgahAdresi,
                   Bolum, TeslimYili, OncekiStajGunSayisi, Eposta, TelefonNo, SaglikYardimi
            FROM TestVeriSeti
            WHERE OgrenciNo = @no", baglanti);
        komut.Parameters.AddWithValue("@no", ogrenciNo);

        using var r = komut.ExecuteReader();
        if (!r.Read()) return null;

        return new TestOgrenciKaydi
        {
            OgrenciNo = r.IsDBNull(0) ? "" : r.GetString(0),
            AdSoyad = r.IsDBNull(1) ? "" : r.GetString(1),
            TcKimlik = r.IsDBNull(2) ? "" : r.GetString(2),
            Uyruk = r.IsDBNull(3) ? "" : r.GetString(3),
            DogumTarihi = r.IsDBNull(4) ? "" : r.GetString(4),
            IkametgahAdresi = r.IsDBNull(5) ? "" : r.GetString(5),
            Bolum = r.IsDBNull(6) ? "" : r.GetString(6),
            TeslimYili = r.IsDBNull(7) ? "" : r.GetString(7),
            OncekiStajGunSayisi = r.IsDBNull(8) ? "" : r.GetString(8),
            Eposta = r.IsDBNull(9) ? "" : r.GetString(9),
            TelefonNo = r.IsDBNull(10) ? "" : r.GetString(10),
            SaglikYardimi = r.IsDBNull(11) ? "" : r.GetString(11)
        };
    }
}