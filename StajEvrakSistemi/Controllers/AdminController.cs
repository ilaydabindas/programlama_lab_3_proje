using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using StajEvrakSistemi.Data;
using StajEvrakSistemi.Filters;
using StajEvrakSistemi.Models;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using System;

namespace StajEvrakSistemi.Controllers;

// Giriş yapan kullanıcının Admin rolünde olup olmadığını Session'dan kontrol eder
// Admin değilse yetkisiz erişimi engelle (403) ve giriş sayfasına geri gönder
[RolYetki("Admin")]
public class AdminController : Controller
{
    private readonly IFormAktarimServisi _formServisi;
    private readonly IBelgeUretici _belgeUretici;

    public AdminController(IFormAktarimServisi formServisi, IBelgeUretici belgeUretici)
    {
        _formServisi = formServisi;
        _belgeUretici = belgeUretici;
    }

    public IActionResult Index(string? arama, string? statu, string? bolum, string? sekme)
    {
        // Tüm öğrenci başvurularını ekrana basmak için veritabanından çekiyoruz
        var basvurular = TumBasvurulariGetir();

        ViewBag.KullaniciOzeti = HttpContext.Session.GetString("KullaniciOzeti");
        ViewBag.Arama = arama ?? string.Empty;
        ViewBag.SeciliStatu = statu ?? string.Empty;
        ViewBag.SeciliBolum = bolum ?? string.Empty;
        ViewBag.AktifSekme = string.IsNullOrWhiteSpace(sekme) ? "tumu" : sekme;

        ViewBag.Bolumler = basvurular
            .Select(b => b.OkuduguBolum)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct()
            .OrderBy(b => b)
            .ToList();

        ViewBag.TamamlananSayisi = basvurular.Count(b => b.Statu == "Tamamlandı");
        ViewBag.ToplamSayi = basvurular.Count;

        // Arama, statü, bölüm ve sekme (Aktif / Tamamlandı) filtrelerini uygular
        IEnumerable<StajBasvurusu> filtreli = basvurular;

        if (sekme == "tamamlandi")
        {
            filtreli = filtreli.Where(b => b.Statu == "Tamamlandı");
        }
        else if (!string.IsNullOrWhiteSpace(statu))
        {
            filtreli = filtreli.Where(b => b.Statu == statu);
        }

        if (!string.IsNullOrWhiteSpace(bolum))
        {
            filtreli = filtreli.Where(b => string.Equals(b.OkuduguBolum, bolum, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(arama))
        {
            string aranan = arama.Trim();
            filtreli = filtreli.Where(b =>
                b.OgrenciNo.Contains(aranan, StringComparison.OrdinalIgnoreCase) ||
                b.AdSoyad.Contains(aranan, StringComparison.OrdinalIgnoreCase) ||
                b.IsletmeAdi.Contains(aranan, StringComparison.OrdinalIgnoreCase));
        }

        return View(filtreli.ToList());
    }

    [HttpGet]
    public IActionResult Duzenle(int id)
    {
        var basvuru = BasvuruGetirById(id);
        if (basvuru != null)
        {
            return View(basvuru);
        }
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> Duzenle(int id, string statu, string? hataMesaji = null)
    {
        var basvuru = BasvuruGetirById(id);
        if (basvuru == null)
        {
            return RedirectToAction("Index");
        }

        // Onaylanan belgeler otomatik olarak Tamamlandı statüsüne geçer
        if (statu == "Onaylandı")
        {
            statu = "Tamamlandı";
        }

        bool googleFormGonderildi = basvuru.GoogleFormGonderildiMi;

        // Belge Tamamlandı statüsüne geçtiğinde Google Form'u otomatik olarak doldurur
        if (statu == "Tamamlandı" && !googleFormGonderildi && !string.IsNullOrWhiteSpace(basvuru.GoogleFormUrl))
        {
            var (basarili, mesaj) = await _formServisi.FormuOtomatikDoldurAsync(basvuru);
            if (basarili)
            {
                googleFormGonderildi = true;
                TempData["Mesaj"] = $"Başvuru tamamlandı. {mesaj}";
            }
            else
            {
                TempData["Hata"] = $"Başvuru tamamlandı ancak Google Form aktarımı başarısız oldu: {mesaj}";
            }
        }
        else
        {
            TempData["Mesaj"] = $"Başvuru statüsü '{statu}' olarak güncellendi.";
        }

        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        // Adminin formdan seçtiği yeni statüyü veritabanında güncelle
        using var komut = new SqliteCommand(
            "UPDATE Basvurular SET Statu=@s, HataMesaji=@h, GoogleFormGonderildiMi=@gf WHERE Id=@id",
            baglanti);
        komut.Parameters.AddWithValue("@s", statu);
        komut.Parameters.AddWithValue("@h", hataMesaji ?? string.Empty);
        komut.Parameters.AddWithValue("@gf", googleFormGonderildi ? 1 : 0);
        komut.Parameters.AddWithValue("@id", id);
        komut.ExecuteNonQuery();

        return RedirectToAction("Index");
    }

    public IActionResult Sil(int id)
    {
        var basvuru = BasvuruGetirById(id);

        // Kayda ait yüklenmiş evrak varsa sunucudan da temizler
        if (basvuru != null && !string.IsNullOrEmpty(basvuru.DosyaAdi))
        {
            var dosyaYolu = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", basvuru.DosyaAdi);
            if (System.IO.File.Exists(dosyaYolu))
            {
                System.IO.File.Delete(dosyaYolu);
            }
        }

        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        // İşlemi tamamen biten veya iptal edilen evrak kaydını sistemden sil
        using var komut = new SqliteCommand("DELETE FROM Basvurular WHERE Id=@id", baglanti);
        komut.Parameters.AddWithValue("@id", id);
        komut.ExecuteNonQuery();

        TempData["Mesaj"] = "Başvuru kaydı başarıyla silindi.";
        return RedirectToAction("Index");
    }

    // Tamamlandı statüsündeki başvurulardan otomatik EK-17 Excel dosyası oluşturup indirir
    [HttpGet]
    public IActionResult Ek17Indir(string? bolum, string? donem)
    {
        var tamamlananlar = TumBasvurulariGetir()
            .Where(b => b.Statu == "Tamamlandı")
            .ToList();

        if (!string.IsNullOrWhiteSpace(bolum))
        {
            tamamlananlar = tamamlananlar
                .Where(b => string.Equals(b.OkuduguBolum, bolum, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (tamamlananlar.Count == 0)
        {
            TempData["Hata"] = "EK-17 oluşturmak için 'Tamamlandı' statüsünde en az bir başvuru bulunmalıdır.";
            return RedirectToAction("Index");
        }

        try
        {
            byte[] excelDosyasi = _belgeUretici.Ek17ExcelOlustur(
                tamamlananlar,
                bolum ?? tamamlananlar[0].OkuduguBolum,
                donem ?? tamamlananlar[0].TeslimYili);

            string dosyaAdi = $"EK17_Staj_Basvuru_Listesi_{DateTime.Now:yyyyMMdd_HHmm}.xlsx";
            return File(
                excelDosyasi,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                dosyaAdi);
        }
        catch (FileNotFoundException ex)
        {
            TempData["Hata"] = ex.Message;
            return RedirectToAction("Index");
        }
    }

    [HttpPost]
    public async Task<IActionResult> VeriSetiYukle(IFormFile? veriSeti)
    {
        if (veriSeti == null || veriSeti.Length == 0)
        {
            TempData["Hata"] = "Lütfen bir dosya seçiniz.";
            return RedirectToAction("Index");
        }

        var uzanti = Path.GetExtension(veriSeti.FileName).ToLowerInvariant();
        if (uzanti != ".csv")
        {
            TempData["Hata"] = "Test veri seti için lütfen sisteme sadece .csv formatında dosya yükleyiniz.";
            return RedirectToAction("Index");
        }

        int satirSayisi = 0;

        // CSV dosyasını okuyup veritabanına yazma işlemi
        using (var stream = new StreamReader(veriSeti.OpenReadStream(), Encoding.UTF8))
        {
            using var baglanti = VeritabaniServisi.BaglantiGetir();
            baglanti.Open();

            // Madde 4.3'teki tüm 12 sütunu içeren tablo yapısı
            using (var tabloKomut = new SqliteCommand(@"
                CREATE TABLE IF NOT EXISTS TestVeriSeti (
                    OgrenciNo TEXT PRIMARY KEY,
                    AdSoyad TEXT,
                    TcKimlik TEXT,
                    Uyruk TEXT,
                    DogumTarihi TEXT,
                    IkametgahAdresi TEXT,
                    Bolum TEXT,
                    TeslimYili TEXT,
                    OncekiStajGunSayisi TEXT,
                    Eposta TEXT,
                    TelefonNo TEXT,
                    SaglikYardimi TEXT
                )", baglanti))
            {
                tabloKomut.ExecuteNonQuery();
            }

            // EĞER TABLO ESKİDEN DAHA AZ SÜTUNLA OLUŞMUŞSA EKSİK SÜTUNLARI OTOMATİK EKLE:
            string[] tumSutunlar = {
                "Uyruk", "DogumTarihi", "IkametgahAdresi", "Bolum",
                "TeslimYili", "OncekiStajGunSayisi", "Eposta", "TelefonNo", "SaglikYardimi"
            };

            foreach (var sutun in tumSutunlar)
            {
                try
                {
                    using var sutunKomut = new SqliteCommand($"ALTER TABLE TestVeriSeti ADD COLUMN {sutun} TEXT;", baglanti);
                    sutunKomut.ExecuteNonQuery();
                }
                catch { }
            }

            // Yeni CSV yüklenmeden önce eski CSV verilerinin tamamını temizle:
            using (var temizleKomut = new SqliteCommand("DELETE FROM TestVeriSeti;", baglanti))
            {
                temizleKomut.ExecuteNonQuery();
            }

            // CSV'nin ilk satırını (başlıkları) atla
            await stream.ReadLineAsync();

            while (!stream.EndOfStream)
            {
                var satir = await stream.ReadLineAsync();
                if (string.IsNullOrWhiteSpace(satir)) continue;

                // Tırnak içindeki adres virgüllerini bozmadan sütunlara ayırır
                var sutunlar = CsvSatiriniAyir(satir);

                // 1. Durum: Madde 4.3'teki 12 sütunlu tam CSV (kullanici_veri_seti_4_3_duzeltilmis.csv)
                if (sutunlar.Count >= 12)
                {
                    using var ekleKomut = new SqliteCommand(@"
                        INSERT OR REPLACE INTO TestVeriSeti (
                            AdSoyad, TcKimlik, Uyruk, OgrenciNo, DogumTarihi,
                            IkametgahAdresi, Bolum, TeslimYili, OncekiStajGunSayisi,
                            Eposta, TelefonNo, SaglikYardimi
                        ) VALUES (
                            @ad, @tc, @uyruk, @no, @dogum,
                            @adres, @bolum, @yil, @gun,
                            @eposta, @tel, @saglik
                        )", baglanti);

                    ekleKomut.Parameters.AddWithValue("@ad", sutunlar[0].Trim());
                    ekleKomut.Parameters.AddWithValue("@tc", sutunlar[1].Trim());
                    ekleKomut.Parameters.AddWithValue("@uyruk", sutunlar[2].Trim());
                    ekleKomut.Parameters.AddWithValue("@no", sutunlar[3].Trim());
                    ekleKomut.Parameters.AddWithValue("@dogum", sutunlar[4].Trim());
                    ekleKomut.Parameters.AddWithValue("@adres", sutunlar[5].Trim());
                    ekleKomut.Parameters.AddWithValue("@bolum", sutunlar[6].Trim());
                    ekleKomut.Parameters.AddWithValue("@yil", sutunlar[7].Trim());
                    ekleKomut.Parameters.AddWithValue("@gun", sutunlar[8].Trim());
                    ekleKomut.Parameters.AddWithValue("@eposta", sutunlar[9].Trim());
                    ekleKomut.Parameters.AddWithValue("@tel", sutunlar[10].Trim());
                    ekleKomut.Parameters.AddWithValue("@saglik", sutunlar[11].Trim());

                    ekleKomut.ExecuteNonQuery();
                    satirSayisi++;
                }
                // 2. Durum: 4 veya 5 sütunlu kısa CSV dosyalarıyla da uyumlu çalışır
                else if (sutunlar.Count >= 3)
                {
                    string ogrenciNo = sutunlar[0].Trim();
                    string adSoyad = sutunlar[1].Trim();
                    string tcKimlik = sutunlar[2].Trim();
                    string uyruk = "T.C.";
                    string dogumTarihi = "";

                    if (sutunlar.Count >= 5)
                    {
                        uyruk = sutunlar[3].Trim();
                        dogumTarihi = sutunlar[4].Trim();
                    }
                    else if (sutunlar.Count == 4)
                    {
                        dogumTarihi = sutunlar[3].Trim();
                        uyruk = tcKimlik.StartsWith("99") ? "Yabancı" : "T.C.";
                    }

                    using var ekleKomut = new SqliteCommand(@"
                        INSERT OR REPLACE INTO TestVeriSeti (OgrenciNo, AdSoyad, TcKimlik, Uyruk, DogumTarihi)
                        VALUES (@no, @ad, @tc, @uyruk, @dogum)", baglanti);

                    ekleKomut.Parameters.AddWithValue("@no", ogrenciNo);
                    ekleKomut.Parameters.AddWithValue("@ad", adSoyad);
                    ekleKomut.Parameters.AddWithValue("@tc", tcKimlik);
                    ekleKomut.Parameters.AddWithValue("@uyruk", uyruk);
                    ekleKomut.Parameters.AddWithValue("@dogum", dogumTarihi);

                    ekleKomut.ExecuteNonQuery();
                    satirSayisi++;
                }
            }
        }

        TempData["Mesaj"] = $"{veriSeti.FileName} adlı veri seti başarıyla okundu ve {satirSayisi} öğrenci bilgisi sisteme aktarıldı.";
        return RedirectToAction("Index");
    }

    [HttpGet]
    public IActionResult EvrakIndir(int? id, string? ogrenciNo)
    {
        if (!id.HasValue && string.IsNullOrWhiteSpace(ogrenciNo))
        {
            TempData["Hata"] = "Evrak görüntülemek için geçerli bir başvuru bilgisi gönderilmedi.";
            return RedirectToAction("Index");
        }

        string dosyaAdi = string.Empty;

        // 1. Başvuru Id'sine veya öğrenci numarasına göre veritabanından kesin dosya adını bul
        using (var baglanti = VeritabaniServisi.BaglantiGetir())
        {
            baglanti.Open();
            using var komut = id.HasValue
                ? new SqliteCommand("SELECT DosyaAdi FROM Basvurular WHERE Id=@id", baglanti)
                : new SqliteCommand("SELECT DosyaAdi FROM Basvurular WHERE OgrenciNo=@no ORDER BY Id DESC LIMIT 1", baglanti);

            if (id.HasValue)
                komut.Parameters.AddWithValue("@id", id.Value);
            else
                komut.Parameters.AddWithValue("@no", ogrenciNo ?? string.Empty);

            var sonuc = komut.ExecuteScalar();

            if (sonuc != null && sonuc != DBNull.Value)
            {
                dosyaAdi = sonuc.ToString() ?? "";
            }
        }

        if (string.IsNullOrEmpty(dosyaAdi))
        {
            TempData["Hata"] = "Bu öğrenciye ait sistemde kayıtlı bir evrak bulunamadı.";
            return RedirectToAction("Index");
        }

        // 2. Dosyanın fiziksel olarak var olup olmadığını kontrol et
        var klasorYolu = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
        var tamDosyaYolu = Path.Combine(klasorYolu, dosyaAdi);

        if (!System.IO.File.Exists(tamDosyaYolu))
        {
            TempData["Hata"] = "Evrak kaydı mevcut ancak fiziksel dosya sunucuda bulunamadı.";
            return RedirectToAction("Index");
        }

        // 3. Dosya uzantısına göre doğru içerik tipini (MIME Type) belirle
        var uzanti = Path.GetExtension(dosyaAdi).ToLowerInvariant();
        string icerikTipi = uzanti switch
        {
            ".pdf" => "application/pdf",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => "application/octet-stream"
        };

        // Evrak güncellendiğinde tarayıcının önbellekteki eski dosyayı göstermesini engeller
        Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";
        Response.Headers["Expires"] = "0";

        // Dosyayı doğru formatta tarayıcıya gönder
        return PhysicalFile(tamDosyaYolu, icerikTipi);
    }

    // Tırnak içindeki virgülleri bozmadan CSV satırını sütunlara ayırır
    private static List<string> CsvSatiriniAyir(string satir)
    {
        var sutunlar = new List<string>();
        var aktif = new StringBuilder();
        bool tirnakIcinde = false;

        for (int i = 0; i < satir.Length; i++)
        {
            char c = satir[i];
            if (c == '"')
            {
                if (tirnakIcinde && i + 1 < satir.Length && satir[i + 1] == '"')
                {
                    aktif.Append('"');
                    i++;
                }
                else
                {
                    tirnakIcinde = !tirnakIcinde;
                }
            }
            else if (c == ',' && !tirnakIcinde)
            {
                sutunlar.Add(aktif.ToString().Trim());
                aktif.Clear();
            }
            else
            {
                aktif.Append(c);
            }
        }

        sutunlar.Add(aktif.ToString().Trim());
        return sutunlar;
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
        FROM Basvurular";

    private static List<StajBasvurusu> TumBasvurulariGetir()
    {
        var basvurular = new List<StajBasvurusu>();
        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        using var komut = new SqliteCommand(BasvuruSecSorgusu() + " ORDER BY Id DESC", baglanti);
        using var okuyucu = komut.ExecuteReader();

        while (okuyucu.Read())
        {
            basvurular.Add(BasvuruOkuyucudanGetir(okuyucu));
        }

        return basvurular;
    }

    private static StajBasvurusu? BasvuruGetirById(int id)
    {
        using var baglanti = VeritabaniServisi.BaglantiGetir();
        baglanti.Open();

        using var komut = new SqliteCommand(BasvuruSecSorgusu() + " WHERE Id=@id", baglanti);
        komut.Parameters.AddWithValue("@id", id);
        using var okuyucu = komut.ExecuteReader();

        return okuyucu.Read() ? BasvuruOkuyucudanGetir(okuyucu) : null;
    }

    // Veritabanından okunan satırı StajBasvurusu nesnesine aktarır
    private static StajBasvurusu BasvuruOkuyucudanGetir(SqliteDataReader okuyucu) => new()
    {
        Id = okuyucu.GetInt32(0),
        OgrenciNo = okuyucu.GetString(1),
        AdSoyad = okuyucu.IsDBNull(2) ? "Belirtilmemiş" : okuyucu.GetString(2),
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
        Statu = okuyucu.IsDBNull(40) ? "İnceleniyor" : okuyucu.GetString(40),
        HataMesaji = okuyucu.IsDBNull(41) ? "" : okuyucu.GetString(41)
    };
}