using System.Globalization;
using System.Resources;
using System.Windows;
using System.Windows.Markup;

namespace ITBS.Desktop.Localization;

/// <summary>
/// Localisation : textes partagés dans Strings.resx (français, langue neutre) et Strings.ar.resx (arabe).
/// Le sens d'écriture (droite à gauche) suit automatiquement la culture.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("ITBS.Desktop.Localization.Strings", typeof(Loc).Assembly);

    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");

    public static FlowDirection FlowDirection => Culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static void Apply(string cultureName)
    {
        Culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }

    public static string Get(string key) => Resources.GetString(key, Culture) ?? key;
}

/// <summary>Extension XAML : Text="{loc:T Menu_Dashboard}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Get(Key);
}
