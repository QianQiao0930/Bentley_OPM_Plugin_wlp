using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>人工指定管线号列。自动识别失败时弹出。</summary>
    internal partial class PipeNumberColumnPickerWindow : Window
    {
        internal int SelectedColumn { get; private set; }

        internal PipeNumberColumnPickerWindow(List<PipeNumberColumnOption> options,
            string prompt, int preferredColumn)
        {
            InitializeComponent();
            SelectedColumn = -1;
            ColumnGrid.ItemsSource = options;
            if (!string.IsNullOrWhiteSpace(prompt)) PromptText.Text = prompt;
            SubtitleText.Text = preferredColumn >= 0
                ? "当前已指定过管线号列，可以重新选择"
                : "自动识别失败，请人工确认管线号所在列";

            PipeNumberColumnOption selected = null;
            if (options != null)
            {
                foreach (PipeNumberColumnOption option in options)
                {
                    if (option.ColumnIndex == preferredColumn)
                    {
                        selected = option;
                        break;
                    }
                }
                if (selected == null && options.Count > 0) selected = options[0];
            }
            if (selected != null)
            {
                ColumnGrid.SelectedItem = selected;
                ColumnGrid.ScrollIntoView(selected);
            }
        }

        internal static int? Pick(Window owner, PipeNumberTable table, string prompt,
            int preferredColumn)
        {
            if (table == null) return null;
            List<PipeNumberColumnOption> options = table.GetColumnOptions();
            if (options.Count == 0) return null;
            var window = new PipeNumberColumnPickerWindow(options, prompt, preferredColumn);
            if (owner != null) window.Owner = owner;
            return window.ShowDialog() == true ? (int?)window.SelectedColumn : null;
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            Confirm();
        }

        private void ColumnGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            DataGridRow row = ItemsControl.ContainerFromElement(ColumnGrid,
                e.OriginalSource as DependencyObject) as DataGridRow;
            if (row == null) return;
            Confirm();
        }

        private void Confirm()
        {
            var option = ColumnGrid.SelectedItem as PipeNumberColumnOption;
            if (option == null)
            {
                MessageBox.Show(this, "请先在列表中选择一列。", "指定管线号列",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SelectedColumn = option.ColumnIndex;
            DialogResult = true;
        }
    }
}
