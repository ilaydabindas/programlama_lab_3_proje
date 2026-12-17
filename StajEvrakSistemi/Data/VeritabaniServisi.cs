using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;

namespace StajEvrakSistemi.Data;

public static class VeritabaniServisi
{
    // SQLite veritabanı bağlantı adresi
    private const string ConnectionString = "Data Source=staj_sistemi.db";

    // Yeni bir SQLite bağlantısı döndürür
    public static SqliteConnection BaglantiGetir() => new SqliteConnection(ConnectionString);

    // Uygulama ilk çalıştığında gerekli tüm tabloları oluşturur
    public static void Baslat()
    {
        using var baglanti = BaglantiGetir();
        baglanti.Open();

        var komut = baglanti.CreateCommand();
        komut.CommandText = @"
            CREATE TABLE IF NOT EXISTS Kullanicilar (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                KullaniciAdi TEXT NOT NULL UNIQUE,
                AdSoyad TEXT,
                SifreHash TEXT NOT NULL,
                Rol TEXT NOT NULL,
                HataliGirisSayisi INTEGER DEFAULT 0,
                HesapKilitliMi INTEGER DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS BasarisizGirisLoglari (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                KullaniciAdi TEXT NOT NULL,
                DenemeTarihi TEXT NOT NULL,
                IpAdresi TEXT,
                Sebep TEXT
            );

            CREATE TABLE IF NOT EXISTS GirisKilitleri (
                KullaniciAdi TEXT PRIMARY KEY,
                HataliGirisSayisi INTEGER DEFAULT 0,
                KilitliMi INTEGER DEFAULT 0,
                SonDenemeTarihi TEXT
            );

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
            );

            CREATE TABLE IF NOT EXISTS Basvurular (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                OgrenciNo TEXT NOT NULL UNIQUE,
                AdSoyad TEXT,
                TcKimlik TEXT,
                Uyruk TEXT,
                DogumTarihi TEXT,
                OkuduguBolum TEXT,
                TeslimYili TEXT,
                OncekiStajGunSayisi INTEGER DEFAULT 0,
                SaglikYardimiStatusu TEXT,
                Telefon TEXT,
                Eposta TEXT,
                Adres TEXT,
                IsletmeAdi TEXT,
                IsletmeHizmetAlani TEXT,
                IsletmeTelefon TEXT,
                IsletmeFax TEXT,
                IsletmeEposta TEXT,
                IsletmeWeb TEXT,
                IsletmeAdresi TEXT,
                YurtdisiStajiMi TEXT DEFAULT 'H',
                HaftaSonuCalisiliyorMu TEXT DEFAULT 'H',
                CalisanSayisi INTEGER DEFAULT 0,
                UcretAliyorMu TEXT DEFAULT 'H',
                BaslangicTarihi TEXT,
                BitisTarihi TEXT,
                TeslimTarihi TEXT,
                StajGunSayisi INTEGER DEFAULT 0,
                StajGunleri TEXT,
                DevamEtmedigiGunler TEXT,
                MuhendisSayisi INTEGER DEFAULT 0,
                MuhendisBolumu TEXT,
                IsverenAdSoyad TEXT,
                IsverenUnvan TEXT,
                IsverenEposta TEXT,
                IsverenTelefon TEXT,
                DosyaAdi TEXT,
                GoogleFormUrl TEXT,
                GoogleFormGonderildiMi INTEGER DEFAULT 0,
                OcrRaporu TEXT,
                Statu TEXT NOT NULL DEFAULT 'İnceleniyor',
                HataMesaji TEXT,
                OlusturulmaTarihi TEXT
            );
        ";
        komut.ExecuteNonQuery();

        // Eski veritabanı dosyası varsa eksik sütunları tamamlar
        EksikSutunlariTamamla(baglanti);

        // Varsayılan admin ve test öğrenci hesaplarını ekler
        VarsayilanKullanicilariEkle(baglanti);
    }

    // Tablolarda eksik kalan sütunlar varsa sonradan ekler
    private static void EksikSutunlariTamamla(SqliteConnection baglanti)
    {
        var testSutunlari = new[]
        {
            "Uyruk TEXT", "DogumTarihi TEXT", "IkametgahAdresi TEXT", "Bolum TEXT",
            "TeslimYili TEXT", "OncekiStajGunSayisi TEXT", "Eposta TEXT",
            "TelefonNo TEXT", "SaglikYardimi TEXT"
        };

        foreach (var sutun in testSutunlari)
            SutunYoksaEkle(baglanti, "TestVeriSeti", sutun);

        var basvuruSutunlari = new[]
        {
            "IsletmeAdi TEXT", "IsletmeHizmetAlani TEXT", "IsletmeTelefon TEXT",
            "IsletmeFax TEXT", "IsletmeEposta TEXT", "IsletmeWeb TEXT",
            "IsletmeAdresi TEXT", "YurtdisiStajiMi TEXT DEFAULT 'H'",
            "HaftaSonuCalisiliyorMu TEXT DEFAULT 'H'", "CalisanSayisi INTEGER DEFAULT 0",
            "UcretAliyorMu TEXT DEFAULT 'H'", "TeslimTarihi TEXT",
            "DevamEtmedigiGunler TEXT", "IsverenAdSoyad TEXT", "IsverenUnvan TEXT",
            "IsverenEposta TEXT", "IsverenTelefon TEXT",
            "GoogleFormGonderildiMi INTEGER DEFAULT 0", "OcrRaporu TEXT",
            "OlusturulmaTarihi TEXT"
        };

        foreach (var sutun in basvuruSutunlari)
            SutunYoksaEkle(baglanti, "Basvurular", sutun);
    }

    // Belirtilen sütun tabloda yoksa ekler, zaten varsa atlar
    private static void SutunYoksaEkle(SqliteConnection baglanti, string tablo, string sutunTanimi)
    {
        try
        {
            using var cmd = new SqliteCommand($"ALTER TABLE {tablo} ADD COLUMN {sutunTanimi};", baglanti);
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // Sütun tabloda zaten mevcut
        }
    }

    // Şifreleri açık metin olarak saklamamak için SHA-256 ile şifreler
    public static string SifreHashle(string? sifre)
    {
        using var sha256 = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(sifre ?? string.Empty);
        var hash = sha256.ComputeHash(bytes);
        return Convert.ToBase64String(hash);
    }

    // Sistemin test edilebilmesi için örnek admin ve öğrenci hesaplarını ekler
    private static void VarsayilanKullanicilariEkle(SqliteConnection baglanti)
    {
        string hashliSifre = SifreHashle("12345");
        using var komut = new SqliteCommand(@"
            INSERT OR IGNORE INTO Kullanicilar (KullaniciAdi, AdSoyad, SifreHash, Rol)
            VALUES ('admin', 'Sistem Yöneticisi', @sifre, 'Admin');
            INSERT OR IGNORE INTO Kullanicilar (KullaniciAdi, AdSoyad, SifreHash, Rol)
            VALUES ('220202001', 'Test Öğrenci', @sifre, 'Ogrenci');", baglanti);
        komut.Parameters.AddWithValue("@sifre", hashliSifre);
        komut.ExecuteNonQuery();
    }
}