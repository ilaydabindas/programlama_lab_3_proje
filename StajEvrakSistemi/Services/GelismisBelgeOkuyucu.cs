using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using StajEvrakSistemi.Models;
using UglyToad.PdfPig;

namespace StajEvrakSistemi.Services;

public class GelismisBelgeOkuyucu : IBelgeOkuyucuServisi
{
    private readonly HttpClient _httpClient;
    private readonly string _ocrApiKey;

    public GelismisBelgeOkuyucu(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
        // appsettings.json icinde ozel anahtar yoksa ucretsiz test anahtarini kullanir
        _ocrApiKey = configuration["OcrApi:ApiKey"] ?? "helloworld";
    }

    // Yuklenen dosyanin uzantisina gore uygun okuma yontemini secip analiz eder
    public async Task<Ek16OkumaSonucu> BelgeyiAnalizEtAsync(string dosyaYolu, string uzanti)
    {
        var sonuc = new Ek16OkumaSonucu();
        uzanti = (uzanti ?? string.Empty).ToLowerInvariant();

        if (!File.Exists(dosyaYolu))
        {
            sonuc.OkumaBasarili = false;
            sonuc.Uyarilar.Add("Belge dosyası sunucuda bulunamadı.");
            return sonuc;
        }

        try
        {
            switch (uzanti)
            {
                case ".docx":
                    DocxAnalizEt(dosyaYolu, sonuc);
                    break;

                case ".doc":
                    DocAnalizEt(dosyaYolu, sonuc);
                    break;

                case ".pdf":
                    await PdfAnalizEtAsync(dosyaYolu, sonuc);
                    break;

                case ".jpg":
                case ".jpeg":
                case ".png":
                    await GorselOcrAnalizEtAsync(dosyaYolu, sonuc);
                    break;

                default:
                    sonuc.OkumaBasarili = false;
                    sonuc.Uyarilar.Add("Desteklenmeyen dosya formatı.");
                    return sonuc;
            }
        }
        catch (Exception ex)
        {
            sonuc.OkumaBasarili = false;
            sonuc.Uyarilar.Add($"Belge okunurken hata oluştu: {ex.Message}");
        }

        return sonuc;
    }

    // Orijinal EK-16 Word (.docx) belgesindeki 4 tabloyu hucre hucre okur
    private static void DocxAnalizEt(string dosyaYolu, Ek16OkumaSonucu sonuc)
    {
        sonuc.KullanilanYontem = "Word (OpenXML Tablo Okuma)";
        var metinToplayici = new StringBuilder();

        using var wordDoc = WordprocessingDocument.Open(dosyaYolu, false);
        var body = wordDoc.MainDocumentPart?.Document?.Body;
        if (body == null)
        {
            sonuc.OkumaBasarili = false;
            return;
        }

        metinToplayici.AppendLine(body.InnerText);
        var tablolar = body.Elements<Table>().ToList();

        // Tablo 0: Ogrenci bilgileri
        if (tablolar.Count > 0)
        {
            var satirlar = tablolar[0].Elements<TableRow>().ToList();
            if (satirlar.Count >= 5)
            {
                AlanEkle(sonuc, "TcVeUyruk", HucreMetni(satirlar[0], 1));
                AlanEkle(sonuc, "Bolum", HucreMetni(satirlar[0], 3));

                AlanEkle(sonuc, "AdSoyad", HucreMetni(satirlar[1], 1));
                AlanEkle(sonuc, "OncekiStajGunSayisi", HucreMetni(satirlar[1], 3));

                AlanEkle(sonuc, "DogumTarihi", HucreMetni(satirlar[2], 1));
                AlanEkle(sonuc, "OgretimYili", HucreMetni(satirlar[2], 3));

                AlanEkle(sonuc, "OgrenciNo", HucreMetni(satirlar[3], 1));
                AlanEkle(sonuc, "EpostaTelefon", HucreMetni(satirlar[3], 3));

                AlanEkle(sonuc, "IkametgahAdresi", HucreMetni(satirlar[4], 1));
                string saglikHucre = HucreMetni(satirlar[4], 3);
                AlanEkle(sonuc, "SaglikYardimi", SaglikStatuBul(saglikHucre));
            }
        }

        // Tablo 1: Staj yapilan yerin bilgileri
        if (tablolar.Count > 1)
        {
            var satirlar = tablolar[1].Elements<TableRow>().ToList();
            if (satirlar.Count >= 8)
            {
                AlanEkle(sonuc, "IsletmeAdi", HucreMetni(satirlar[0], 1));
                AlanEkle(sonuc, "YurtdisiStaji", HucreMetni(satirlar[0], 3));

                AlanEkle(sonuc, "IsletmeHizmetAlani", HucreMetni(satirlar[1], 1));
                AlanEkle(sonuc, "BaslangicTarihi", HucreMetni(satirlar[1], 3));

                AlanEkle(sonuc, "IsletmeTelefon", HucreMetni(satirlar[2], 1));
                AlanEkle(sonuc, "BitisTarihi", HucreMetni(satirlar[2], 3));

                AlanEkle(sonuc, "IsletmeFax", HucreMetni(satirlar[3], 1));
                AlanEkle(sonuc, "StajGunSayisi", HucreMetni(satirlar[3], 3));

                AlanEkle(sonuc, "IsletmeEposta", HucreMetni(satirlar[4], 1));
                AlanEkle(sonuc, "HaftaSonuCalisiliyor", HucreMetni(satirlar[4], 3));

                AlanEkle(sonuc, "IsletmeWeb", HucreMetni(satirlar[5], 1));
                AlanEkle(sonuc, "CalisanSayisi", HucreMetni(satirlar[5], 3));

                AlanEkle(sonuc, "MuhendisSayisi", HucreMetni(satirlar[6], 1));
                AlanEkle(sonuc, "UcretAliyor", HucreMetni(satirlar[6], 3));

                AlanEkle(sonuc, "IsletmeAdresi", HucreMetni(satirlar[7], 1));
            }
        }

        // Tablo 2: Isveren bilgileri ve imza/kase alani
        if (tablolar.Count > 2)
        {
            var satirlar = tablolar[2].Elements<TableRow>().ToList();
            if (satirlar.Count >= 4)
            {
                string isvAd = HucreMetni(satirlar[0], 1);
                string isvUnvan = HucreMetni(satirlar[1], 1);
                string isvEposta = HucreMetni(satirlar[2], 1);
                string isvTel = HucreMetni(satirlar[3], 1);

                AlanEkle(sonuc, "IsverenAdSoyad", isvAd);
                AlanEkle(sonuc, "IsverenUnvan", isvUnvan);
                AlanEkle(sonuc, "IsverenEposta", isvEposta);
                AlanEkle(sonuc, "IsverenTelefon", isvTel);

                sonuc.IsverenAlaniDoluMu =
                    !string.IsNullOrWhiteSpace(isvAd) &&
                    !string.IsNullOrWhiteSpace(isvUnvan) &&
                    !string.IsNullOrWhiteSpace(isvEposta) &&
                    !string.IsNullOrWhiteSpace(isvTel);

                // Kase/imza hucresinde gorsel, cizim veya eklenmis imza metni var mi kontrol eder
                var kaseHucre = HucreGetir(satirlar[1], 2);
                bool gorselVar = kaseHucre != null && (
                    kaseHucre.Descendants<Drawing>().Any() ||
                    kaseHucre.Descendants<Picture>().Any());

                string kaseMetin = (kaseHucre?.InnerText ?? string.Empty)
                    .Replace("İmza", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("Kaşe", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("/", "")
                    .Trim();

                sonuc.IsverenKaseImzaVarMi = gorselVar || !string.IsNullOrWhiteSpace(kaseMetin);
            }
        }

        // Tablo 3: Ogrenci onayi ve staj danismani onayi (ikisi de bos olmalidir)
        if (tablolar.Count > 3)
        {
            var onaySatiri = tablolar[3].Elements<TableRow>().FirstOrDefault();
            if (onaySatiri != null)
            {
                var ogrenciHucre = HucreGetir(onaySatiri, 0);
                var danismanHucre = HucreGetir(onaySatiri, 1);

                sonuc.OgrenciOnayiBosMu = OnayHucresiBosMu(ogrenciHucre, ogrenciMi: true);
                sonuc.DanismanOnayiBosMu = OnayHucresiBosMu(danismanHucre, ogrenciMi: false);
            }
        }

        sonuc.HamMetin = metinToplayici.ToString();
        sonuc.OkumaBasarili = !string.IsNullOrWhiteSpace(sonuc.HamMetin);
    }

    // Eski Word (.doc) dosyalarindan okunabilir metin cikarir
    private static void DocAnalizEt(string dosyaYolu, Ek16OkumaSonucu sonuc)
    {
        sonuc.KullanilanYontem = "Word (.doc Metin Okuma)";
        byte[] baytlar = File.ReadAllBytes(dosyaYolu);
        string ham = Encoding.UTF8.GetString(baytlar);
        string temiz = Regex.Replace(ham, @"[^\p{L}\p{N}\s\.\,\-\/\@\+\:\(\)]+", " ");
        sonuc.HamMetin = Regex.Replace(temiz, @"\s+", " ").Trim();
        sonuc.OkumaBasarili = sonuc.HamMetin.Length > 30;

        MetindenTemelAlanlariCikar(sonuc);
        MetindenOnayKontroluYap(sonuc);
    }

    // PDF dosyasini once metin olarak okur, taranmis/gorsel PDF ise OCR API'ye gonderir
    private async Task PdfAnalizEtAsync(string dosyaYolu, Ek16OkumaSonucu sonuc)
    {
        sonuc.KullanilanYontem = "PDF (PdfPig Metin Okuma)";
        var sb = new StringBuilder();

        using (var document = PdfDocument.Open(dosyaYolu))
        {
            foreach (var page in document.GetPages())
            {
                sb.AppendLine(page.Text);
            }
        }

        sonuc.HamMetin = sb.ToString().Trim();

        // PDF icinde okunabilir metin yoksa taranmis belgedir, OCR API kullanilir
        if (sonuc.HamMetin.Length < 40)
        {
            sonuc.KullanilanYontem = "PDF (OCR / El Yazısı Okuma)";
            string ocrMetin = await OcrApiIleOkuAsync(dosyaYolu, "application/pdf");
            if (!string.IsNullOrWhiteSpace(ocrMetin))
            {
                sonuc.HamMetin = ocrMetin;
            }
        }

        sonuc.OkumaBasarili = !string.IsNullOrWhiteSpace(sonuc.HamMetin);
        MetindenTemelAlanlariCikar(sonuc);
        MetindenOnayKontroluYap(sonuc);
    }

    // JPEG/PNG belgelerini OCR API ile okur ve imza/kase bolgelerini piksel yogunluguna gore inceler
    private async Task GorselOcrAnalizEtAsync(string dosyaYolu, Ek16OkumaSonucu sonuc)
    {
        sonuc.KullanilanYontem = "Görsel (OCR/HTR + İmza/Kaşe Analizi)";
        string uzanti = Path.GetExtension(dosyaYolu).ToLowerInvariant();
        string mime = uzanti == ".png" ? "image/png" : "image/jpeg";

        string ocrMetin = await OcrApiIleOkuAsync(dosyaYolu, mime);
        sonuc.HamMetin = ocrMetin;
        sonuc.OkumaBasarili = !string.IsNullOrWhiteSpace(ocrMetin);

        if (!sonuc.OkumaBasarili)
        {
            sonuc.Uyarilar.Add("Görsel üzerinden metin okunamadı. Lütfen daha net bir fotoğraf yükleyiniz.");
        }

        MetindenTemelAlanlariCikar(sonuc);
        GorselImzaVeOnayBolgeleriniAnalizEt(dosyaYolu, sonuc);
    }

    // OCR.Space API uzerinden basili ve el yazisi (HTR) metinleri okur
    private async Task<string> OcrApiIleOkuAsync(string dosyaYolu, string mimeTipi)
    {
        try
        {
            using var form = new MultipartFormDataContent();
            byte[] dosyaBaytlari = await File.ReadAllBytesAsync(dosyaYolu);
            var dosyaIcerigi = new ByteArrayContent(dosyaBaytlari);
            dosyaIcerigi.Headers.ContentType = MediaTypeHeaderValue.Parse(mimeTipi);

            form.Add(dosyaIcerigi, "file", Path.GetFileName(dosyaYolu));
            form.Add(new StringContent(_ocrApiKey), "apikey");
            form.Add(new StringContent("tur"), "language");
            form.Add(new StringContent("2"), "OCREngine");
            form.Add(new StringContent("true"), "isTable");
            form.Add(new StringContent("true"), "scale");

            using var response = await _httpClient.PostAsync("https://api.ocr.space/parse/image", form);
            if (!response.IsSuccessStatusCode) return string.Empty;

            string json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("ParsedResults", out var sonuclar) ||
                sonuclar.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            foreach (var oge in sonuclar.EnumerateArray())
            {
                if (oge.TryGetProperty("ParsedText", out var text))
                {
                    sb.AppendLine(text.GetString());
                }
            }

            return sb.ToString().Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    // EK-16 gorselinde isveren kase/imza alaninin dolu, ogrenci ve danisman onay alanlarinin bos oldugunu kontrol eder
    private static void GorselImzaVeOnayBolgeleriniAnalizEt(string dosyaYolu, Ek16OkumaSonucu sonuc)
    {
        try
        {
            using var img = Image.Load<Rgba32>(dosyaYolu);
            int w = img.Width;
            int h = img.Height;

            // Isveren imza/kase kutusu (formun orta-alt sag bolgesi)
            double kaseYogunluk = MurekkepYogunluguHesapla(img,
                (int)(w * 0.56), (int)(h * 0.67), (int)(w * 0.90), (int)(h * 0.78), sadeceRenkliMurekkep: false);
            double renkliKase = MurekkepYogunluguHesapla(img,
                (int)(w * 0.56), (int)(h * 0.67), (int)(w * 0.90), (int)(h * 0.78), sadeceRenkliMurekkep: true);

            sonuc.IsverenKaseImzaVarMi = kaseYogunluk > 0.04 || renkliKase > 0.015;

            // Ogrenci onay imza satiri (alt sol bolge)
            double ogrenciImzaYogunluk = MurekkepYogunluguHesapla(img,
                (int)(w * 0.28), (int)(h * 0.87), (int)(w * 0.48), (int)(h * 0.93), sadeceRenkliMurekkep: true);
            sonuc.OgrenciOnayiBosMu = ogrenciImzaYogunluk < 0.025;

            // Staj danismani onay imza bolgesi (alt sag bolge)
            double danismanImzaYogunluk = MurekkepYogunluguHesapla(img,
                (int)(w * 0.65), (int)(h * 0.85), (int)(w * 0.92), (int)(h * 0.93), sadeceRenkliMurekkep: true);
            sonuc.DanismanOnayiBosMu = danismanImzaYogunluk < 0.025;
        }
        catch
        {
            sonuc.Uyarilar.Add("Görsel imza/kaşe analizi yapılamadı.");
        }
    }

    // Belirtilen dikdortgen bolgedeki koyu veya renkli (mavi/kirmizi kalem ve kase) piksel oranini hesaplar
    private static double MurekkepYogunluguHesapla(
        Image<Rgba32> img, int x1, int y1, int x2, int y2, bool sadeceRenkliMurekkep)
    {
        x1 = Math.Clamp(x1, 0, img.Width - 1);
        x2 = Math.Clamp(x2, x1 + 1, img.Width);
        y1 = Math.Clamp(y1, 0, img.Height - 1);
        y2 = Math.Clamp(y2, y1 + 1, img.Height);

        int toplam = 0;
        int murekkep = 0;

        for (int y = y1; y < y2; y += 2)
        {
            for (int x = x1; x < x2; x += 2)
            {
                toplam++;
                var p = img[x, y];
                int renkFarki = Math.Max(Math.Abs(p.R - p.G), Math.Max(Math.Abs(p.G - p.B), Math.Abs(p.R - p.B)));
                bool renkli = renkFarki > 28 && (p.R + p.G + p.B) < 620;
                bool koyu = (p.R + p.G + p.B) / 3 < 150;

                if (sadeceRenkliMurekkep ? renkli : (renkli || koyu))
                {
                    murekkep++;
                }
            }
        }

        return toplam == 0 ? 0 : (double)murekkep / toplam;
    }

    // Duz metin okunan PDF/OCR ciktilarindan temel alanlari regex ile ayiklar
    private static void MetindenTemelAlanlariCikar(Ek16OkumaSonucu sonuc)
    {
        string metin = sonuc.HamMetin ?? string.Empty;
        if (string.IsNullOrWhiteSpace(metin)) return;

        var tcMatch = Regex.Match(metin, @"\b[1-9]\d{10}\b");
        if (tcMatch.Success) AlanEkle(sonuc, "TcKimlik", tcMatch.Value);

        var telMatch = Regex.Match(metin, @"\+90\s*\d{3}\s*\d{3}\s*\d{2}\s*\d{2}");
        if (telMatch.Success) AlanEkle(sonuc, "Telefon", telMatch.Value);

        var epostaMatch = Regex.Match(metin, @"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}");
        if (epostaMatch.Success) AlanEkle(sonuc, "Eposta", epostaMatch.Value);

        var donemMatch = Regex.Match(metin, @"\b(20\d{2})\s*[-/]\s*(20\d{2})\s*(Güz|Bahar|Yaz)?\b", RegexOptions.IgnoreCase);
        if (donemMatch.Success) AlanEkle(sonuc, "OgretimYili", donemMatch.Value);

        // Isveren alani metinde dolu mu kontrolu
        sonuc.IsverenAlaniDoluMu =
            metin.Contains("İŞVEREN", StringComparison.OrdinalIgnoreCase) &&
            metin.Length > 200;
    }

    // PDF veya DOC icindeki onay bolumlerinin bos birakilip birakilmadigini kontrol eder
    private static void MetindenOnayKontroluYap(Ek16OkumaSonucu sonuc)
    {
        string metin = sonuc.HamMetin ?? string.Empty;

        // Ogrenci veya danisman onay satirinda tarih (gg.aa.yyyy) yazilmissa dolu kabul eder
        var ogrenciOnayMatch = Regex.Match(metin, @"arz ederim.{0,120}?Tarih\s*:\s*(\d{1,2}[./-]\d{1,2}[./-]\d{2,4})", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        sonuc.OgrenciOnayiBosMu = !ogrenciOnayMatch.Success;

        var danismanAdMatch = Regex.Match(metin, @"STAJ\s+DANIŞMANI\s+ONAYI.{0,120}?Adı\s*:\s*([A-Za-zÇĞİÖŞÜçğıöşü]{2,})", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        sonuc.DanismanOnayiBosMu = !danismanAdMatch.Success;

        // Kase/imza metin PDF'lerinde belirgin bir ibare veya isveren bilgileri uzerinden degerlendirilir
        sonuc.IsverenKaseImzaVarMi = sonuc.IsverenAlaniDoluMu;
    }

    // Word onay hucresinin sadece sablon metninden olusup olusmadigini (bos olup olmadigini) kontrol eder
    private static bool OnayHucresiBosMu(TableCell? hucre, bool ogrenciMi)
    {
        if (hucre == null) return true;

        // Hucrede imza gorseli veya cizim eklenmisse bos degildir
        if (hucre.Descendants<Drawing>().Any() || hucre.Descendants<Picture>().Any())
            return false;

        string metin = hucre.InnerText ?? string.Empty;

        if (ogrenciMi)
        {
            var tarihSonrasi = Regex.Match(metin, @"Tarih\s*:(.*)İmza\s*:(.*)", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!tarihSonrasi.Success) return true;

            string tarihDegeri = tarihSonrasi.Groups[1].Value.Trim();
            string imzaDegeri = tarihSonrasi.Groups[2].Value.Trim();
            return string.IsNullOrWhiteSpace(tarihDegeri) && string.IsNullOrWhiteSpace(imzaDegeri);
        }
        else
        {
            string temiz = Regex.Replace(metin, @"(Adı|Soyadı|Tarih|İmza|\:|\s)", "", RegexOptions.IgnoreCase);
            return string.IsNullOrWhiteSpace(temiz);
        }
    }

    // Saglik yardim statusu hucresinde isaretlenen rakami (1-6) bulur
    private static string SaglikStatuBul(string hucreMetni)
    {
        if (string.IsNullOrWhiteSpace(hucreMetni)) return string.Empty;

        var isaretli = Regex.Match(hucreMetni, @"([1-6])\s*[-–]\s*([xX✓✔☑■●\*]|evet|seçili)", RegexOptions.IgnoreCase);
        if (isaretli.Success) return isaretli.Groups[1].Value;

        var sadeceRakam = Regex.Match(hucreMetni.Trim(), @"^[1-6]$");
        return sadeceRakam.Success ? sadeceRakam.Value : string.Empty;
    }

    private static TableCell? HucreGetir(TableRow satir, int indeks)
    {
        var hucreler = satir.Elements<TableCell>().ToList();
        return indeks < hucreler.Count ? hucreler[indeks] : null;
    }

    private static string HucreMetni(TableRow satir, int indeks)
    {
        return (HucreGetir(satir, indeks)?.InnerText ?? string.Empty).Trim();
    }

    private static void AlanEkle(Ek16OkumaSonucu sonuc, string anahtar, string deger)
    {
        if (!string.IsNullOrWhiteSpace(deger))
            sonuc.Alanlar[anahtar] = deger.Trim();
    }
}