using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DosyaAra.App.Controls;

/// <summary>
/// Küçük radar: dizin taranırken veya içerik aranırken ışın döner, bulunanlar ekranda nokta olarak belirir.
/// İş bitince ışın durur; boşta hiçbir animasyon çalışmaz.
/// </summary>
public sealed class Radar : FrameworkElement
{
    private const int EnCokNokta = 14;
    private static readonly DependencyProperty AciProperty = DependencyProperty.Register(
        "Aci", typeof(double), typeof(Radar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CalisiyorProperty = DependencyProperty.Register(
        nameof(Calisiyor), typeof(bool), typeof(Radar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Radar)d).Ayarla()));
    public static readonly DependencyProperty BulunanProperty = DependencyProperty.Register(
        nameof(Bulunan), typeof(int), typeof(Radar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Radar()
    {
        Width = Height = 52;
        IsHitTestVisible = false;
        Loaded += (_, _) => { OrtakTema.Tema.Degisti -= InvalidateVisual; OrtakTema.Tema.Degisti += InvalidateVisual; };
        Unloaded += (_, _) => OrtakTema.Tema.Degisti -= InvalidateVisual;
        IsVisibleChanged += (_, _) => Ayarla();
    }

    public bool Calisiyor { get => (bool)GetValue(CalisiyorProperty); set => SetValue(CalisiyorProperty, value); }
    public int Bulunan { get => (int)GetValue(BulunanProperty); set => SetValue(BulunanProperty, value); }

    /// <summary>Sonuç sayısını okunur kalan bir nokta sayısına indirger: 1–9 aynen, sonrası yavaşlayarak artar.</summary>
    public static int NoktaSayisi(int bulunan) => bulunan <= 0 ? 0
        : bulunan < 10 ? bulunan
        : Math.Min(EnCokNokta, 9 + (int)Math.Log10(bulunan));

    private void Ayarla()
    {
        if (Calisiyor && IsVisible && OrtakTema.Tema.AnimasyonAcik)
        {
            var don = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.2)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(don, 30);
            BeginAnimation(AciProperty, don);
        }
        else BeginAnimation(AciProperty, null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var yari = Math.Min(ActualWidth, ActualHeight) / 2 - 1;
        if (yari <= 4) return;
        var orta = new Point(ActualWidth / 2, ActualHeight / 2);
        var vurgu = OrtakTema.Tema.Firca("T.Vurgu");
        var cizgi = Kalem(OrtakTema.Tema.Firca("T.CizgiGuclu"), 1);

        dc.DrawEllipse(OrtakTema.Tema.Firca("T.VurguZemin"), cizgi, orta, yari, yari);
        dc.DrawEllipse(null, cizgi, orta, yari * 0.66, yari * 0.66);
        dc.DrawEllipse(null, cizgi, orta, yari * 0.33, yari * 0.33);
        dc.DrawLine(cizgi, new Point(orta.X - yari, orta.Y), new Point(orta.X + yari, orta.Y));
        dc.DrawLine(cizgi, new Point(orta.X, orta.Y - yari), new Point(orta.X, orta.Y + yari));

        var aci = (double)GetValue(AciProperty);
        if (Calisiyor)
        {
            // Işının ardındaki iz: üst üste soluk dilimler.
            for (var i = 0; i < 5; i++)
            {
                dc.PushOpacity(0.11);
                dc.DrawGeometry(vurgu, null, Dilim(orta, yari, aci - 14 * (i + 1), aci));
                dc.Pop();
            }
            dc.DrawLine(Kalem(vurgu, 2), orta, Uc(orta, yari, aci));
        }

        for (var i = 0; i < NoktaSayisi(Bulunan); i++)
        {
            // Altın açı: noktalar rastgele görünür ama her çizimde aynı yerdedir.
            var noktaAci = i * 137.508 + 40;
            var uzaklik = yari * (0.22 + 0.66 * ((i * 0.618034 + 0.35) % 1));
            var fark = ((aci - noktaAci) % 360 + 360) % 360;
            dc.PushOpacity(Calisiyor ? 1 - 0.65 * fark / 360 : 1);
            dc.DrawEllipse(vurgu, null, Uc(orta, uzaklik, noktaAci), 2.3, 2.3);
            dc.Pop();
        }
    }

    private static Point Uc(Point orta, double yari, double derece)
    {
        var r = (derece - 90) * Math.PI / 180;
        return new Point(orta.X + yari * Math.Cos(r), orta.Y + yari * Math.Sin(r));
    }

    private static StreamGeometry Dilim(Point orta, double yari, double bas, double son)
    {
        var sekil = new StreamGeometry();
        using (var g = sekil.Open())
        {
            g.BeginFigure(orta, true, true);
            g.LineTo(Uc(orta, yari, bas), false, false);
            g.ArcTo(Uc(orta, yari, son), new Size(yari, yari), 0, son - bas > 180, SweepDirection.Clockwise, false, false);
        }
        sekil.Freeze();
        return sekil;
    }

    private static Pen Kalem(Brush renk, double kalinlik)
    {
        var kalem = new Pen(renk, kalinlik);
        kalem.Freeze();
        return kalem;
    }
}
