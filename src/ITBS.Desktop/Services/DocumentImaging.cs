using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ITBS.Contracts;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace ITBS.Desktop.Services;

/// <summary>Résultat du contrôle qualité d'une image de pièce justificative.</summary>
public record QualityReport(int Width, int Height, double Sharpness, double Brightness,
    bool ResolutionOk, bool SharpnessOk, bool BrightnessOk)
{
    public bool IsAcceptable => ResolutionOk && SharpnessOk && BrightnessOk;
    public IEnumerable<string> Problems
    {
        get
        {
            if (!ResolutionOk) yield return $"Résolution insuffisante ({Width} × {Height} px).";
            if (!SharpnessOk) yield return $"Image floue (netteté {Sharpness:0}).";
            if (!BrightnessOk) yield return $"Image trop sombre (luminosité {Brightness:0}/255).";
        }
    }
}

/// <summary>Traitements d'image (OpenCV) et conversion en PDF (PDFsharp) pour les pièces scannées ou photographiées.</summary>
public static class DocumentImaging
{
    public static Mat Decode(byte[] bytes)
    {
        var mat = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (mat.Empty()) throw new InvalidOperationException("Le fichier n'est pas une image lisible (formats acceptés : JPEG, PNG).");
        return mat;
    }

    public static QualityReport Analyze(Mat image, ImageQualitySettingsDto settings)
    {
        using var gray = new Mat();
        Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        using var laplacian = new Mat();
        Cv2.Laplacian(gray, laplacian, MatType.CV_64F);
        Cv2.MeanStdDev(laplacian, out _, out var std);
        var sharpness = std.Val0 * std.Val0;
        var brightness = Cv2.Mean(gray).Val0;
        var longSide = Math.Max(image.Width, image.Height);
        var shortSide = Math.Min(image.Width, image.Height);
        var resolutionOk = longSide >= Math.Max(settings.MinImageWidth, settings.MinImageHeight) && shortSide >= Math.Min(settings.MinImageWidth, settings.MinImageHeight);
        return new QualityReport(image.Width, image.Height, sharpness, brightness,
            resolutionOk, sharpness >= settings.BlurThreshold, brightness >= settings.DarknessThreshold);
    }

    public static Mat Rotate(Mat image, bool clockwise)
    {
        var result = new Mat();
        Cv2.Rotate(image, result, clockwise ? RotateFlags.Rotate90Clockwise : RotateFlags.Rotate90Counterclockwise);
        return result;
    }

    public static Mat Crop(Mat image, Rect rect)
    {
        var bounded = rect.Intersect(new Rect(0, 0, image.Width, image.Height));
        if (bounded.Width < 20 || bounded.Height < 20) throw new InvalidOperationException("La zone de recadrage est trop petite.");
        return new Mat(image, bounded).Clone();
    }

    /// <summary>Contraste (1 = inchangé) et luminosité (-100…100).</summary>
    public static Mat Adjust(Mat image, double contrast, double brightness)
    {
        var result = new Mat();
        image.ConvertTo(result, -1, contrast, brightness);
        return result;
    }

    /// <summary>Amélioration automatique : égalisation adaptative de la luminance (CLAHE).</summary>
    public static Mat AutoEnhance(Mat image)
    {
        using var lab = new Mat();
        Cv2.CvtColor(image, lab, ColorConversionCodes.BGR2Lab);
        var channels = Cv2.Split(lab);
        try
        {
            using var clahe = Cv2.CreateCLAHE(2.0, new OpenCvSharp.Size(8, 8));
            clahe.Apply(channels[0], channels[0]);
            using var merged = new Mat();
            Cv2.Merge(channels, merged);
            var result = new Mat();
            Cv2.CvtColor(merged, result, ColorConversionCodes.Lab2BGR);
            return result;
        }
        finally
        {
            foreach (var c in channels) c.Dispose();
        }
    }

    public static BitmapSource ToBitmap(Mat image)
    {
        var bmp = image.ToBitmapSource();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Réduit les très grandes images (photos 12 Mpx) pour respecter la taille maximale d'envoi.</summary>
    public static Mat LimitSize(Mat image, int maxLongSide = 2480)
    {
        var longSide = Math.Max(image.Width, image.Height);
        if (longSide <= maxLongSide) return image.Clone();
        var scale = maxLongSide / (double)longSide;
        var result = new Mat();
        Cv2.Resize(image, result, new OpenCvSharp.Size(), scale, scale, InterpolationFlags.Area);
        return result;
    }

    public static byte[] EncodeJpeg(Mat image, int quality = 88)
        => image.ImEncode(".jpg", new ImageEncodingParam(ImwriteFlags.JpegQuality, quality));

    /// <summary>Met l'image sur une page A4 (marges de 1 cm) et produit un PDF.</summary>
    public static byte[] ToPdf(Mat image, string title)
    {
        var jpeg = EncodeJpeg(image);
        using var document = new PdfDocument();
        document.Info.Title = title;
        document.Info.Creator = "ITBS – Gestion des Inscriptions";
        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        if (image.Width > image.Height) page.Orientation = PdfSharp.PageOrientation.Landscape;
        using (var gfx = XGraphics.FromPdfPage(page))
        using (var stream = new MemoryStream(jpeg, 0, jpeg.Length, writable: false, publiclyVisible: true))
        using (var ximage = XImage.FromStream(stream))
        {
            const double margin = 28.35; // 1 cm
            var maxW = page.Width.Point - 2 * margin;
            var maxH = page.Height.Point - 2 * margin;
            var scale = Math.Min(maxW / image.Width, maxH / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            gfx.DrawImage(ximage, (page.Width.Point - w) / 2, (page.Height.Point - h) / 2, w, h);
        }
        using var output = new MemoryStream();
        document.Save(output, false);
        return output.ToArray();
    }
}

/// <summary>Aperçu des PDF via le moteur intégré à Windows (Windows.Data.Pdf).</summary>
public static class PdfPreview
{
    public static async Task<List<BitmapSource>> RenderAsync(byte[] pdf, uint width = 1300, int maxPages = 20)
    {
        using var source = new MemoryStream(pdf);
        var random = source.AsRandomAccessStream();
        var document = await global::Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(random);
        var pages = new List<BitmapSource>();
        for (uint i = 0; i < Math.Min(document.PageCount, (uint)maxPages); i++)
        {
            using var page = document.GetPage(i);
            using var output = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, new global::Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = width });
            using var stream = output.AsStreamForRead();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            pages.Add(bmp);
        }
        return pages;
    }

    public static BitmapSource LoadImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public static async Task<List<BitmapSource>> RenderAnyAsync(byte[] content, string contentType)
    {
        if (contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase) || (content.Length > 4 && content[0] == '%' && content[1] == 'P'))
            return await RenderAsync(content);
        return new List<BitmapSource> { LoadImage(content) };
    }
}

/// <summary>Acquisition depuis un scanner via WIA (Windows Image Acquisition).</summary>
public static class ScannerService
{
    private const string FormatJpeg = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
    private const int WiaDeviceTypeScanner = 1;

    /// <summary>Ouvre la boîte de dialogue d'acquisition Windows. Renvoie null si l'utilisateur annule.</summary>
    public static byte[]? Acquire()
    {
        var type = Type.GetTypeFromProgID("WIA.CommonDialog")
                   ?? throw new InvalidOperationException("Le service d'acquisition d'images de Windows (WIA) n'est pas disponible sur ce poste.");
        dynamic? dialog = null;
        try
        {
            dialog = Activator.CreateInstance(type);
            // ShowAcquireImage(DeviceType, Intent, Bias, FormatID, AlwaysSelectDevice, UseCommonUI, CancelError)
            dynamic? image = dialog!.ShowAcquireImage(WiaDeviceTypeScanner, 1, 131072, FormatJpeg, false, true, false);
            if (image is null) return null;
            return (byte[])image.FileData.get_BinaryData();
        }
        catch (COMException ex) when ((uint)ex.HResult == 0x80210015)
        {
            throw new InvalidOperationException("Aucun scanner n'est connecté ou reconnu par Windows.", ex);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException("Le scanner a renvoyé une erreur : " + ex.Message, ex);
        }
        finally
        {
            if (dialog is not null) Marshal.FinalReleaseComObject(dialog);
        }
    }
}

/// <summary>Flux vidéo de la webcam (OpenCV).</summary>
public sealed class WebcamService : IDisposable
{
    private VideoCapture? _capture;
    private CancellationTokenSource? _cts;
    private readonly object _gate = new();
    private Mat? _lastFrame;

    public event Action<BitmapSource>? FrameReady;
    public bool IsRunning => _cts is { IsCancellationRequested: false };

    public void Start(int cameraIndex = 0)
    {
        Stop();
        var capture = new VideoCapture(cameraIndex, VideoCaptureAPIs.DSHOW);
        if (!capture.IsOpened())
        {
            capture.Dispose();
            throw new InvalidOperationException("Aucune caméra disponible. Vérifiez qu'une webcam est branchée et qu'elle n'est pas utilisée par une autre application (paramètres Windows › Confidentialité › Caméra).");
        }
        capture.Set(VideoCaptureProperties.FrameWidth, 1920);
        capture.Set(VideoCaptureProperties.FrameHeight, 1080);
        _capture = capture;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Task.Run(() =>
        {
            using var frame = new Mat();
            while (!token.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty())
                {
                    Thread.Sleep(30);
                    continue;
                }
                lock (_gate)
                {
                    _lastFrame?.Dispose();
                    _lastFrame = frame.Clone();
                }
                var bmp = frame.ToBitmapSource();
                bmp.Freeze();
                FrameReady?.Invoke(bmp);
                Thread.Sleep(33);
            }
        }, token);
    }

    /// <summary>Copie de la dernière image reçue.</summary>
    public Mat? Snapshot()
    {
        lock (_gate) return _lastFrame?.Clone();
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        Thread.Sleep(60);
        _capture?.Release();
        _capture?.Dispose();
        _capture = null;
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            _lastFrame?.Dispose();
            _lastFrame = null;
        }
    }
}
