using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace FoundationDesigner.UI.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        [ObservableProperty]
        private string _windowTitle = "ETABS Foundation Designer | Demo data only | Not for design";

        [ObservableProperty]
        private ObservableCollection<object> _tabs;

        [ObservableProperty]
        private object _selectedTab;

        public MainViewModel()
        {
            Tabs = new ObservableCollection<object>
            {
                new { Header = "Project", Content = "Project Information" },
                new { Header = "ETABS Import", Content = "Demo only: no live ETABS connection or imported reactions." },
                new { Header = "Loads", Content = "Load Combinations & Reactions" },
                new { Header = "Geometry", Content = "Footing Geometry & Sizing" },
                new { Header = "Soil", Content = "Soil Parameters & Bearing Pressure" },
                new { Header = "Design", Content = "Structural Design (IS 456)" },
                new { Header = "Optimization", Content = "Optimization Engine" },
                new { Header = "Drawings", Content = "Generate Drawings" },
                new { Header = "Reports", Content = "Generate PDF Reports" }
            };

            SelectedTab = Tabs[0];
        }
    }
}
