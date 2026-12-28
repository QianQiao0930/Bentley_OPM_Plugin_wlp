using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SteelSectionProbe
{
    /// <summary>原型页面的窗口导航与数值步进，仅编辑原输入控件。</summary>
    internal partial class Q1SupportPage
    {
        private void UpdateSeriesLayout()
        {
            bool q4=SeriesCombo.SelectedIndex==2, q2=SeriesCombo.SelectedIndex==1;
            int old=Math.Max(0,TypeCombo.SelectedIndex);TypeCombo.Items.Clear();
            foreach(string label in q4?new[]{"类型1 · 上置，向外伸","类型2 · 上置，向主管侧伸","类型3 · 上置，双侧伸","类型4 · 下置，向外伸","类型5 · 下置，向主管侧伸","类型6 · 下置，双侧伸"}:q2?new[]{"类型1 · 水平大管，两侧水平小管","类型2 · 水平大管，单侧水平小管","类型3 · 水平大管，单侧立管","类型4 · 立管支撑立管"}:new[]{"类型1 · 小管在下，两管垂直","类型2 · 小管在上，两管垂直","类型3 · 小管在上，两管平行（带垫板）","类型4 · 小管在下，两管平行（带垫板）"})TypeCombo.Items.Add(label);
            TypeCombo.SelectedIndex=Math.Min(old,TypeCombo.Items.Count-1);
            SpanPanel.Visibility=q4?Visibility.Visible:Visibility.Collapsed;
            BearingPanel.Visibility=q2?Visibility.Visible:Visibility.Collapsed;
            Q2Panel.Visibility=q2||q4?Visibility.Visible:Visibility.Collapsed;
            DistanceLabel.Text=q4?"主管中心至横角钢顶面 H（mm，最大 1000）":q2?"两管中心间距 L（mm，最大1000）":"小管与大管中心间距 H（mm，最大1000）";
        }
        private void BackHome_Click(object sender, RoutedEventArgs e) { MainWindow.Current?.ShowHome(); }
        private void TitleDrag_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase) return;
            MainWindow.Current?.BeginTitleDrag();
        }
        private void MinimizeUi_Click(object sender, RoutedEventArgs e) { MainWindow.Current?.MinimizeFromHome(); }
        private void CloseUi_Click(object sender, RoutedEventArgs e) { MainWindow.Current?.Close(); }
        private void StepUi_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            string[] command = ((string)button.Tag).Split(':');
            var input = (TextBox)FindName(command[0]);
            if (!input.IsEnabled) return;
            double value;
            if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) &&
                !double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return;
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            value += double.Parse(command[1], CultureInfo.InvariantCulture);
            // 与直接输入相同：由原 TextChanged 处理失效、校验和预览提示。
            input.Text = value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
