using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ITBS.Contracts;
using ITBS.Desktop.Services;
using OpenCvSharp;

namespace ITBS.Desktop.ViewModels.Student;

public record CapturedDocument(byte[] Content, string FileName, string ContentType);

/// <summary>
/// Capture d'une pièce : import de fichier, webcam ou scanner, puis aperçu, rotation, recadrage,
/// contraste, contrôle qualité (résolution, flou, luminosité) et conversion en PDF.
/// </summary>
public partial class DocumentCaptureViewModel : ObservableObject, IDisposable
{
    private readonly RequiredDocumentDto _document;
    private readonly ImageQualitySettingsDto _quality;
    private readonly WebcamService _webcam = new();
    private Mat? _base;      // image après rotation / recadrage
    private Mat? _working;   // image après réglages
    private byte[]? _importedPdf;
    private string? _importedName;

    public DocumentCaptureViewModel(RequiredDocumentDto document, ImageQualitySettingsDto quality)
    {
        _document = document;
        _quality = quality;
        Accepted = document.AcceptedFormats.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.ToLowerInvariant() == "jpeg" ? "jpg" : f.ToLowerInvariant()).ToList();
        _outputPdf = AcceptsPdf;
        _webcam.FrameReady += frame => Application.Current?.Dispatcher.BeginInvoke(() => LiveFrame = frame);
    }

    public string DocumentName => _document.Name;
    public string? DocumentDescription => _document.Description;
    public List<string> Accepted { get; }
    public string AcceptedDisplay => string.Join(", ", Accepted).ToUpperInvariant();
    public bool AcceptsPdf => Accepted.Contains("pdf");
    public bool AcceptsJpeg => Accepted.Contains("jpg");
    public bool CanChooseFormat => AcceptsPdf && AcceptsJpeg && HasImage;
    public int MaxSizeMb => Math.Min(_document.MaxSizeMb > 0 ? _document.MaxSizeMb : _quality.MaxUploadSizeMb, _quality.MaxUploadSizeMb);

    /// <summary>Événement déclenché quand l'utilisateur valide (true) ou annule (false).</summary>
    public event Action<bool>? Closed;
    public CapturedDocument? Result { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContent), nameof(CanChooseFormat), nameof(IsEmptyState))]
    private BitmapSource? _preview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContent), nameof(IsEmptyState))]
    private List<BitmapSource>? _pdfPages;

    [ObservableProperty] private BitmapSource? _liveFrame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmptyState))]
    private bool _isCameraLive;

    [ObservableProperty] private bool _isCropMode;
    [ObservableProperty] private double _contrast = 1.0;
    [ObservableProperty] private double _brightness;
    [ObservableProperty] private bool _outputPdf;
    [ObservableProperty] private QualityReport? _report;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _isBusy;

    public bool HasImage => _working is not null;
    public bool HasContent => Preview is not null || PdfPages is not null;
    public bool IsEmptyState => !HasContent && !IsCameraLive;

    // ---------------------------------------------------------------- Sources

    [RelayCommand]
    private async Task ImportFile()
    {
        StopCamera();
        var filter = "Pièces acceptées|" + string.Join(";", Accepted.Select(e => e == "jpg" ? "*.jpg;*.jpeg" : "*." + e));
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choisir le fichier de la pièce", Filter = filter, CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        await Guard(async () =>
        {
            var info = new FileInfo(dialog.FileName);
            if (info.Length > MaxSizeMb * 1024L * 1024L && !info.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                && !info.Extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) && !info.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Le fichier dépasse la taille maximale autorisée ({MaxSizeMb} Mo).");
            var bytes = await File.ReadAllBytesAsync(dialog.FileName);
            if (info.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                ClearImage();
                _importedPdf = bytes;
                _importedName = info.Name;
                PdfPages = await PdfPreview.RenderAsync(bytes, 900, 5);
                Report = null;
            }
            else
            {
                LoadImage(DocumentImaging.Decode(bytes));
            }
        });
    }

    [RelayCommand]
    private Task Scan() => Guard(async () =>
    {
        StopCamera();
        var bytes = await Task.Run(ScannerService.Acquire);
        if (bytes is null) return; // annulé par l'utilisateur
        LoadImage(DocumentImaging.Decode(bytes));
    });

    [RelayCommand]
    private Task StartCamera() => Guard(() =>
    {
        ClearImage();
        _importedPdf = null;
        PdfPages = null;
        _webcam.Start();
        IsCameraLive = true;
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task Capture() => Guard(() =>
    {
        var snapshot = _webcam.Snapshot() ?? throw new InvalidOperationException("Aucune image n'a encore été reçue de la caméra.");
        StopCamera();
        LoadImage(snapshot);
        return Task.CompletedTask;
    });

    [RelayCommand]
    private void StopCamera()
    {
        if (!IsCameraLive) return;
        _webcam.Stop();
        IsCameraLive = false;
        LiveFrame = null;
    }

    // ---------------------------------------------------------------- Retouches

    [RelayCommand]
    private void RotateLeft() => Transform(m => DocumentImaging.Rotate(m, clockwise: false));

    [RelayCommand]
    private void RotateRight() => Transform(m => DocumentImaging.Rotate(m, clockwise: true));

    [RelayCommand]
    private void AutoEnhance() => Transform(DocumentImaging.AutoEnhance);

    [RelayCommand]
    private void ToggleCrop() => IsCropMode = HasImage && !IsCropMode;

    /// <summary>Recadrage : rectangle exprimé en fractions (0–1) de l'image affichée.</summary>
    public void ApplyCrop(System.Windows.Rect fraction)
    {
        if (_base is null) return;
        try
        {
            var rect = new OpenCvSharp.Rect(
                (int)(fraction.X * _base.Width), (int)(fraction.Y * _base.Height),
                (int)(fraction.Width * _base.Width), (int)(fraction.Height * _base.Height));
            Transform(m => DocumentImaging.Crop(m, rect));
            IsCropMode = false;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private void ResetAdjustments()
    {
        Contrast = 1.0;
        Brightness = 0;
    }

    partial void OnContrastChanged(double value) => Refresh();
    partial void OnBrightnessChanged(double value) => Refresh();

    private void Transform(Func<Mat, Mat> operation)
    {
        if (_base is null) return;
        try
        {
            var next = operation(_base);
            _base.Dispose();
            _base = next;
            Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Retouche d'image");
            Error = "La retouche a échoué : " + ex.Message;
        }
    }

    private void LoadImage(Mat image)
    {
        _importedPdf = null;
        PdfPages = null;
        ClearImage();
        _base = DocumentImaging.LimitSize(image);
        image.Dispose();
        Contrast = 1.0;
        Brightness = 0;
        Refresh();
    }

    private void Refresh()
    {
        if (_base is null) return;
        _working?.Dispose();
        _working = Math.Abs(Contrast - 1) < 0.01 && Math.Abs(Brightness) < 0.5 ? _base.Clone() : DocumentImaging.Adjust(_base, Contrast, Brightness);
        Preview = DocumentImaging.ToBitmap(_working);
        Report = DocumentImaging.Analyze(_working, _quality);
        Error = null;
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(CanChooseFormat));
    }

    private void ClearImage()
    {
        _base?.Dispose();
        _working?.Dispose();
        _base = _working = null;
        Preview = null;
        Report = null;
        IsCropMode = false;
        OnPropertyChanged(nameof(HasImage));
    }

    // ---------------------------------------------------------------- Validation

    [RelayCommand]
    private async Task Confirm()
    {
        Error = null;
        if (_importedPdf is not null)
        {
            if (!AcceptsPdf) { Error = $"Le format PDF n'est pas accepté pour cette pièce ({AcceptedDisplay})."; return; }
            if (_importedPdf.Length > MaxSizeMb * 1024L * 1024L) { Error = $"Le fichier dépasse {MaxSizeMb} Mo."; return; }
            Result = new CapturedDocument(_importedPdf, _importedName ?? "piece.pdf", "application/pdf");
            Close(true);
            return;
        }
        if (_working is null || Report is null) { Error = "Importez, scannez ou photographiez d'abord la pièce."; return; }
        if (!Report.ResolutionOk)
        {
            Error = $"Résolution insuffisante ({Report.Width} × {Report.Height} px) : minimum {_quality.MinImageWidth} × {_quality.MinImageHeight} px. Rapprochez-vous ou scannez à 300 ppp.";
            return;
        }
        if (!Report.IsAcceptable)
        {
            var proceed = MessageBox.Show(
                "La pièce semble de mauvaise qualité :\n" + string.Join("\n", Report.Problems) +
                "\n\nUne pièce illisible risque d'être refusée par la scolarité. Envoyer quand même ?",
                "Qualité de l'image", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (proceed != MessageBoxResult.Yes) return;
        }

        IsBusy = true;
        try
        {
            var code = string.IsNullOrWhiteSpace(_document.Code) ? "piece" : _document.Code.ToLowerInvariant();
            var working = _working;
            var asPdf = OutputPdf && AcceptsPdf || !AcceptsJpeg;
            var bytes = await Task.Run(() => asPdf ? DocumentImaging.ToPdf(working, _document.Name) : DocumentImaging.EncodeJpeg(working));
            if (bytes.Length > MaxSizeMb * 1024L * 1024L)
            {
                Error = $"Le fichier produit dépasse {MaxSizeMb} Mo. Recadrez l'image pour réduire sa taille.";
                return;
            }
            Result = asPdf
                ? new CapturedDocument(bytes, code + ".pdf", "application/pdf")
                : new CapturedDocument(bytes, code + ".jpg", "image/jpeg");
            Close(true);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Conversion de la pièce");
            Error = "La conversion a échoué : " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    private void Close(bool ok)
    {
        StopCamera();
        Closed?.Invoke(ok);
    }

    private async Task Guard(Func<Task> action)
    {
        Error = null;
        IsBusy = true;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Capture de pièce");
            Error = ex.Message;
            IsCameraLive = _webcam.IsRunning;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Dispose()
    {
        _webcam.Dispose();
        ClearImage();
    }
}
