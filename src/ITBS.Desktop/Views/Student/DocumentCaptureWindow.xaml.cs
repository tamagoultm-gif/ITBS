using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ITBS.Desktop.ViewModels.Student;

namespace ITBS.Desktop.Views.Student;

public partial class DocumentCaptureWindow : Window
{
    private Point? _start;
    private readonly DocumentCaptureViewModel _vm;

    public DocumentCaptureWindow(DocumentCaptureViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Closed += ok =>
        {
            DialogResult = ok;
        };
        Closed += (_, _) => vm.Dispose();
    }

    /// <summary>Zone réellement occupée par l'image (Stretch=Uniform) dans le conteneur.</summary>
    private Rect ImageBounds()
    {
        if (PreviewImage.Source is null) return Rect.Empty;
        var host = new Size(ImageHost.ActualWidth, ImageHost.ActualHeight);
        var src = new Size(PreviewImage.Source.Width, PreviewImage.Source.Height);
        var scale = Math.Min(host.Width / src.Width, host.Height / src.Height);
        var w = src.Width * scale;
        var h = src.Height * scale;
        return new Rect((host.Width - w) / 2, (host.Height - h) / 2, w, h);
    }

    private void Crop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(CropCanvas);
        CropCanvas.CaptureMouse();
        CropRect.Visibility = Visibility.Visible;
        Canvas.SetLeft(CropRect, _start.Value.X);
        Canvas.SetTop(CropRect, _start.Value.Y);
        CropRect.Width = CropRect.Height = 0;
    }

    private void Crop_MouseMove(object sender, MouseEventArgs e)
    {
        if (_start is not { } s || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(CropCanvas);
        Canvas.SetLeft(CropRect, Math.Min(s.X, p.X));
        Canvas.SetTop(CropRect, Math.Min(s.Y, p.Y));
        CropRect.Width = Math.Abs(p.X - s.X);
        CropRect.Height = Math.Abs(p.Y - s.Y);
    }

    private void Crop_MouseUp(object sender, MouseButtonEventArgs e)
    {
        CropCanvas.ReleaseMouseCapture();
        if (_start is null) return;
        _start = null;
        var bounds = ImageBounds();
        var selection = new Rect(Canvas.GetLeft(CropRect), Canvas.GetTop(CropRect), CropRect.Width, CropRect.Height);
        CropRect.Visibility = Visibility.Collapsed;
        selection.Intersect(bounds);
        if (selection.IsEmpty || bounds.IsEmpty || selection.Width < 10 || selection.Height < 10) return;
        _vm.ApplyCrop(new Rect(
            (selection.X - bounds.X) / bounds.Width, (selection.Y - bounds.Y) / bounds.Height,
            selection.Width / bounds.Width, selection.Height / bounds.Height));
    }
}
