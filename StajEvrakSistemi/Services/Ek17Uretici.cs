using ClosedXML.Excel;
using StajEvrakSistemi.Models;

namespace StajEvrakSistemi.Services;

public class Ek17Uretici : IBelgeUretici
{
    private readonly IWebHostEnvironment _env;

    public Ek17Uretici(IWebHostEnvironment env)
    {
        _env = env;
    }

    // Orijinal EK-17 Excel sablonunu tamamlanan basvurularla doldurup indirilebilir hale getirir
    public byte[] Ek17ExcelOlustur(List<StajBasvurusu> tamamlananBasvurular, string bolumAdi, string donem)
    {
        string sablonYolu = Path.Combine(_env.WebRootPath, "sablonlar", "ek17_sablon.xlsx");
        if (!File.Exists(sablonYolu))
        {
            throw new FileNotFoundException("EK-17 şablon dosyası (wwwroot/sablonlar/ek17_sablon.xlsx) bulunamadı.");
        }

        using var workbook = new XLWorkbook(sablonYolu);
        var ws = workbook.Worksheet("Ek17 Formu");

        // Ust basliklardaki bolum ve egitim donemi bilgilerini gunceller
        string guvenliBolum = string.IsNullOrWhiteSpace(bolumAdi)
            ? (tamamlananBasvurular.FirstOrDefault()?.OkuduguBolum ?? "YAZILIM")
            : bolumAdi;

        string guvenliDonem = string.IsNullOrWhiteSpace(donem)
            ? (tamamlananBasvurular.FirstOrDefault()?.TeslimYili ?? "2026-2027")
            : donem;

        string bolumBaslik = guvenliBolum.Contains("MÜHENDİSLİĞİ", StringComparison.OrdinalIgnoreCase)
            ? $"KOCAELİ ÜNİVERSİTESİ {guvenliBolum.ToUpper(new System.Globalization.CultureInfo("tr-TR"))} BÖLÜMÜ"
            : $"KOCAELİ ÜNİVERSİTESİ {guvenliBolum.ToUpper(new System.Globalization.CultureInfo("tr-TR"))} MÜHENDİSLİĞİ BÖLÜMÜ";

        ws.Cell("B2").Value = bolumBaslik;
        ws.Cell("B3").Value = $"{guvenliDonem.ToUpper(new System.Globalization.CultureInfo("tr-TR"))} EĞİTİM ÖĞRETİM DÖNEMİ STAJ BAŞVURU LİSTESİ";

        // Sablonda hazir 17 satir (6..22) vardir; 17'den fazla ogrenci varsa dipnotlardan once satir ekler
        int hazirSatirSayisi = 17;
        int ekSatir = Math.Max(0, tamamlananBasvurular.Count - hazirSatirSayisi);
        if (ekSatir > 0)
        {
            ws.Row(23).InsertRowsAbove(ekSatir);
        }

        int baslangicSatiri = 6;
        for (int i = 0; i < tamamlananBasvurular.Count; i++)
        {
            var b = tamamlananBasvurular[i];
            int satir = baslangicSatiri + i;

            ws.Cell(satir, 2).Value = i + 1;                                                               // B: Sira No
            ws.Cell(satir, 3).Value = b.Ad;                                                                // C: Adi
            ws.Cell(satir, 4).Value = b.Soyad;                                                             // D: Soyadi
            ws.Cell(satir, 5).Value = b.TcVeUyrukEk17;                                                     // E: TC No / Uyrugu
            ws.Cell(satir, 6).Value = b.DogumTarihi;                                                       // F: Dogum Tarihi
            ws.Cell(satir, 7).Value = b.SaglikYardimiStatusu;                                              // G: Saglik Yardim Statusu
            ws.Cell(satir, 8).Value = b.BaslangicTarihi;                                                   // H: Staj Baslangic Tarihi
            ws.Cell(satir, 9).Value = b.BitisTarihi;                                                       // I: Staj Bitis Tarihi
            ws.Cell(satir, 10).Value = b.StajGunSayisi;                                                    // J: Staj Yaptigi Gun Sayisi
            ws.Cell(satir, 11).Value = string.IsNullOrWhiteSpace(b.DevamEtmedigiGunler) ? "Yok" : b.DevamEtmedigiGunler; // K: Devam Etmedigi Gunler
            ws.Cell(satir, 12).Value = b.YurtdisiStajiMi;                                                  // L: Yurtdisi Staji mi (E/H)
            ws.Cell(satir, 13).Value = b.IsletmeAdiVeAdresi;                                               // M: Isletme Adi-Adresi
        }

        // Alt kisimdaki duzenleme tarihini gunceller
        int tarihSatiri = 27 + ekSatir;
        ws.Cell(tarihSatiri, 3).Value = $"Tarih : {DateTime.Now:dd.MM.yyyy}";

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }
}