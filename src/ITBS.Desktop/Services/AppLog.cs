using System.IO;

namespace ITBS.Desktop.Services;

/// <summary>Journal local des erreurs (%LOCALAPPDATA%\ITBS\logs). Aucune donnée sensible n'y est écrite.</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    public static string Directory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ITBS", "logs");

    public static void Error(Exception ex, string context) => Write("ERREUR", $"{context} : {ex}");
    public static void Info(string message) => Write("INFO", message);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(Path.Combine(Directory, $"itbs-{DateTime.Now:yyyyMMdd}.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // Le journal ne doit jamais faire planter l'application (disque plein, droits…).
            System.Diagnostics.Debug.WriteLine($"[{level}] {message}");
        }
        catch (UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"[{level}] {message}");
        }
    }
}
