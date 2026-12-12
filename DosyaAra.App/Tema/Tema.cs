// Ortak tema: bu dosyanın aslı Dev\ortak-tema içindedir; uygulamalara dagit.ps1 ile kopyalanır.
#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace OrtakTema;

// Takma adlar ad alanının içinde: WinForms kullanan projelerde System.Drawing ile çakışmaz.
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using SystemColors = System.Windows.SystemColors;

/// <summary>
/// Açık/koyu renkleri kurar, Windows ayarı değişince günceller ve başlık çubuğunu pencere zeminine boyar.
/// Boşta zamanlayıcı veya animasyon çalıştırmaz.
/// </summary>
public static class Tema
{
    private static readonly ConditionalWeakTable<Window, object> Boyananlar = new();
    private static ResourceDictionary? _kaynaklar;
    private static Color _vurguAcik;
    private static Color _vurguKoyu;
    private static bool? _zorla;
    private static bool _olaylarKuruldu;

    /// <summary>Şu an koyu tema mı kullanılıyor?</summary>
    public static bool Koyu { get; private set; }

    /// <summary>Renkler yenilendiğinde (arayüz iş parçacığında) tetiklenir.</summary>
    public static event Action? Degisti;

    /// <summary>Kullanıcı Windows'ta animasyonları kapattıysa süs hareketleri de oynatılmaz.</summary>
    public static bool AnimasyonAcik => SystemParameters.ClientAreaAnimation && !SystemParameters.IsRemoteSession;

    /// <param name="koyu">true/false: uygulamanın kendi ayarı. null: Windows ayarını izle.</param>
    public static void Kur(Application uygulama, string vurguAcik, string vurguKoyu, bool? koyu = null)
    {
        _kaynaklar = uygulama.Resources;
        _vurguAcik = Renk(vurguAcik);
        _vurguKoyu = Renk(vurguKoyu);

        if (!_olaylarKuruldu)
        {
            _olaylarKuruldu = true;
            // Loaded sınıf işleyicisi WPF'te güvenilir değil; SizeChanged her pencerede gösterilmeden önce gelir.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent,
                new SizeChangedEventHandler((s, _) => { if (s is Window w) PencereyiBoya(w, zorla: false); }));
            SystemEvents.UserPreferenceChanged += WindowsAyariDegisti;
            uygulama.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= WindowsAyariDegisti;
        }

        Ayarla(koyu);
    }

    public static void Ayarla(bool? koyu)
    {
        _zorla = koyu;
        Uygula(koyu ?? WindowsKoyuMu());
    }

    /// <summary>"dark" / "light" / "system" biçimindeki uygulama ayarını çevirir.</summary>
    public static bool? Coz(string? ayar) => ayar?.Trim().ToLowerInvariant() switch
    {
        "dark" => true,
        "light" => false,
        _ => null
    };

    public static bool WindowsKoyuMu()
    {
        // Yalnız deneme ve ekran görüntüsü için: ORTAK_TEMA=koyu|acik
        if (Environment.GetEnvironmentVariable("ORTAK_TEMA") is "koyu" or "acik")
            return Environment.GetEnvironmentVariable("ORTAK_TEMA") == "koyu";

        try
        {
            using var anahtar = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return anahtar?.GetValue("AppsUseLightTheme") is int deger && deger == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static Color Karistir(Color a, Color b, double oran) => Color.FromArgb(
        255,
        (byte)Math.Round(a.R + (b.R - a.R) * oran),
        (byte)Math.Round(a.G + (b.G - a.G) * oran),
        (byte)Math.Round(a.B + (b.B - a.B) * oran));

    /// <summary>Kodla çizilen yerler için güncel tema fırçası (ör. Firca("T.Vurgu")).</summary>
    public static Brush Firca(string anahtar) =>
        _kaynaklar?[anahtar] as Brush ?? Application.Current?.TryFindResource(anahtar) as Brush ?? Brushes.Gray;

    private static void WindowsAyariDegisti(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_zorla is not null || e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color)) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var koyu = WindowsKoyuMu();
            if (_zorla is null && koyu != Koyu) Uygula(koyu);
        });
    }

    private static void Uygula(bool koyu)
    {
        Koyu = koyu;
        if (_kaynaklar is null) return;

        var vurgu = koyu ? _vurguKoyu : _vurguAcik;
        // Griler, uygulamanın vurgu renginden hafifçe pay alır; her uygulamanın kendi sıcaklığı olur.
        var ton = koyu ? 0.035 : 0.025;
        Color Gri(string acik, string koyusu) => Karistir(Renk(koyu ? koyusu : acik), vurgu, ton);

        var zemin = Gri("#F6F6F8", "#16171A");
        var yuzey = koyu ? Gri("#FFFFFF", "#1E2024") : Colors.White;
        Koy("T.Zemin", zemin);
        Koy("T.Yuzey", yuzey);
        Koy("T.Yuzey2", Gri("#EEEFF2", "#292B31"));
        Koy("T.Ustunde", Gri("#E6E8EC", "#32353C"));
        Koy("T.Cizgi", Gri("#E0E2E7", "#2F3238"));
        Koy("T.CizgiGuclu", Gri("#C4C8D0", "#4A4E58"));
        Koy("T.Yazi", Gri("#1A1C20", "#ECEDF0"));
        Koy("T.Soluk", Gri("#5F6570", "#A0A6B1"));
        Koy("T.Vurgu", vurgu);
        Koy("T.VurguUstunde", Karistir(vurgu, koyu ? Colors.White : Colors.Black, 0.12));
        Koy("T.VurguBasili", Karistir(vurgu, Colors.Black, 0.2));
        Koy("T.VurguZemin", Karistir(yuzey, vurgu, koyu ? 0.22 : 0.13));
        Koy("T.VurguYazi", Parlaklik(vurgu) > 0.25 ? Renk("#15171A") : Colors.White);
        Koy("T.Tehlike", Renk(koyu ? "#FF8A80" : "#C0302B"));
        Koy("T.TehlikeZemin", Karistir(yuzey, Renk("#E5484D"), koyu ? 0.22 : 0.12));
        Koy("T.Basari", Renk(koyu ? "#63D297" : "#1C7C4A"));
        Koy("T.BasariZemin", Karistir(yuzey, Renk("#2FA968"), koyu ? 0.22 : 0.14));
        Koy("T.Uyari", Renk(koyu ? "#F2BE5C" : "#8A5A00"));
        Koy("T.UyariZemin", Karistir(yuzey, Renk("#E0A020"), koyu ? 0.22 : 0.16));

        // Biçemi bizde olmayan birkaç yerleşik parça (kaydırma köşesi gibi) sistem renklerine bakar.
        _kaynaklar[SystemColors.ControlBrushKey] = Brushes.Transparent;
        _kaynaklar[SystemColors.ControlTextBrushKey] = _kaynaklar["T.Yazi"];
        _kaynaklar[SystemColors.WindowBrushKey] = _kaynaklar["T.Yuzey"];
        _kaynaklar[SystemColors.WindowTextBrushKey] = _kaynaklar["T.Yazi"];
        _kaynaklar[SystemColors.GrayTextBrushKey] = _kaynaklar["T.Soluk"];

        if (Application.Current is { } uygulama)
        {
            foreach (Window pencere in uygulama.Windows) PencereyiBoya(pencere, zorla: true);
        }

        Degisti?.Invoke();
    }

    private static void Koy(string anahtar, Color renk)
    {
        var firca = new SolidColorBrush(renk);
        firca.Freeze();
        _kaynaklar![anahtar] = firca;
        _kaynaklar[anahtar + ".Renk"] = renk;
    }

    private static Color Renk(string onaltilik) => (Color)ColorConverter.ConvertFromString(onaltilik);

    private static double Parlaklik(Color c)
    {
        static double D(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * D(c.R) + 0.7152 * D(c.G) + 0.0722 * D(c.B);
    }

    private static void PencereyiBoya(Window pencere, bool zorla)
    {
        if (!zorla && Boyananlar.TryGetValue(pencere, out _)) return;
        if (pencere.AllowsTransparency) return;

        var tutamac = new WindowInteropHelper(pencere).Handle;
        if (tutamac == IntPtr.Zero)
        {
            if (!zorla) pencere.Dispatcher.BeginInvoke(() => PencereyiBoya(pencere, false), DispatcherPriority.Loaded);
            return;
        }

        Boyananlar.AddOrUpdate(pencere, Boyananlar);
        if (_kaynaklar?["T.Zemin.Renk"] is not Color zemin || _kaynaklar["T.Yazi.Renk"] is not Color yazi) return;

        // Eski Windows sürümlerinde bu öznitelikler yoktur; çağrı hata kodu döner ve pencere normal kalır.
        Oznitelik(tutamac, 20, Koyu ? 1 : 0);          // koyu başlık düğmeleri
        Oznitelik(tutamac, 35, ColorRef(zemin));       // başlık çubuğu rengi
        Oznitelik(tutamac, 36, ColorRef(yazi));        // başlık yazısı
        if (pencere.WindowStyle == WindowStyle.None) Oznitelik(tutamac, 33, 2); // yuvarlak köşe
    }

    /// <summary>
    /// Pencere açılınca bulunduğu ekrandan taşıyorsa küçültüp içeri alır. Ekranların ölçeği farklıysa
    /// SystemParameters.WorkArea yalnız ana ekranı anlattığı için bu iş gerçek piksellerle yapılır.
    /// </summary>
    public static void EkranaSigdir(Window pencere)
    {
        pencere.Loaded += (_, _) =>
        {
            if (pencere.WindowState != WindowState.Normal) return;
            var tutamac = new WindowInteropHelper(pencere).Handle;
            var ekran = new EkranBilgisi { Boyut = Marshal.SizeOf<EkranBilgisi>() };
            if (!GetWindowRect(tutamac, out var p) || !GetMonitorInfo(MonitorFromWindow(tutamac, 2), ref ekran)) return;
            var (x, y, en, boy) = Sigdir((p.Sol, p.Ust, p.Sag - p.Sol, p.Alt - p.Ust),
                (ekran.Calisma.Sol, ekran.Calisma.Ust, ekran.Calisma.Sag - ekran.Calisma.Sol, ekran.Calisma.Alt - ekran.Calisma.Ust));
            if ((x, y, en, boy) != (p.Sol, p.Ust, p.Sag - p.Sol, p.Alt - p.Ust))
                SetWindowPos(tutamac, IntPtr.Zero, x, y, en, boy, 0x14); // sırayı ve odağı değiştirme
        };
    }

    /// <summary>Pencereyi alana sığdırır: gerekirse küçültür, sonra içeri kaydırır. Sığıyorsa dokunmaz.</summary>
    public static (int X, int Y, int En, int Boy) Sigdir((int X, int Y, int En, int Boy) pencere, (int X, int Y, int En, int Boy) alan)
    {
        // Pencerenin görünmez boyutlandırma kenarı ekrandan birkaç piksel taşabilir; bu normaldir.
        if (pencere.En <= alan.En + 16 && pencere.Boy <= alan.Boy + 8) return pencere;
        var en = Math.Min(pencere.En, alan.En);
        var boy = Math.Min(pencere.Boy, alan.Boy);
        return (Math.Clamp(pencere.X, alan.X, alan.X + alan.En - en), Math.Clamp(pencere.Y, alan.Y, alan.Y + alan.Boy - boy), en, boy);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dikdortgen { public int Sol, Ust, Sag, Alt; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EkranBilgisi { public int Boyut; public Dikdortgen Tum, Calisma; public uint Bayrak; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Dikdortgen rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref EkranBilgisi info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static void Oznitelik(IntPtr tutamac, int oznitelik, int deger)
    {
        try
        {
            _ = DwmSetWindowAttribute(tutamac, oznitelik, ref deger, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Görsel ayrıntı; olmaması uygulamayı etkilemez.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
