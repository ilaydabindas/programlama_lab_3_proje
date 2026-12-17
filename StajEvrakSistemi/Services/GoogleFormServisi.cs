using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using StajEvrakSistemi.Models;

namespace StajEvrakSistemi.Services;

public class GoogleFormServisi : IFormAktarimServisi
{
    private readonly HttpClient _httpClient;

    public GoogleFormServisi(IHttpClientFactory httpClientFactory)
    {
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(15);
    }

    // Girilen bağlantının geçerli ve erişilebilir bir Google Form olup olmadığını kontrol eder
    public async Task<(bool Gecerli, string Mesaj)> UrlGecerliMiAsync(string googleFormUrl)
    {
        if (string.IsNullOrWhiteSpace(googleFormUrl))
            return (false, "Google Form URL alanı boş bırakılamaz.");

        if (!Uri.TryCreate(googleFormUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return (false, "Geçersiz URL formatı. Lütfen geçerli bir Google Form linki giriniz.");
        }

        bool googleFormHostu =
            (uri.Host.Equals("docs.google.com", StringComparison.OrdinalIgnoreCase) &&
             uri.AbsolutePath.Contains("/forms/", StringComparison.OrdinalIgnoreCase))
            || uri.Host.Equals("forms.gle", StringComparison.OrdinalIgnoreCase);

        if (!googleFormHostu)
            return (false, "Girilen bağlantı geçerli bir Google Form URL'si değil.");

        try
        {
            using var response = await _httpClient.GetAsync(uri);
            if (!response.IsSuccessStatusCode)
                return (false, $"Google Form bağlantısına erişilemedi (HTTP {(int)response.StatusCode}).");

            // Form sayfasının herkese açık olduğunu sayfa içeriğinden doğrular
            string html = await response.Content.ReadAsStringAsync();
            if (!html.Contains("FB_PUBLIC_LOAD_DATA_", StringComparison.OrdinalIgnoreCase))
                return (false, "Bağlantı herkese açık bir Google Form sayfası değil.");

            return (true, "Google Form URL'si geçerli.");
        }
        catch (Exception ex)
        {
            return (false, $"Google Form doğrulanırken hata oluştu: {ex.Message}");
        }
    }

    // Tamamlanan başvurunun bilgilerini Google Form'a otomatik olarak kaydeder
    public async Task<(bool Basarili, string Mesaj)> FormuOtomatikDoldurAsync(StajBasvurusu basvuru)
    {
        var (gecerli, hataMesaji) = await UrlGecerliMiAsync(basvuru.GoogleFormUrl);
        if (!gecerli) return (false, hataMesaji);

        try
        {
            using var getResponse = await _httpClient.GetAsync(basvuru.GoogleFormUrl.Trim());
            string gercekUrl = getResponse.RequestMessage?.RequestUri?.ToString() ?? basvuru.GoogleFormUrl.Trim();
            string html = await getResponse.Content.ReadAsStringAsync();

            // Form görüntüleme adresini form gönderim adresine çevirir
            string postUrl = gercekUrl.Split('?')[0];
            if (postUrl.EndsWith("/viewform", StringComparison.OrdinalIgnoreCase))
                postUrl = postUrl[..^"/viewform".Length] + "/formResponse";
            else if (!postUrl.EndsWith("/formResponse", StringComparison.OrdinalIgnoreCase))
                postUrl = postUrl.TrimEnd('/') + "/formResponse";

            // Form üzerindeki soru başlıklarını ve alan kodlarını okur
            var alanEslesmeleri = FormAlanlariniCikar(html);
            if (alanEslesmeleri.Count == 0)
                return (false, "Google Form üzerindeki sorular okunamadı.");

            // Her soruyu başvuru bilgisindeki karşılığıyla eşleştirir
            var formVerisi = new List<KeyValuePair<string, string>>();
            foreach (var (baslik, entryId) in alanEslesmeleri)
            {
                string deger = BasligaGoreDegerBul(baslik, basvuru);
                formVerisi.Add(new KeyValuePair<string, string>($"entry.{entryId}", deger));
            }

            using var content = new FormUrlEncodedContent(formVerisi);
            using var postResponse = await _httpClient.PostAsync(postUrl, content);

            if (postResponse.IsSuccessStatusCode)
                return (true, $"Google Form başarıyla otomatik dolduruldu ({formVerisi.Count} alan gönderildi).");

            return (false, $"Google Form gönderimi başarısız oldu (HTTP {(int)postResponse.StatusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Google Form doldurulurken hata oluştu: {ex.Message}");
        }
    }

    // Google Form sayfa kaynağından soru başlıklarını ve alan numaralarını ayıklar
    private static List<(string Baslik, string EntryId)> FormAlanlariniCikar(string html)
    {
        var sonuc = new List<(string, string)>();
        var match = Regex.Match(html, @"var\s+FB_PUBLIC_LOAD_DATA_\s*=\s*(\[.*?\]);", RegexOptions.Singleline);
        if (!match.Success) return sonuc;

        using var doc = JsonDocument.Parse(match.Groups[1].Value);
        var kok = doc.RootElement;
        if (kok.GetArrayLength() < 2 || kok[1].ValueKind != JsonValueKind.Array || kok[1].GetArrayLength() < 2)
            return sonuc;

        var sorular = kok[1][1];
        if (sorular.ValueKind != JsonValueKind.Array) return sonuc;

        foreach (var soru in sorular.EnumerateArray())
        {
            if (soru.ValueKind != JsonValueKind.Array || soru.GetArrayLength() < 5) continue;
            string baslik = soru[1].GetString() ?? "";
            var detaylar = soru[4];
            if (detaylar.ValueKind != JsonValueKind.Array || detaylar.GetArrayLength() == 0) continue;

            var ilkDetay = detaylar[0];
            if (ilkDetay.ValueKind == JsonValueKind.Array && ilkDetay.GetArrayLength() > 0)
            {
                string entryId = ilkDetay[0].ToString();
                if (!string.IsNullOrWhiteSpace(entryId))
                    sonuc.Add((baslik, entryId));
            }
        }

        return sonuc;
    }

    // Soru başlığına göre gönderilecek başvuru bilgisini belirler
    private static string BasligaGoreDegerBul(string baslik, StajBasvurusu b)
    {
        string norm = Normalizasyon(baslik);

        if (norm.Contains("telefon") || norm.Contains("iletisim") || norm.Contains("tel"))
            return b.Telefon;
        if (norm.Contains("eposta") || norm.Contains("e posta") || norm.Contains("mail"))
            return b.Eposta;
        if (norm.Contains("ogrenci") && (norm.Contains("no") || norm.Contains("numara")))
            return b.OgrenciNo;
        if (norm.Contains("soyad") && !norm.Contains("ad soyad") && !norm.Contains("adi soyadi"))
            return b.Soyad;
        if (norm.Contains("ad soyad") || norm.Contains("adi soyadi"))
            return b.AdSoyad;
        if (norm.Contains("isletme") || norm.Contains("firma") || norm.Contains("kurum"))
            return b.IsletmeAdiVeAdresi;
        if (norm.Contains("tc") || norm.Contains("t c") || norm.Contains("kimlik") || norm.Contains("uyru"))
            return b.TcVeUyrukEk17;
        if (norm.Contains("dogum"))
            return b.DogumTarihi;
        if (norm.Contains("saglik"))
            return b.SaglikYardimiStatusu;
        if (norm.Contains("baslangic") || norm.Contains("baslama"))
            return b.BaslangicTarihi;
        if (norm.Contains("bitis"))
            return b.BitisTarihi;
        if (norm.Contains("devam etmedigi") || norm.Contains("devamsiz"))
            return string.IsNullOrWhiteSpace(b.DevamEtmedigiGunler) ? "Yok" : b.DevamEtmedigiGunler;
        if (norm.Contains("gun") && norm.Contains("sayi"))
            return b.StajGunSayisi.ToString();
        if (norm.Contains("yurtdisi") || norm.Contains("yurt disi"))
            return b.YurtdisiStajiMi;
        if (norm.Contains("ad"))
            return b.Ad;

        return "";
    }

    // Başlık karşılaştırmasını kolaylaştırmak için metni küçük harfe çevirip sadeleştirir
    private static string Normalizasyon(string metin)
    {
        var kucuk = (metin ?? "").ToLower(new CultureInfo("tr-TR"))
            .Replace("ğ", "g").Replace("ü", "u").Replace("ş", "s")
            .Replace("ı", "i").Replace("ö", "o").Replace("ç", "c")
            .Replace(".", " ").Replace("-", " ").Replace("/", " ");
        return Regex.Replace(kucuk, @"\s+", " ").Trim();
    }
}