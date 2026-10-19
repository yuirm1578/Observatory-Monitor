using System.ComponentModel;
using System.Windows;
using Observatory.Monitor.Wpf.ViewModels;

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