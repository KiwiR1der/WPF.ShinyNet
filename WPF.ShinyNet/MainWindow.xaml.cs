using System.Windows;
using Microsoft.Extensions.Logging;

namespace WPF.ShinyNet
{
    public partial class MainWindow : Window
    {
        public MainWindow(MainViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }
    }
}