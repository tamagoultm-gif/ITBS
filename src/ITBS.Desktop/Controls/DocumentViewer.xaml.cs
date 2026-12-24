using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using ITBS.Desktop.Services;
using MaterialDesignThemes.Wpf;

namespace ITBS.Desktop.Controls;

/// <summary>Visionneuse de pièces (PDF et images) avec zoom et rotation.</summary>
public partial class DocumentViewer : UserControl
{
    public static readonly DependencyProperty FileProperty = DependencyProperty.Register(nameof(File), typeof(DownloadedFile),
        typeof(DocumentViewer), new PropertyMetadata(null, (d, e) => _ = ((DocumentViewer)d).RenderAsync()));
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(nameof(Placeholder), typeof(string),
        typeof(DocumentViewer), new PropertyMetadata("Sélectionnez une pièce pour l'afficher.", (d, e) => ((DocumentViewer)d).PlaceholderText.Text = (string)e.NewValue));
    public static readonly DependencyProperty PageWidthProperty = DependencyProperty.Register(nameof(PageWidth), typeof(double),
        typeof(DocumentViewer), new PropertyMetadata(600d));
    public static readonly DependencyProperty RotationProperty = DependencyProperty.Register(nameof(Rotation), typeof(double),
        typeof(DocumentViewer), new PropertyMetadata(0d));

    private double _zoom = 1;
    private int _renderVersion;

    public DocumentViewer()
    {
        InitializeComponent();
        SizeChanged += (_, _) => { if (_zoom == 1) ApplyZoom(); };
    }

    public DownloadedFile? File { get => (DownloadedFile?)GetValue(FileProperty); set => SetValue(FileProperty, value); }
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public double PageWidth { get => (double)GetValue(PageWidthProperty); set => SetValue(PageWidthProperty, value); }
    public double Rotation { get => (double)GetValue(RotationProperty); set => SetValue(RotationProperty, value); }

    private async Task RenderAsync()
    {
        var version = ++_renderVersion;
        PagesHost.ItemsSource = null;
        Rotation = 0;
        _zoom = 1;
        var file = File;
        if (file is null)
        {
            ShowPlaceholder(PackIconKind.FileDocumentOutline, Placeholder);
            InfoLabel.Text = "";
            return;
        }
        Placeholder_Hide();
        Busy.Visibility = Visibility.Visible;
        try
        {
            List<BitmapSource> pages = await PdfPreview.RenderAnyAsync(file.Content, file.ContentType);
            if (version != _renderVersion) return;
            PagesHost.ItemsSource = pages;
            InfoLabel.Text = $"{file.FileName} · {pages.Count} page(s)";
            ApplyZoom();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Aperçu du document");
            if (version == _renderVersion)
                ShowPlaceholder(PackIconKind.FileAlertOutline, "Aperçu impossible : " + ex.Message);
        }
        finally
        {
            if (version == _renderVersion) Busy.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowPlaceholder(PackIconKind icon, string text)
    {
        PlaceholderIcon.Kind = icon;
        PlaceholderText.Text = text;
        PlaceholderPanel.Visibility = Visibility.Visible;
    }

    private void Placeholder_Hide() => PlaceholderPanel.Visibility = Visibility.Collapsed;

    private void ApplyZoom()
    {
        var available = Math.Max(200, Scroller.ActualWidth - 48);
        var rotated = Math.Abs(Rotation % 180) > 1;
        PageWidth = (rotated ? Math.Min(available, Math.Max(200, Scroller.ActualHeight - 40)) : available) * _zoom;
        ZoomLabel.Text = $"{_zoom * 100:0} %";
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) { _zoom = Math.Min(4, _zoom * 1.25); ApplyZoom(); }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) { _zoom = Math.Max(0.25, _zoom / 1.25); ApplyZoom(); }
    private void Fit_Click(object sender, RoutedEventArgs e) { _zoom = 1; ApplyZoom(); }
    private void RotateLeft_Click(object sender, RoutedEventArgs e) { Rotation = (Rotation + 270) % 360; ApplyZoom(); }
    private void RotateRight_Click(object sender, RoutedEventArgs e) { Rotation = (Rotation + 90) % 360; ApplyZoom(); }

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        _zoom = e.Delta > 0 ? Math.Min(4, _zoom * 1.1) : Math.Max(0.25, _zoom / 1.1);
        ApplyZoom();
        e.Handled = true;
    }
}
