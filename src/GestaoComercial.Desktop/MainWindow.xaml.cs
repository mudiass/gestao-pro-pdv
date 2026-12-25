using System.Windows;
using GestaoComercial.Application.Models;

namespace GestaoComercial.Desktop;

public partial class MainWindow : Window
{
    public DashboardSnapshot Dashboard { get; }

    public MainWindow()
    {
        InitializeComponent();
        Dashboard = new DashboardService().GetDashboard();
        DataContext = this;
    }
}