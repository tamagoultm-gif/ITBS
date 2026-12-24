using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ITBS.Desktop.ViewModels;
using MaterialDesignThemes.Wpf;

namespace ITBS.Desktop.Controls;

public partial class PageState : UserControl
{
    public static readonly DependencyProperty EmptyTextProperty =
        DependencyProperty.Register(nameof(EmptyText), typeof(string), typeof(PageState), new PropertyMetadata("Aucun élément à afficher."));
    public static readonly DependencyProperty EmptyIconProperty =
        DependencyProperty.Register(nameof(EmptyIcon), typeof(PackIconKind), typeof(PageState), new PropertyMetadata(PackIconKind.InboxOutline));
    /// <summary>Lier à une propriété booléenne « vide » (par défaut : IsEmpty de la page).</summary>
    public static readonly DependencyProperty IsEmptyProperty =
        DependencyProperty.Register(nameof(IsEmpty), typeof(bool), typeof(PageState), new PropertyMetadata(false, (d, _) => ((PageState)d).Update()));
    private static readonly DependencyPropertyKey ShowEmptyKey =
        DependencyProperty.RegisterReadOnly(nameof(ShowEmpty), typeof(bool), typeof(PageState), new PropertyMetadata(false));
    public static readonly DependencyProperty ShowEmptyProperty = ShowEmptyKey.DependencyProperty;

    public PageState()
    {
        InitializeComponent();
        SetBinding(IsEmptyProperty, new Binding(nameof(PageViewModel.IsEmpty)));
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged o) o.PropertyChanged -= OnVmChanged;
            if (e.NewValue is INotifyPropertyChanged n) n.PropertyChanged += OnVmChanged;
            Update();
        };
    }

    public string EmptyText { get => (string)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }
    public PackIconKind EmptyIcon { get => (PackIconKind)GetValue(EmptyIconProperty); set => SetValue(EmptyIconProperty, value); }
    public bool IsEmpty { get => (bool)GetValue(IsEmptyProperty); set => SetValue(IsEmptyProperty, value); }
    public bool ShowEmpty => (bool)GetValue(ShowEmptyProperty);

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PageViewModel.IsLoading) or nameof(PageViewModel.LoadError)) Update();
    }

    private void Update()
    {
        var vm = DataContext as PageViewModel;
        var show = IsEmpty && vm is { IsLoading: false, LoadError: null };
        SetValue(ShowEmptyKey, show);
        IsHitTestVisible = vm is not null && (vm.IsLoading || vm.LoadError is not null);
    }
}
