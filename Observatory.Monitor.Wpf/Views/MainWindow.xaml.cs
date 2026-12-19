using Observatory.Monitor.Wpf.ViewModels;
using System.ComponentModel;
using System.Windows;

namespace Observatory.Monitor.Wpf.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _viewModel.Shutdown();
    }
}
