using System.Globalization;
using System.Text.RegularExpressions;
using StajEvrakSistemi.Models;

namespace StajEvrakSistemi.Services;

public static class DogrulamaMotoru
{
    private static readonly CultureInfo TrKultur = new("tr-TR");

    // Turkiye resmi tatil gunlerini (sabit ve dini bayram gunleri) dondurur
    private static HashSet<DateTime> ResmiTatilleriGetir(int yil)
    {
        var tatiller = new HashSet<DateTime>
        {
            new(yil, 1, 1),   // Yilbasi
            new(yil, 4, 23),  // 23 Nisan
            new(yil, 5, 1),   // 1 Mayis
            new(yil, 5, 19),  // 19 Mayis
            new(yil, 7, 15),  // 15 Temmuz
            new(yil, 8, 30),  // 30 Agustos
            new(yil, 10, 29)  // 29 Ekim
        };

        // 2025, 2026 ve 2027 Ramazan ve Kurban Bayrami resmi tatil gunleri
        var diniTatiller = new List<DateTime>
        {
            // 2025
            new(2025, 3, 30), new(2025, 3, 31), new(2025, 4, 1),
            new(2025, 6, 6), new(2025, 6, 7), new(2025, 6, 8), new(2025, 6, 9),
            // 2026
            new(2026, 3, 20), new(2026, 3, 21), new(2026, 3, 22),
            new(2026, 5, 27), new(2026, 5, 28), new(2026, 5, 29), new(2026, 5, 30),
            // 2027
            new(2027, 3, 9), new(2027, 3, 10), new(2027, 3, 11),
            new(2027, 5, 16), new(2027, 5, 17), new(2027, 5, 18), new(2027, 5, 19)
        };

        foreach (var tarih in diniTatiller.Where(t => t.Year == yil))
            tatiller.Add(tarih);

        return tatiller;
    }

    // Basvuruyu, yuklenen belgeyi ve TestVeriSeti kaydini tum kurallara gore dogrular
    public static DogrulamaSonucu Dogrula(
        StajBasvurusu basvuru,
        TestOgrenciKaydi? testKaydi,
        Ek16OkumaSonucu belgeSonucu)
    {
        var sonuc = new DogrulamaSonucu();

        // 1. Test veri setindeki 12 sutunun tamamiyla karsilastirma
        if (testKaydi == null)
        {
            sonuc.Hatalar.Add($"Öğrenci numarası ({basvuru.OgrenciNo}) sistemdeki test veri setinde bulunamadı.");
        }
        else
        {
            OnIkiSutunKarsilastir(basvuru, testKaydi, belgeSonucu, sonuc);
        }

        // 2. Uyruk ve T.C. / Yabanci kimlik numarasi kurali
        KimlikNoKontrolEt(basvuru.TcKimlik, basvuru.Uyruk, sonuc);

        // 3. Ogrenci ve isletme iletisim / adres format kontrolleri
        IletisimVeAdresKontrolEt(basvuru, sonuc);

        // 4. Ogretim yili ve yariyil tutarliligi (orn: 2025-2026 Bahar)
        OgretimYiliKontrolEt(basvuru.TeslimYili, sonuc);

        // 5. Teslim tarihi (30 gun kurali), staj tarih araligi ve resmi tatil gun hesabi
        TarihVeGunHesabiKontrolEt(basvuru, sonuc);

        // 6. Muhendis sayisi kontrolu (en az 1; 5'ten azsa mezuniyet bolumu sorulur)
        MuhendisKontrolEt(basvuru, sonuc);

        // 7. Belge okuma, isveren imza/kase ve ogrenci/danisman onay alanlari kontrolu
        BelgeOnayVeImzaKontrolEt(basvuru, belgeSonucu, sonuc);

        return sonuc;
    }

    // Test veri setindeki 12 sutunu hem basvuru bilgileriyle hem de yuklenen belgeyle karsilastirir
    private static void OnIkiSutunKarsilastir(
        StajBasvurusu b,
        TestOgrenciKaydi test,
        Ek16OkumaSonucu belge,
        DogrulamaSonucu sonuc)
    {
        var karsilastirmalar = new List<(string Etiket, string Girilen, string Beklenen, string BelgeAnahtari)>
        {
            ("Öğrenci Numarası", b.OgrenciNo, test.OgrenciNo, "OgrenciNo"),
            ("Ad Soyad", b.AdSoyad, test.AdSoyad, "AdSoyad"),
            ("T.C. / Kimlik No", b.TcKimlik, test.TcKimlik, "TcVeUyruk"),
            ("Uyruk", b.Uyruk, test.Uyruk, "TcVeUyruk"),
            ("Doğum Tarihi", b.DogumTarihi, test.DogumTarihi, "DogumTarihi"),
            ("İkametgâh Adresi", b.Adres, test.IkametgahAdresi, "IkametgahAdresi"),
            ("Bölüm", b.OkuduguBolum, test.Bolum, "Bolum"),
            ("Teslim / Öğretim Yılı", b.TeslimYili, test.TeslimYili, "OgretimYili"),
            ("Önceki Staj Gün Sayısı", b.OncekiStajGunSayisi.ToString(), test.OncekiStajGunSayisi, "OncekiStajGunSayisi"),
            ("E-Posta Adresi", b.Eposta, test.Eposta, "EpostaTelefon"),
            ("Telefon Numarası", b.Telefon, test.TelefonNo, "EpostaTelefon"),
            ("Sağlık Yardım Statüsü", b.SaglikYardimiStatusu, test.SaglikYardimi, "SaglikYardimi")
        };

        string belgeMetniNorm = MetniSadelestir(belge.HamMetin);

        foreach (var (etiket, girilen, beklenen, belgeAnahtari) in karsilastirmalar)
        {
            if (string.IsNullOrWhiteSpace(beklenen)) continue;

            bool formUyusuyor = DegerlerEsitMi(etiket, girilen, beklenen);
            if (!formUyusuyor)
            {
                sonuc.Hatalar.Add($"{etiket} uyuşmuyor. (Girilen: '{girilen}' | Kayıtlı Veri: '{beklenen}')");
                continue;
            }

            // Belgeden okunan metin varsa belgedeki degerin de uyustugunu dogrular
            if (belge.OkumaBasarili && !string.IsNullOrWhiteSpace(belgeMetniNorm))
            {
                if (belge.Alanlar.TryGetValue(belgeAnahtari, out var belgedekiDeger) &&
                    !string.IsNullOrWhiteSpace(belgedekiDeger))
                {
                    if (!BelgeDegeriIceriyorMu(etiket, belgedekiDeger, beklenen))
                    {
                        sonuc.Hatalar.Add($"Yüklenen EK-16 belgesindeki '{etiket}' bilgisi öğrenci kaydıyla uyuşmuyor.");
                    }
                }
                else if (etiket is "Öğrenci Numarası" or "Ad Soyad" or "T.C. / Kimlik No")
                {
                    string aranan = etiket == "T.C. / Kimlik No" || etiket == "Öğrenci Numarası"
                        ? SadeceRakamlar(beklenen)
                        : MetniSadelestir(beklenen);

                    string metinKontrol = etiket == "T.C. / Kimlik No" || etiket == "Öğrenci Numarası"
                        ? SadeceRakamlar(belge.HamMetin)
                        : belgeMetniNorm;

                    if (!string.IsNullOrWhiteSpace(aranan) && !metinKontrol.Contains(aranan))
                    {
                        sonuc.Hatalar.Add($"Yüklenen belgede kayıtlı '{etiket}' bilgisi ({beklenen}) doğrulanamadı.");
                    }
                }
            }
        }
    }

    // T.C. ve yabanci uyruklu kimlik numarasi kurallarini kontrol eder
    private static void KimlikNoKontrolEt(string tcKimlik, string uyruk, DogrulamaSonucu sonuc)
    {
        string temizTc = (tcKimlik ?? string.Empty).Trim();
        bool turkUyruklu = string.IsNullOrWhiteSpace(uyruk) ||
                           uyruk.Contains("T.C", StringComparison.OrdinalIgnoreCase) ||
                           uyruk.Contains("TC", StringComparison.OrdinalIgnoreCase) ||
                           uyruk.Contains("Türk", StringComparison.OrdinalIgnoreCase);

        if (!Regex.IsMatch(temizTc, @"^\d{11}$"))
        {
            sonuc.Hatalar.Add("Kimlik numarası yalnızca rakamlardan oluşmalı ve tam 11 haneli olmalıdır.");
            return;
        }

        if (turkUyruklu)
        {
            if (temizTc.StartsWith("0"))
                sonuc.Hatalar.Add("T.C. Kimlik numarasının ilk hanesi 0 olamaz.");
            if (temizTc.StartsWith("99"))
                sonuc.Hatalar.Add("99 ile başlayan kimlik numaraları yabancı uyruklu öğrenciler içindir; uyruk bilgisini kontrol ediniz.");
        }
        else
        {
            if (!temizTc.StartsWith("99"))
                sonuc.Hatalar.Add("Yabancı uyruklu öğrenciler için kimlik numarası 99 ile başlamalı ve 11 haneli olmalıdır.");
        }
    }

    // Adres siralamasi, telefon (+90 xxx xxx xx xx), e-posta ve opsiyonel faks kurallarini kontrol eder
    private static void IletisimVeAdresKontrolEt(StajBasvurusu b, DogrulamaSonucu sonuc)
    {
        var telefonDeseni = new Regex(@"^\+90\s\d{3}\s\d{3}\s\d{2}\s\d{2}$");
        var epostaDeseni = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");

        // Ogrenci e-posta ve telefonunun ikisi de zorunludur
        if (string.IsNullOrWhiteSpace(b.Telefon) || string.IsNullOrWhiteSpace(b.Eposta))
        {
            sonuc.Hatalar.Add("Öğrenci telefon numarası ve e-posta adresi birlikte doldurulmak zorundadır.");
        }
        else
        {
            if (!telefonDeseni.IsMatch(b.Telefon.Trim()))
                sonuc.Hatalar.Add("Öğrenci telefon numarası '+90 xxx xxx xx xx' formatında olmalıdır.");
            if (!epostaDeseni.IsMatch(b.Eposta.Trim()))
                sonuc.Hatalar.Add("Öğrenci e-posta adresi geçerli bir formatta olmalıdır.");
        }

        // Isletme telefon ve e-posta kontrolu (faks alani bos birakilabilir)
        if (string.IsNullOrWhiteSpace(b.IsletmeAdi))
            sonuc.Hatalar.Add("Staj yapılan işletmenin adı boş bırakılamaz.");

        if (string.IsNullOrWhiteSpace(b.IsletmeTelefon) || !telefonDeseni.IsMatch(b.IsletmeTelefon.Trim()))
            sonuc.Hatalar.Add("İşletme telefon numarası '+90 xxx xxx xx xx' formatında olmalıdır.");

        if (string.IsNullOrWhiteSpace(b.IsletmeEposta) || !epostaDeseni.IsMatch(b.IsletmeEposta.Trim()))
            sonuc.Hatalar.Add("İşletme e-posta adresi geçerli bir formatta olmalıdır.");

        // Ikametgah ve isletme adres siralamasi: Mahalle, Cadde/Sokak, Bina No, Daire No, Ilce/Il
        if (!AdresFormatinaUygunMu(b.Adres))
            sonuc.Hatalar.Add("İkametgâh adresi 'Mahalle, Cadde/Sokak, Bina No, Daire No, İlçe/İl' sırasına uygun yazılmalıdır.");

        if (!AdresFormatinaUygunMu(b.IsletmeAdresi))
            sonuc.Hatalar.Add("İşletme adresi 'Mahalle, Cadde/Sokak, Bina No, Daire No, İlçe/İl' sırasına uygun yazılmalıdır.");
    }

    // Adresin virgulle ayrilmis siralama yapisina ve Ilce/Il bilgisine uygun olup olmadigini kontrol eder
    private static bool AdresFormatinaUygunMu(string? adres)
    {
        if (string.IsNullOrWhiteSpace(adres)) return false;

        var parcalar = adres.Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(p => p.Trim())
                            .ToList();

        // Mahalle, Cadde/Sokak, Bina No, Daire No, Ilce/Il -> en az 4-5 bolum ve son bolumde Ilce/Il
        if (parcalar.Count < 4) return false;

        bool mahalleVar = parcalar[0].Contains("Mah", StringComparison.OrdinalIgnoreCase);
        bool caddeSokakVar = parcalar[1].Contains("Cad", StringComparison.OrdinalIgnoreCase) ||
                             parcalar[1].Contains("Sok", StringComparison.OrdinalIgnoreCase) ||
                             parcalar[1].Contains("Sk", StringComparison.OrdinalIgnoreCase) ||
                             parcalar[1].Contains("Bulv", StringComparison.OrdinalIgnoreCase);
        bool ilceIlVar = parcalar[^1].Contains('/');

        return mahalleVar && caddeSokakVar && ilceIlVar;
    }

    // Ogretim yilinin ardisik iki yil ve gecerli yariyil icerdigini kontrol eder
    private static void OgretimYiliKontrolEt(string? teslimYili, DogrulamaSonucu sonuc)
    {
        if (string.IsNullOrWhiteSpace(teslimYili))
        {
            sonuc.Hatalar.Add("Öğretim yılı / dönem bilgisi boş bırakılamaz (Örn: 2025-2026 Bahar).");
            return;
        }

        var match = Regex.Match(teslimYili.Trim(), @"^(\d{4})\s*-\s*(\d{4})(?:\s+(Güz|Bahar|Yaz))?$", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            sonuc.Hatalar.Add("Öğretim yılı formatı geçersiz. Örnek format: '2025-2026 Bahar' veya '2025-2026 Güz'.");
            return;
        }

        int yil1 = int.Parse(match.Groups[1].Value);
        int yil2 = int.Parse(match.Groups[2].Value);

        if (yil2 != yil1 + 1)
        {
            sonuc.Hatalar.Add($"Öğretim yılı ardışık olmalıdır ({yil1}-{yil1 + 1} şeklinde yazılmalıdır).");
        }
    }

    // Teslim tarihi (30 gun oncesi), secilen haftalik gunler ve resmi tatiller dusulerek net staj gununu hesaplar
    private static void TarihVeGunHesabiKontrolEt(StajBasvurusu b, DogrulamaSonucu sonuc)
    {
        if (!TarihCozumle(b.BaslangicTarihi, out var baslangic) || !TarihCozumle(b.BitisTarihi, out var bitis))
        {
            sonuc.Hatalar.Add("Staj başlangıç ve bitiş tarihleri geçerli bir tarih formatında olmalıdır.");
            return;
        }

        if (bitis < baslangic)
        {
            sonuc.Hatalar.Add("Staj bitiş tarihi, başlangıç tarihinden önce olamaz.");
            return;
        }

        // Teslim tarihi bos birakildiysa bugunun tarihini baz alir
        DateTime teslimTarihi = TarihCozumle(b.TeslimTarihi, out var girilenTeslim)
            ? girilenTeslim
            : DateTime.Today;

        // Evrak teslimi staj baslangicindan en az 30 gun once yapilmalidir
        DateTime enGecTeslim = baslangic.AddDays(-30);
        if (teslimTarihi > enGecTeslim)
        {
            sonuc.OnerilenTeslimTarihi = enGecTeslim.ToString("dd.MM.yyyy");
            sonuc.Hatalar.Add(
                $"Staj evrağı staj başlangıcından en az 30 gün önce teslim edilmelidir. " +
                $"Önerilen en geç teslim tarihi: {sonuc.OnerilenTeslimTarihi} (veya başlangıç tarihini {teslimTarihi.AddDays(30):dd.MM.yyyy} ve sonrasına alınız).");
        }

        // Secilen haftalik staj gunlerini cozumler
        var seciliGunler = GunleriCozumle(b.StajGunleri);
        if (seciliGunler.Count == 0)
        {
            sonuc.Hatalar.Add("Haftalık staj yapılacak günler en az bir gün olacak şekilde seçilmelidir.");
            return;
        }

        // Hafta sonu calisma secimiyle secilen gunlerin tutarliligini kontrol eder
        bool haftaSonuSecili = seciliGunler.Contains(DayOfWeek.Saturday) || seciliGunler.Contains(DayOfWeek.Sunday);
        bool haftaSonuEvet = string.Equals(b.HaftaSonuCalisiliyorMu, "E", StringComparison.OrdinalIgnoreCase);

        if (haftaSonuSecili && !haftaSonuEvet)
        {
            sonuc.Hatalar.Add("Haftalık staj günlerinde Cumartesi/Pazar seçilmiş ancak 'Hafta Sonu Çalışılıyor mu?' alanı 'H' olarak işaretlenmiş.");
        }

        // Tarih araligindaki tum resmi tatilleri toplar
        var resmiTatiller = new HashSet<DateTime>();
        for (int y = baslangic.Year; y <= bitis.Year; y++)
        {
            foreach (var tatil in ResmiTatilleriGetir(y))
                resmiTatiller.Add(tatil);
        }

        int isGunuSayisi = 0;
        var araliktaTatilGunleri = new List<string>();

        for (var gun = baslangic; gun <= bitis; gun = gun.AddDays(1))
        {
            if (!seciliGunler.Contains(gun.DayOfWeek))
                continue;

            if (resmiTatiller.Contains(gun.Date))
            {
                araliktaTatilGunleri.Add(gun.ToString("dd.MM.yyyy"));
                continue;
            }

            isGunuSayisi++;
        }

        sonuc.HesaplananIsGunu = isGunuSayisi;

        // EK-17'deki "Devam Etmedigi Gunler" sutunu icin secilmeyen gunleri ve tatilleri birlestirir
        var tumGunler = new[]
        {
            (DayOfWeek.Monday, "Pazartesi"),
            (DayOfWeek.Tuesday, "Salı"),
            (DayOfWeek.Wednesday, "Çarşamba"),
            (DayOfWeek.Thursday, "Perşembe"),
            (DayOfWeek.Friday, "Cuma"),
            (DayOfWeek.Saturday, "Cumartesi"),
            (DayOfWeek.Sunday, "Pazar")
        };

        var devamEdilmeyenHaftaGunleri = tumGunler
            .Where(g => !seciliGunler.Contains(g.Item1))
            .Select(g => g.Item2)
            .ToList();

        var devamNotlari = new List<string>();
        if (devamEdilmeyenHaftaGunleri.Count > 0)
            devamNotlari.Add(string.Join(", ", devamEdilmeyenHaftaGunleri));
        if (araliktaTatilGunleri.Count > 0)
            devamNotlari.Add("Resmi Tatil: " + string.Join(", ", araliktaTatilGunleri));

        sonuc.DevamEtmedigiGunler = devamNotlari.Count > 0 ? string.Join(" | ", devamNotlari) : "Yok";

        if (isGunuSayisi < 20)
        {
            sonuc.Hatalar.Add($"Resmi tatiller çıkarıldığında hesaplanan staj günü ({isGunuSayisi} iş günü) en az 20 iş günü olmalıdır.");
        }

        if (b.StajGunSayisi > 0 && b.StajGunSayisi != isGunuSayisi)
        {
            sonuc.Hatalar.Add(
                $"Belirtilen staj gün sayısı ({b.StajGunSayisi}) ile tarih aralığı ve resmi tatillere göre hesaplanan gün sayısı ({isGunuSayisi}) uyuşmuyor.");
        }
    }

    // Isletmedeki muhendis sayisi kuralini denetler
    private static void MuhendisKontrolEt(StajBasvurusu b, DogrulamaSonucu sonuc)
    {
        if (b.MuhendisSayisi < 1)
        {
            sonuc.Hatalar.Add("Staj yapılacak işletmede en az 1 mühendis bulunmak zorundadır.");
            return;
        }

        if (b.MuhendisSayisi < 5)
        {
            sonuc.MuhendisBolumuSorulsunMu = true;
            if (string.IsNullOrWhiteSpace(b.MuhendisBolumu))
            {
                sonuc.Hatalar.Add("İşletmedeki mühendis sayısı 5'ten az olduğu için ilgili mühendisin mezun olduğu bölümü belirtmeniz gerekmektedir.");
            }
            else
            {
                sonuc.Uyarilar.Add($"Mühendis sayısı 5'ten az ({b.MuhendisSayisi}). Mezun olunan bölüm kaydedildi: {b.MuhendisBolumu}");
            }
        }
    }

    // Isveren bilgileri, imza/kase varligi ve ogrenci/danisman onay alanlarinin bos olmasini kontrol eder
    private static void BelgeOnayVeImzaKontrolEt(
        StajBasvurusu b,
        Ek16OkumaSonucu belge,
        DogrulamaSonucu sonuc)
    {
        if (string.IsNullOrWhiteSpace(b.IsverenAdSoyad) ||
            string.IsNullOrWhiteSpace(b.IsverenUnvan) ||
            string.IsNullOrWhiteSpace(b.IsverenEposta) ||
            string.IsNullOrWhiteSpace(b.IsverenTelefon))
        {
            sonuc.Hatalar.Add("İşveren / yetkili bilgileri (Ad Soyad, Görev/Unvan, E-posta, Telefon) eksiksiz doldurulmalıdır.");
        }

        if (!belge.OkumaBasarili)
        {
            sonuc.Hatalar.Add("Yüklenen belge okunamadı veya içeriği boş. Lütfen okunaklı bir EK-16 belgesi yükleyiniz.");
            return;
        }

        if (!belge.IsverenKaseImzaVarMi)
        {
            sonuc.Hatalar.Add("Belgede işveren imza / kaşe alanı eksik tespit edildi. İşveren bölümü kaşe ve imza dahil tam dolu olmalıdır.");
        }

        if (!belge.OgrenciOnayiBosMu)
        {
            sonuc.Hatalar.Add("Belgedeki 'Öğrencinin Onayı' bölümü boş bırakılmalıdır.");
        }

        if (!belge.DanismanOnayiBosMu)
        {
            sonuc.Hatalar.Add("Belgedeki 'Staj Danışmanı Onayı' bölümü boş bırakılmalıdır.");
        }
    }

    // Farkli formatlarda girilen tarih, telefon, saglik statusu gibi degerleri adil sekilde karsilastirir
    private static bool DegerlerEsitMi(string etiket, string? girilen, string? beklenen)
    {
        if (etiket == "Doğum Tarihi")
        {
            if (TarihCozumle(girilen, out var t1) && TarihCozumle(beklenen, out var t2))
                return t1.Date == t2.Date;
        }

        if (etiket is "Telefon Numarası" or "T.C. / Kimlik No" or "Öğrenci Numarası" or "Önceki Staj Gün Sayısı")
        {
            return SadeceRakamlar(girilen) == SadeceRakamlar(beklenen);
        }

        if (etiket == "Sağlık Yardım Statüsü")
        {
            var r1 = Regex.Match(girilen ?? "", @"[1-6]").Value;
            var r2 = Regex.Match(beklenen ?? "", @"[1-6]").Value;
            if (!string.IsNullOrEmpty(r1) && !string.IsNullOrEmpty(r2))
                return r1 == r2;
        }

        return MetniSadelestir(girilen) == MetniSadelestir(beklenen);
    }

    private static bool BelgeDegeriIceriyorMu(string etiket, string belgedeki, string beklenen)
    {
        if (etiket == "Doğum Tarihi" &&
            TarihCozumle(belgedeki, out var t1) &&
            TarihCozumle(beklenen, out var t2))
        {
            return t1.Date == t2.Date;
        }

        if (etiket is "T.C. / Kimlik No" or "Öğrenci Numarası" or "Telefon Numarası")
        {
            string bRakam = SadeceRakamlar(belgedeki);
            string kRakam = SadeceRakamlar(beklenen);
            return !string.IsNullOrEmpty(kRakam) && bRakam.Contains(kRakam);
        }

        if (etiket == "Sağlık Yardım Statüsü")
        {
            string r1 = Regex.Match(belgedeki, @"[1-6]").Value;
            string r2 = Regex.Match(beklenen, @"[1-6]").Value;
            return string.IsNullOrEmpty(r1) || r1 == r2;
        }

        string bNorm = MetniSadelestir(belgedeki);
        string kNorm = MetniSadelestir(beklenen);
        return bNorm.Contains(kNorm) || kNorm.Contains(bNorm);
    }

    public static bool TarihCozumle(string? metin, out DateTime tarih)
    {
        tarih = default;
        if (string.IsNullOrWhiteSpace(metin)) return false;

        string[] formatlar = { "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy" };
        return DateTime.TryParseExact(metin.Trim(), formatlar, TrKultur, DateTimeStyles.None, out tarih)
               || DateTime.TryParse(metin.Trim(), TrKultur, DateTimeStyles.None, out tarih);
    }

    private static HashSet<DayOfWeek> GunleriCozumle(string? stajGunleri)
    {
        var sonuc = new HashSet<DayOfWeek>();
        if (string.IsNullOrWhiteSpace(stajGunleri)) return sonuc;

        string norm = MetniSadelestir(stajGunleri);
        if (norm.Contains("pazartesi")) sonuc.Add(DayOfWeek.Monday);
        if (norm.Contains("sali")) sonuc.Add(DayOfWeek.Tuesday);
        if (norm.Contains("carsamba")) sonuc.Add(DayOfWeek.Wednesday);
        if (norm.Contains("persembe")) sonuc.Add(DayOfWeek.Thursday);
        if (norm.Contains("cuma") && !norm.Contains("cumartesi")) sonuc.Add(DayOfWeek.Friday);
        else if (Regex.IsMatch(norm, @"\bcuma\b")) sonuc.Add(DayOfWeek.Friday);
        if (norm.Contains("cumartesi")) sonuc.Add(DayOfWeek.Saturday);
        if (norm.Contains("pazar") && !norm.Contains("pazartesi")) sonuc.Add(DayOfWeek.Sunday);
        else if (Regex.IsMatch(norm, @"\bpazar\b")) sonuc.Add(DayOfWeek.Sunday);

        return sonuc;
    }

    private static string SadeceRakamlar(string? metin)
    {
        return Regex.Replace(metin ?? string.Empty, @"\D", "");
    }

    private static string MetniSadelestir(string? metin)
    {
        var kucuk = (metin ?? string.Empty).ToLower(TrKultur)
            .Replace("ğ", "g").Replace("ü", "u").Replace("ş", "s")
            .Replace("ı", "i").Replace("ö", "o").Replace("ç", "c")
            .Replace("â", "a").Replace("î", "i");
        kucuk = Regex.Replace(kucuk, @"[^\w\s\@\.]", " ");
        return Regex.Replace(kucuk, @"\s+", " ").Trim();
    }
}