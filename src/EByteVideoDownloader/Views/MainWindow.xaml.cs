using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EByteVideoDownloader.ViewModels;

namespace EByteVideoDownloader.Views;

/// <summary>Только то, что относится к самому окну: фокус, меню, всплывающая справка, закрытие.</summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _model;

    public MainWindow(MainViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        model.FocusRequested += FocusField;
        model.CloseRequested += Close;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _model.Start();
        UrlTextBox.Focus();
        if (_model.Queue.Count > 0)
            QueueList.ScrollIntoView(_model.Queue[^1]);
    }

    private void FocusField(SubmissionField field)
    {
        Control target = field switch
        {
            SubmissionField.Folder => PathTextBox,
            SubmissionField.PlaylistItems => PlaylistItemsTextBox,
            _ => UrlTextBox
        };
        target.Focus();
    }

    private void HelpClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string key } button)
            return;
        HelpText.Text = Loc.T("Help_" + key);
        HelpPopup.PlacementTarget = button;
        HelpPopup.IsOpen = true;
    }

    private void MoreClick(object sender, RoutedEventArgs e)
    {
        MoreMenu.DataContext = _model;
        MoreMenu.PlacementTarget = MoreButton;
        MoreMenu.Placement = PlacementMode.Top;
        MoreMenu.IsOpen = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_model.TryClose();
        base.OnClosing(e);
    }
}
