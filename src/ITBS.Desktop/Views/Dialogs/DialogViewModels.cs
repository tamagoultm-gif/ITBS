using CommunityToolkit.Mvvm.ComponentModel;

namespace ITBS.Desktop.Views.Dialogs;

public class ConfirmDialogViewModel
{
    public ConfirmDialogViewModel(string title, string message, string confirmText, bool danger)
    {
        Title = title; Message = message; ConfirmText = confirmText; IsDanger = danger;
    }
    public string Title { get; }
    public string Message { get; }
    public string ConfirmText { get; }
    public bool IsDanger { get; }
}

public partial class PromptDialogViewModel : ObservableObject
{
    public PromptDialogViewModel(string title, string message, string label, int minLength, string confirmText, bool danger, string? initial, bool required)
    {
        Title = title; Message = message; Label = label; MinLength = minLength; ConfirmText = confirmText; IsDanger = danger;
        Required = required;
        _text = initial ?? "";
    }
    public string Title { get; }
    public string Message { get; }
    public string Label { get; }
    public int MinLength { get; }
    public string ConfirmText { get; }
    public bool IsDanger { get; }
    public bool Required { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid), nameof(Hint))]
    private string _text;

    public bool IsValid => !Required && Text.Trim().Length == 0 || Text.Trim().Length >= Math.Max(MinLength, Required ? 1 : 0);
    public string Hint => MinLength > 0 ? $"{Text.Trim().Length} / {MinLength} caractères minimum" : "";
}

public class MessageDialogViewModel
{
    public MessageDialogViewModel(string title, string message, bool isError)
    {
        Title = title; Message = message; IsError = isError;
    }
    public string Title { get; }
    public string Message { get; }
    public bool IsError { get; }
}
