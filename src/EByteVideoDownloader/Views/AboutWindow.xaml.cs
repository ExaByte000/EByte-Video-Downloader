using System.Windows;
using EByteVideoDownloader.ViewModels;

namespace EByteVideoDownloader.Views;

public partial class AboutWindow : Window
{
    public AboutWindow(AboutViewModel model)
    {
        InitializeComponent();
        DataContext = model;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
