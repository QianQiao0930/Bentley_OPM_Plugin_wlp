using System;
using System.Windows;
using System.Windows.Controls;
namespace SteelSectionProbe
{
    // 仅为真实XAML提供隔离的展示状态；不启动Bentley工具或读取用户偏好。
    internal sealed class MainWindow
    {
        internal static MainWindow Current = new MainWindow();
        internal bool Returned;
        internal void ShowHome() { Returned = true; }
        internal void BeginTitleDrag() { }
        internal void MinimizeFromHome() { }
        internal void Close() { }
    }
    internal partial class Q1SupportPage : UserControl
    {
        internal Q1SupportPage()
        {
            InitializeComponent();
            SmallDnCombo.ItemsSource = new[] { "DN15 | 1/2\"", "DN80 | 3\"", "DN100 | 4\"" };
            SmallDnCombo.SelectedIndex = 1;
            SpecificationText.Text = "子项 C · ∠100×10 · 允许荷载 3 kN";
        }
        private void Series_Changed(object sender, RoutedEventArgs e)
        {
            if (Q2Panel == null) return;
            UpdateSeriesLayout();
            if(SeriesCombo.SelectedIndex==2)
            {
                SmallDnCombo.SelectedIndex=0;
                SpecificationText.Text="子项 B · ∠75×7 · 允许荷载 0.7 kN";
            }
            Parameter_Changed(sender, e);
        }
        private void Parameter_Changed(object sender, RoutedEventArgs e)
        {
            if (AngleButton == null) return;
            AngleButton.Visibility = SeriesCombo.SelectedIndex == 1 && TypeCombo.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
            ConfirmButton.IsEnabled = false;
        }
        private void AxisOffset_Changed(object sender, RoutedEventArgs e) { if (ConfirmButton != null) ConfirmButton.IsEnabled = false; }
        private void Pick_Click(object sender, RoutedEventArgs e) { }
        private void End_Click(object sender, RoutedEventArgs e) { }
        private void Update_Click(object sender, RoutedEventArgs e) { }
        private void Angle_Click(object sender, RoutedEventArgs e) { }
        private void Slide_Click(object sender, RoutedEventArgs e) { }
        private void ApplyOffset_Click(object sender, RoutedEventArgs e) { }
        private void Confirm_Click(object sender, RoutedEventArgs e) { }
    }
}
