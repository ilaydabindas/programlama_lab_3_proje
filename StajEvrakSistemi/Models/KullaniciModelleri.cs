namespace StajEvrakSistemi.Models;

// Tüm veritabanı kayıtlarının ortak özelliklerini tanımlayan soyut temel sınıf (Soyutlama)
public abstract class TemelKayit
{
    public int Id { get; set; }
    public DateTime OlusturulmaTarihi { get; set; } = DateTime.Now;

    // Alt sınıfların kendi özet bilgisini üretmesini sağlar (Çok biçimlilik)
    public abstract string OzetBilgiGetir();
}

// Öğrenci ve Admin sınıflarının miras aldığı ortak kullanıcı sınıfı (Kalıtım)
public abstract class Kullanici : TemelKayit
{
    public string KullaniciAdi { get; set; } = string.Empty;
    public string AdSoyad { get; set; } = string.Empty;

    // Şifrenin boş atanmasını engelleyen kapsülleme özelliği (Kapsülleme)
    private string _sifreHash = string.Empty;
    public string SifreHash
    {
        get => _sifreHash;
        set => _sifreHash = string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("Şifre boş olamaz.")
            : value;
    }

    public int HataliGirisSayisi { get; set; } = 0;
    public bool HesapKilitliMi { get; set; } = false;
    public string Rol { get; protected set; } = string.Empty;

    // Giriş sonrası kullanıcının yönlendirileceği ana sayfa adresini döndürür
    public abstract string AnaSayfaGetir();

    public override string OzetBilgiGetir()
    {
        return $"{AdSoyad} ({KullaniciAdi}) - Rol: {Rol}";
    }
}

// Öğrenci kullanıcı rolünü temsil eden sınıf
public class Ogrenci : Kullanici
{
    public string OgrenciNo { get; set; } = string.Empty;
    public string Bolum { get; set; } = string.Empty;

    public Ogrenci()
    {
        Rol = "Ogrenci";
    }

    public override string AnaSayfaGetir() => "/Ogrenci/Index";

    public override string OzetBilgiGetir()
    {
        return $"Öğrenci: {AdSoyad} | No: {OgrenciNo} | Rol: {Rol}";
    }
}

// Yönetici (Admin) kullanıcı rolünü temsil eden sınıf
public class Admin : Kullanici
{
    public string YetkiSeviyesi { get; set; } = "Tam Yetkili";

    public Admin()
    {
        Rol = "Admin";
    }

    public override string AnaSayfaGetir() => "/Admin/Index";

    public override string OzetBilgiGetir()
    {
        return $"Yönetici: {AdSoyad} ({YetkiSeviyesi}) | Rol: {Rol}";
    }
}

// Admin tarafından yüklenen CSV veri setindeki öğrenci bilgilerini tutar
public class TestOgrenciKaydi
{
    public string OgrenciNo { get; set; } = string.Empty;
    public string AdSoyad { get; set; } = string.Empty;
    public string TcKimlik { get; set; } = string.Empty;
    public string Uyruk { get; set; } = string.Empty;
    public string DogumTarihi { get; set; } = string.Empty;
    public string IkametgahAdresi { get; set; } = string.Empty;
    public string Bolum { get; set; } = string.Empty;
    public string TeslimYili { get; set; } = string.Empty;
    public string OncekiStajGunSayisi { get; set; } = string.Empty;
    public string Eposta { get; set; } = string.Empty;
    public string TelefonNo { get; set; } = string.Empty;
    public string SaglikYardimi { get; set; } = string.Empty;
}

// Öğrencinin Ek-16 staj başvurusuna ait tüm bilgileri tutan model
public class StajBasvurusu : TemelKayit
{
    // Öğrenci bilgileri
    public string OgrenciNo { get; set; } = string.Empty;
    public string AdSoyad { get; set; } = string.Empty;
    public string TcKimlik { get; set; } = string.Empty;
    public string Uyruk { get; set; } = string.Empty;
    public string DogumTarihi { get; set; } = string.Empty;
    public string OkuduguBolum { get; set; } = string.Empty;
    public string TeslimYili { get; set; } = string.Empty;
    public int OncekiStajGunSayisi { get; set; }
    public string SaglikYardimiStatusu { get; set; } = string.Empty;
    public string Telefon { get; set; } = string.Empty;
    public string Eposta { get; set; } = string.Empty;
    public string Adres { get; set; } = string.Empty;

    // Staj yapılan işletme bilgileri
    public string IsletmeAdi { get; set; } = string.Empty;
    public string IsletmeHizmetAlani { get; set; } = string.Empty;
    public string IsletmeTelefon { get; set; } = string.Empty;
    public string IsletmeFax { get; set; } = string.Empty;
    public string IsletmeEposta { get; set; } = string.Empty;
    public string IsletmeWeb { get; set; } = string.Empty;
    public string IsletmeAdresi { get; set; } = string.Empty;
    public string YurtdisiStajiMi { get; set; } = "H";
    public string HaftaSonuCalisiliyorMu { get; set; } = "H";
    public int CalisanSayisi { get; set; }
    public string UcretAliyorMu { get; set; } = "H";

    // Staj tarih ve gün bilgileri
    public string BaslangicTarihi { get; set; } = string.Empty;
    public string BitisTarihi { get; set; } = string.Empty;
    public string TeslimTarihi { get; set; } = string.Empty;
    public int StajGunSayisi { get; set; }
    public string StajGunleri { get; set; } = string.Empty;
    public string DevamEtmedigiGunler { get; set; } = string.Empty;

    // Mühendis ve işveren bilgileri
    public int MuhendisSayisi { get; set; }
    public string MuhendisBolumu { get; set; } = string.Empty;
    public string IsverenAdSoyad { get; set; } = string.Empty;
    public string IsverenUnvan { get; set; } = string.Empty;
    public string IsverenEposta { get; set; } = string.Empty;
    public string IsverenTelefon { get; set; } = string.Empty;

    // Yüklenen dosya, OCR raporu, Google Form ve başvuru durumu
    public string DosyaAdi { get; set; } = string.Empty;
    public string GoogleFormUrl { get; set; } = string.Empty;
    public bool GoogleFormGonderildiMi { get; set; }
    public string OcrRaporu { get; set; } = string.Empty;
    public string Statu { get; set; } = "İnceleniyor";
    public string HataMesaji { get; set; } = string.Empty;

    // AdSoyad bilgisinden sadece ad kısmını ayırır
    public string Ad
    {
        get
        {
            var parcalar = (AdSoyad ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parcalar.Length <= 1) return (AdSoyad ?? "").Trim();
            return string.Join(" ", parcalar[..^1]);
        }
    }

    // AdSoyad bilgisinden sadece soyad kısmını ayırır
    public string Soyad
    {
        get
        {
            var parcalar = (AdSoyad ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parcalar.Length > 1 ? parcalar[^1] : string.Empty;
        }
    }

    // Yabancı uyruklu (99 ile başlayan) öğrencilerde kimlik numarasının yanına uyruk ekler
    public string TcVeUyrukEk17 =>
        TcKimlik.StartsWith("99") ? $"{TcKimlik} / {Uyruk}" : TcKimlik;

    // İşletme adı ve adresini Ek-17 tablosuna uygun biçimde birleştirir
    public string IsletmeAdiVeAdresi =>
        string.IsNullOrWhiteSpace(IsletmeAdresi) ? IsletmeAdi : $"{IsletmeAdi} - {IsletmeAdresi}";

    public override string OzetBilgiGetir()
    {
        return $"Başvuru #{Id} | {OgrenciNo} - {AdSoyad} | {StajGunSayisi} İş Günü | Statü: {Statu}";
    }
}

// Belge okuma ve OCR analizinden elde edilen sonuçları taşır
public class Ek16OkumaSonucu
{
    public bool OkumaBasarili { get; set; }
    public string HamMetin { get; set; } = string.Empty;
    public string KullanilanYontem { get; set; } = string.Empty;
    public Dictionary<string, string> Alanlar { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // İşveren imza/kaşe ve onay alanlarının doluluk durumu
    public bool IsverenAlaniDoluMu { get; set; }
    public bool IsverenKaseImzaVarMi { get; set; }
    public bool OgrenciOnayiBosMu { get; set; } = true;
    public bool DanismanOnayiBosMu { get; set; } = true;

    public List<string> EksikAlanlar { get; set; } = new();
    public List<string> Uyarilar { get; set; } = new();
}

// Doğrulama kurallarının sonucunu, hata listesini ve gün hesabını tutar
public class DogrulamaSonucu
{
    public bool GecerliMi => Hatalar.Count == 0;
    public List<string> Hatalar { get; set; } = new();
    public List<string> Uyarilar { get; set; } = new();
    public int HesaplananIsGunu { get; set; }
    public string DevamEtmedigiGunler { get; set; } = string.Empty;
    public string? OnerilenTeslimTarihi { get; set; }
    public bool MuhendisBolumuSorulsunMu { get; set; }

    public string OzetRaporMetni =>
        Hatalar.Count == 0
            ? $"Tüm doğrulama ve bilgi kontrolleri başarıyla geçildi. Hesaplanan staj günü: {HesaplananIsGunu}."
            : string.Join("\n", Hatalar.Select((h, i) => $"{i + 1}. {h}"));
}

// Belge okuma, Google Form gönderimi ve Ek-17 üretimi için ortak servis arayüzleri
public interface IBelgeOkuyucuServisi
{
    Task<Ek16OkumaSonucu> BelgeyiAnalizEtAsync(string dosyaYolu, string uzanti);
}

public interface IFormAktarimServisi
{
    Task<(bool Gecerli, string Mesaj)> UrlGecerliMiAsync(string googleFormUrl);
    Task<(bool Basarili, string Mesaj)> FormuOtomatikDoldurAsync(StajBasvurusu basvuru);
}

public interface IBelgeUretici
{
    byte[] Ek17ExcelOlustur(List<StajBasvurusu> tamamlananBasvurular, string bolumAdi, string donem);
}