using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ITBS.Contracts;

namespace ITBS.Desktop.Converters;

internal static class Param
{
    public static bool IsInverse(object? parameter) => string.Equals(parameter as string, "inverse", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Booléen → Visibility (« inverse » en paramètre pour l'inverse).</summary>
public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var b = value is true;
        if (Param.IsInverse(parameter)) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is Visibility.Visible;
}

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Visible si la valeur est renseignée (chaîne non vide, objet non nul, collection non vide).</summary>
public class HasValueToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            int i => i != 0,
            ICollection c => c.Count > 0,
            IEnumerable e => e.Cast<object>().Any(),
            _ => true
        };
        if (Param.IsInverse(parameter)) has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Horodatage UTC (champs *Utc) → heure locale formatée.</summary>
public class UtcToLocalConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DateTime d) return "—";
        var local = d.Kind == DateTimeKind.Local ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime();
        return local.ToString(parameter as string ?? "dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR"));
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Date de planification (heure locale de l'établissement, sans conversion).</summary>
public class DateFormatConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is DateTime d ? d.ToString(parameter as string ?? "dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")) : "—";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Libellé français d'une énumération (via Labels.ToLabel).</summary>
public class EnumLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        null => "—",
        UserRole v => v.ToLabel(),
        ApplicationType v => v.ToLabel(),
        ApplicationStatus v => v.ToLabel(),
        DocumentStatus v => v.ToLabel(),
        DecisionAction v => v.ToLabel(),
        Gender v => v.ToLabel(),
        ClassroomType v => v.ToLabel(),
        TrainingRequestStatus v => v.ToLabel(),
        TrainingSessionStatus v => v.ToLabel(),
        SlotOrigin v => v.ToLabel(),
        SlotStatus v => v.ToLabel(),
        ConflictKind v => v.ToLabel(),
        _ => value.ToString() ?? ""
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public enum Tone { Neutral, Info, Success, Warning, Danger, Accent }

/// <summary>Couleur sémantique d'un statut. Paramètre : « bg » (fond clair) ou « fg » (texte).</summary>
public class StatusBrushConverter : IValueConverter
{
    public static Tone ToneOf(object? value) => value switch
    {
        ApplicationStatus.Brouillon => Tone.Neutral,
        ApplicationStatus.Soumis => Tone.Info,
        ApplicationStatus.EnVerification => Tone.Accent,
        ApplicationStatus.ComplementDemande => Tone.Warning,
        ApplicationStatus.Valide => Tone.Success,
        ApplicationStatus.Rejete => Tone.Danger,
        DocumentStatus.Manquante => Tone.Neutral,
        DocumentStatus.Envoye => Tone.Info,
        DocumentStatus.Accepte => Tone.Success,
        DocumentStatus.Refuse => Tone.Danger,
        TrainingRequestStatus.EnAttente => Tone.Warning,
        TrainingRequestStatus.CreneauPropose => Tone.Accent,
        TrainingRequestStatus.Planifiee => Tone.Success,
        TrainingRequestStatus.Refusee => Tone.Danger,
        TrainingRequestStatus.Annulee => Tone.Neutral,
        TrainingRequestStatus.Realisee => Tone.Info,
        TrainingSessionStatus.Planifiee => Tone.Success,
        TrainingSessionStatus.Annulee => Tone.Danger,
        TrainingSessionStatus.Realisee => Tone.Info,
        NotificationKind.Info => Tone.Info,
        NotificationKind.Success => Tone.Success,
        NotificationKind.Warning => Tone.Warning,
        NotificationKind.Error => Tone.Danger,
        SlotStatus.Propose => Tone.Accent,
        SlotStatus.Accepte => Tone.Success,
        SlotStatus.Decline => Tone.Danger,
        SlotStatus.Remplace => Tone.Neutral,
        ConflictKind => Tone.Danger,
        DecisionAction.Validation => Tone.Success,
        DecisionAction.Rejet => Tone.Danger,
        DecisionAction.DemandeComplement => Tone.Warning,
        true => Tone.Success,
        false => Tone.Neutral,
        Tone t => t,
        _ => Tone.Neutral
    };

    private static readonly Dictionary<Tone, (Color Fg, Color Bg)> Palette = new()
    {
        [Tone.Neutral] = (Color.FromRgb(0x47, 0x55, 0x69), Color.FromRgb(0xF1, 0xF5, 0xF9)),
        [Tone.Info] = (Color.FromRgb(0x1D, 0x4E, 0xD8), Color.FromRgb(0xDB, 0xEA, 0xFE)),
        [Tone.Success] = (Color.FromRgb(0x15, 0x80, 0x3D), Color.FromRgb(0xDC, 0xFC, 0xE7)),
        [Tone.Warning] = (Color.FromRgb(0xB4, 0x53, 0x09), Color.FromRgb(0xFE, 0xF3, 0xC7)),
        [Tone.Danger] = (Color.FromRgb(0xB9, 0x1C, 0x1C), Color.FromRgb(0xFE, 0xE2, 0xE2)),
        [Tone.Accent] = (Color.FromRgb(0x6D, 0x28, 0xD9), Color.FromRgb(0xED, 0xE9, 0xFE))
    };

    private static readonly Dictionary<(Tone, bool), SolidColorBrush> Cache = new();

    public static SolidColorBrush BrushOf(Tone tone, bool background)
    {
        if (!Cache.TryGetValue((tone, background), out var brush))
        {
            var (fg, bg) = Palette[tone];
            brush = new SolidColorBrush(background ? bg : fg);
            brush.Freeze();
            Cache[(tone, background)] = brush;
        }
        return brush;
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => BrushOf(ToneOf(value), string.Equals(parameter as string, "bg", StringComparison.OrdinalIgnoreCase));

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Taille de fichier lisible.</summary>
public class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long and not int) return "";
        var bytes = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return bytes switch
        {
            < 1024 => $"{bytes:0} o",
            < 1024 * 1024 => $"{bytes / 1024:0} Ko",
            _ => $"{bytes / 1024 / 1024:0.0} Mo"
        };
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Comparaison avec le paramètre (boutons radio liés à une valeur).</summary>
public class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => Equals(value?.ToString(), parameter?.ToString());
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not true) return Binding.DoNothing;
        if (targetType.IsEnum) return Enum.Parse(targetType, parameter!.ToString()!);
        if (targetType == typeof(int)) return int.Parse(parameter!.ToString()!, CultureInfo.InvariantCulture);
        return parameter;
    }
}

/// <summary>Hauteur d'une barre de graphique : valeur / maximum × hauteur disponible.</summary>
/// <summary>Visible si la valeur (ToString) est égale au paramètre ; plusieurs valeurs possibles séparées par « | ».</summary>
public class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value?.ToString();
        var match = (parameter?.ToString() ?? "").Split('|').Any(p => p == text);
        return match ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Compare un numéro d'étape à l'étape courante : paramètre « done » (avant) ou « current » (égale).</summary>
public class StepCompareConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not int number || values[1] is not int current) return false;
        return parameter as string == "current" ? number == current : number < current;
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible lorsqu'une recherche a été faite (valeur 1 = true) et n'a rien renvoyé (valeur 2 = 0).</summary>
public class NoResultsVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        => values.Length >= 2 && values[0] is true && values[1] is 0 ? Visibility.Visible : Visibility.Collapsed;
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public class BarLengthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 3) return 0d;
        var value = ToDouble(values[0]);
        var max = ToDouble(values[1]);
        var available = ToDouble(values[2]);
        if (max <= 0 || available <= 0) return 0d;
        return Math.Max(value > 0 ? 3 : 0, value / max * available);
    }

    private static double ToDouble(object o) => o switch
    {
        int i => i,
        double d when !double.IsNaN(d) => d,
        long l => l,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => 0
    };

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Icône Material associée à un type de notification.</summary>
public class NotificationIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        NotificationKind.Success => MaterialDesignThemes.Wpf.PackIconKind.CheckCircleOutline,
        NotificationKind.Warning => MaterialDesignThemes.Wpf.PackIconKind.AlertOutline,
        NotificationKind.Error => MaterialDesignThemes.Wpf.PackIconKind.CloseCircleOutline,
        _ => MaterialDesignThemes.Wpf.PackIconKind.InformationOutline
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
