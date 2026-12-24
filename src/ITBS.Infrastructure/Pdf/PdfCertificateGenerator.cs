using System.Globalization;
using ITBS.Application.Abstractions;
using PdfSharp.Drawing;
using PdfSharp.Drawing.Layout;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using QRCoder;

namespace ITBS.Infrastructure.Pdf;

/// <summary>Attestation d'inscription PDF avec QR code de vérification (BF-E12), générée avec PDFsharp.</summary>
public class PdfCertificateGenerator : ICertificateGenerator
{
    private static readonly XColor Navy = XColor.FromArgb(11, 31, 75);
    private static readonly XColor Accent = XColor.FromArgb(47, 111, 237);
    private static readonly XColor Muted = XColor.FromArgb(100, 116, 139);
    private static readonly XColor Line = XColor.FromArgb(226, 232, 240);
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    static PdfCertificateGenerator() => WindowsFontResolver.EnsureRegistered();

    public byte[] Generate(CertificateModel m)
    {
        var doc = new PdfDocument();
        doc.Info.Title = $"Attestation d'inscription – {m.RegistrationNumber}";
        doc.Info.Author = m.InstitutionName;
        doc.Info.Subject = "Attestation d'inscription";
        var page = doc.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        using (var g = XGraphics.FromPdfPage(page))
        {
            var w = page.Width.Point;
            var h = page.Height.Point;
            var fTitle = new XFont(WindowsFontResolver.Family, 22, XFontStyleEx.Bold);
            var fBrand = new XFont(WindowsFontResolver.Family, 26, XFontStyleEx.Bold);
            var fSub = new XFont(WindowsFontResolver.Family, 10, XFontStyleEx.Regular);
            var fBody = new XFont(WindowsFontResolver.Family, 11.5, XFontStyleEx.Regular);
            var fLabel = new XFont(WindowsFontResolver.Family, 9.5, XFontStyleEx.Regular);
            var fValue = new XFont(WindowsFontResolver.Family, 11.5, XFontStyleEx.Bold);
            var fSmall = new XFont(WindowsFontResolver.Family, 8, XFontStyleEx.Regular);

            // Bandeau d'en-tête
            g.DrawRectangle(new XSolidBrush(Navy), 0, 0, w, 110);
            g.DrawRectangle(new XSolidBrush(Accent), 0, 110, w, 4);
            g.DrawString("ITBS", fBrand, XBrushes.White, new XRect(50, 32, 200, 30), XStringFormats.TopLeft);
            g.DrawString(m.InstitutionName, fSub, new XSolidBrush(XColor.FromArgb(203, 213, 225)), new XRect(50, 66, 300, 16), XStringFormats.TopLeft);
            g.DrawString("Service de la scolarité", fSub, new XSolidBrush(XColor.FromArgb(203, 213, 225)), new XRect(50, 80, 300, 16), XStringFormats.TopLeft);
            g.DrawString($"Année universitaire {m.AcademicYear}", fSub, XBrushes.White, new XRect(w - 250, 46, 200, 16), XStringFormats.TopRight);
            g.DrawString($"N° {m.RegistrationNumber}", new XFont(WindowsFontResolver.Family, 12, XFontStyleEx.Bold), XBrushes.White,
                new XRect(w - 250, 64, 200, 18), XStringFormats.TopRight);

            // Titre
            g.DrawString("ATTESTATION D'INSCRIPTION", fTitle, new XSolidBrush(Navy), new XRect(0, 150, w, 30), XStringFormats.TopCenter);
            g.DrawLine(new XPen(Accent, 2), w / 2 - 40, 186, w / 2 + 40, 186);

            // Corps
            var tf = new XTextFormatter(g) { Alignment = XParagraphAlignment.Justify };
            var born = m.BirthDate is { } bd ? $", né(e) le {bd.ToString("dd MMMM yyyy", Fr)}" + (string.IsNullOrWhiteSpace(m.BirthPlace) ? "" : $" à {m.BirthPlace}") : "";
            tf.DrawString(
                $"Le service de la scolarité de l'{m.InstitutionName} atteste que l'étudiant(e) {m.StudentName}, titulaire de la carte d'identité nationale n° {m.Cin}{born}, " +
                $"est régulièrement inscrit(e) au titre de l'année universitaire {m.AcademicYear} dans la formation indiquée ci-dessous.",
                fBody, new XSolidBrush(XColor.FromArgb(30, 41, 59)), new XRect(60, 215, w - 120, 80), XStringFormats.TopLeft);

            // Carte d'informations
            var top = 310.0;
            g.DrawRoundedRectangle(new XPen(Line, 1), new XSolidBrush(XColor.FromArgb(248, 250, 252)), new XRect(60, top, w - 120, 190), new XSize(14, 14));
            var rows = new (string Label, string Value)[]
            {
                ("Nom et prénom", m.StudentName),
                ("Matricule", m.RegistrationNumber),
                ("Filière", m.ProgramName),
                ("Niveau", m.LevelName),
                ("Groupe", m.GroupName ?? "—"),
                ("Type d'inscription", m.ApplicationType),
            };
            for (var i = 0; i < rows.Length; i++)
            {
                var col = i % 2;
                var row = i / 2;
                var x = 84 + col * ((w - 168) / 2);
                var y = top + 22 + row * 56;
                g.DrawString(rows[i].Label.ToUpperInvariant(), fLabel, new XSolidBrush(Muted), new XRect(x, y, 220, 14), XStringFormats.TopLeft);
                var valueTf = new XTextFormatter(g);
                valueTf.DrawString(rows[i].Value, fValue, new XSolidBrush(Navy), new XRect(x, y + 15, (w - 190) / 2, 32), XStringFormats.TopLeft);
            }

            tf.Alignment = XParagraphAlignment.Left;
            tf.DrawString("La présente attestation est délivrée à l'intéressé(e) pour servir et valoir ce que de droit.",
                fBody, new XSolidBrush(XColor.FromArgb(30, 41, 59)), new XRect(60, 525, w - 120, 30), XStringFormats.TopLeft);

            // Signature
            g.DrawString($"Fait le {m.ValidatedAt.ToLocalTime().ToString("dd MMMM yyyy", Fr)}", fBody, XBrushes.Black, new XRect(60, 580, 250, 16), XStringFormats.TopLeft);
            g.DrawString("Le service de la scolarité", new XFont(WindowsFontResolver.Family, 11.5, XFontStyleEx.Bold), new XSolidBrush(Navy),
                new XRect(60, 600, 250, 16), XStringFormats.TopLeft);
            g.DrawString("Document généré électroniquement – sans signature manuscrite.", fSmall, new XSolidBrush(Muted), new XRect(60, 620, 300, 12), XStringFormats.TopLeft);

            // QR code de vérification
            // QR code dessiné en vectoriel (net à l'impression, aucune image intermédiaire).
            var qrData = new QRCodeGenerator().CreateQrCode(m.VerificationUrl, QRCodeGenerator.ECCLevel.Q);
            var matrix = qrData.ModuleMatrix;
            var modules = matrix.Count;
            const double qrSize = 120;
            var cell = qrSize / modules;
            double qx = w - 190, qy = 565;
            g.DrawRectangle(XBrushes.White, qx, qy, qrSize, qrSize);
            var navyBrush = new XSolidBrush(Navy);
            for (var row = 0; row < modules; row++)
            for (var col = 0; col < modules; col++)
                if (matrix[row][col])
                    g.DrawRectangle(navyBrush, qx + col * cell, qy + row * cell, cell + 0.05, cell + 0.05);
            g.DrawString("Vérifier l'authenticité", fLabel, new XSolidBrush(Muted), new XRect(w - 200, 690, 140, 14), XStringFormats.TopCenter);
            g.DrawString(m.VerificationCode, new XFont(WindowsFontResolver.Family, 8.5, XFontStyleEx.Bold), new XSolidBrush(Navy),
                new XRect(w - 220, 704, 180, 14), XStringFormats.TopCenter);

            // Pied de page
            g.DrawLine(new XPen(Line, 1), 50, h - 70, w - 50, h - 70);
            var foot = new XTextFormatter(g);
            foot.DrawString(
                $"Vérification en ligne : {m.VerificationUrl}\n" +
                "Données personnelles traitées conformément à la loi organique n° 2004-63 du 27 juillet 2004 portant sur la protection des données à caractère personnel.",
                fSmall, new XSolidBrush(Muted), new XRect(50, h - 62, w - 100, 40), XStringFormats.TopLeft);
        }
        using var ms = new MemoryStream();
        doc.Save(ms, false);
        return ms.ToArray();
    }
}

/// <summary>Résolution des polices Windows pour PDFsharp (build « Core »).</summary>
public class WindowsFontResolver : IFontResolver
{
    public const string Family = "ITBS Sans";
    private static readonly object Gate = new();
    private static bool _registered;

    private static readonly string FontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

    private static readonly (string Regular, string Bold)[] Candidates =
    {
        ("segoeui.ttf", "segoeuib.ttf"),
        ("arial.ttf", "arialbd.ttf"),
        ("calibri.ttf", "calibrib.ttf"),
        ("DejaVuSans.ttf", "DejaVuSans-Bold.ttf")
    };

    public static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (_registered) return;
            if (GlobalFontSettings.FontResolver is null) GlobalFontSettings.FontResolver = new WindowsFontResolver();
            _registered = true;
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
        => new(isBold ? "itbs-bold" : "itbs-regular");

    public byte[]? GetFont(string faceName)
    {
        var bold = faceName == "itbs-bold";
        var dirs = new[] { FontsDir, "/usr/share/fonts/truetype/dejavu" };
        foreach (var dir in dirs.Where(d => !string.IsNullOrEmpty(d)))
        foreach (var (regular, boldFile) in Candidates)
        {
            var path = Path.Combine(dir, bold ? boldFile : regular);
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }
        throw new InvalidOperationException("Aucune police TrueType n'a été trouvée pour générer le PDF.");
    }
}
