using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Bentley.Windowing;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管道号清单模态窗（只读展示，不定位、不导出、不写模型）。
    /// <para>
    /// Owner 设为 MicroStation 主窗口；扫描在 Loaded 后的 Dispatcher 回调用主线程执行，
    /// 因为 EC 实例只能在入口线程的遍历作用域里访问，不能丢到 Task.Run。
    /// </para>
    /// </summary>
    internal partial class PipeNumbersWindow : Window
    {
        private readonly List<PipeNumberRow> allRows = new List<PipeNumberRow>();
        private PipeNumberQueryResult result;
        private bool loaded;
        private bool refreshing;

        internal PipeNumbersWindow()
        {
            InitializeComponent();
            if (SearchHint != null) SearchHint.Visibility = Visibility.Visible;
        }

        internal static void ShowModal()
        {
            try
            {
                var window = new PipeNumbersWindow();
                IntPtr owner = IntPtr.Zero;
                try
                {
                    var host = WindowManager.GetForMicroStation().MainWindow;
                    if (host != null && host.IsHandleCreated) owner = host.Handle;
                }
                catch
                {
                    owner = IntPtr.Zero;
                }
                if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show("打开管道号清单失败：" + ex.Message,
                    "管道号清单", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (loaded) return;
            loaded = true;
            Dispatcher.BeginInvoke(new Action(delegate { Refresh(); }),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Refresh();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchHint != null)
                SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            ApplyFilter();
        }

        private void SourceFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PipeGrid == null) return;
            ApplyFilter();
        }

        private void Refresh()
        {
            if (refreshing) return;
            refreshing = true;
            if (RefreshButton != null) RefreshButton.IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
            if (EmptyText != null)
            {
                EmptyText.Text = "正在读取活动模型与参考文件…";
                EmptyText.Visibility = Visibility.Visible;
            }
            if (StatusText != null) StatusText.Text = "正在读取…";

            try
            {
                result = OpenPlantPipeNumberScanner.Scan();
                allRows.Clear();
                allRows.AddRange(result.Rows);
                UpdateSummary();
                ShowIssues();
                ApplyFilter();
            }
            catch (Exception ex)
            {
                result = null;
                allRows.Clear();
                UpdateSummary();
                ApplyFilter();
                if (IssuePanel != null && IssuesText != null)
                {
                    IssuesText.Text = "读取失败：" + ex.Message;
                    IssuesText.ToolTip = IssuesText.Text;
                    IssuePanel.Visibility = Visibility.Visible;
                }
                if (StatusText != null) StatusText.Text = "读取失败。";
            }
            finally
            {
                Mouse.OverrideCursor = null;
                if (RefreshButton != null) RefreshButton.IsEnabled = true;
                refreshing = false;
            }
        }

        private void UpdateSummary()
        {
            if (ActiveText == null || ReferencedText == null || ReferenceFileText == null
                || DetailText == null) return;
            if (result == null)
            {
                ActiveText.Text = "0 行";
                ReferencedText.Text = "0 行";
                ReferenceFileText.Text = "0 个";
                DetailText.Text = "";
                return;
            }
            ActiveText.Text = result.ActiveRowCount.ToString(CultureInfo.InvariantCulture) + " 行";
            ReferencedText.Text = result.ReferencedRowCount.ToString(CultureInfo.InvariantCulture) + " 行";
            ReferenceFileText.Text = result.ReferenceFileCount.ToString(CultureInfo.InvariantCulture) + " 个";
            DetailText.Text = "活动构件 " + result.ActiveElementCount.ToString(CultureInfo.InvariantCulture)
                + " · 参考构件 " + result.ReferencedElementCount.ToString(CultureInfo.InvariantCulture)
                + " · 未编号 " + result.UnnumberedElementCount.ToString(CultureInfo.InvariantCulture)
                + " · 读取于 " + result.ReadAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private void ApplyFilter()
        {
            if (PipeGrid == null) return;
            string query = SearchBox == null ? "" : (SearchBox.Text ?? "").Trim();
            int sourceFilter = SourceFilterBox == null ? 0 : SourceFilterBox.SelectedIndex;
            IEnumerable<PipeNumberRow> rows = allRows;
            if (sourceFilter == 1)
                rows = rows.Where(row => row.SourceKind == PipeNumberSourceKind.Active);
            else if (sourceFilter == 2)
                rows = rows.Where(row => row.SourceKind == PipeNumberSourceKind.Referenced);
            if (query.Length > 0)
            {
                rows = rows.Where(row => Contains(row.Number, query)
                    || Contains(row.ReferenceDisplay, query)
                    || Contains(row.ModelName, query)
                    || Contains(row.Status, query)
                    || Contains(row.Source, query));
            }
            List<PipeNumberRow> shown = rows.ToList();
            PipeGrid.ItemsSource = shown;

            if (EmptyText != null)
            {
                if (allRows.Count == 0)
                {
                    EmptyText.Text = result == null
                        ? "读取失败，请查看下方问题说明。"
                        : "没有读取到管道数据。请确认活动模型中有 OpenPlant 管道，或参考文件是否已加载。";
                    EmptyText.Visibility = Visibility.Visible;
                }
                else if (shown.Count == 0)
                {
                    EmptyText.Text = "没有符合当前筛选的管线。";
                    EmptyText.Visibility = Visibility.Visible;
                }
                else
                {
                    EmptyText.Visibility = Visibility.Collapsed;
                }
            }

            if (StatusText != null)
            {
                string info = "显示 " + shown.Count.ToString(CultureInfo.InvariantCulture)
                    + " / " + allRows.Count.ToString(CultureInfo.InvariantCulture) + " 行";
                if (sourceFilter == 1) info += " · 仅活动模型";
                else if (sourceFilter == 2) info += " · 仅参考模型";
                if (query.Length > 0) info += "（搜索：“" + query + "”）";
                if (result != null && result.DuplicateElementCount > 0)
                    info += " · 已去重 " + result.DuplicateElementCount.ToString(CultureInfo.InvariantCulture) + " 项";
                if (result != null && result.Issues.Count > 0)
                    info += " · 读取问题 " + result.Issues.Count.ToString(CultureInfo.InvariantCulture) + " 条";
                StatusText.Text = info;
            }
        }

        private void ShowIssues()
        {
            if (IssuePanel == null || IssuesText == null) return;
            if (result == null || result.Issues.Count == 0)
            {
                IssuePanel.Visibility = Visibility.Collapsed;
                IssuesText.Text = "";
                IssuesText.ToolTip = null;
                return;
            }

            var messages = new List<string>();
            foreach (PipeNumberIssue issue in result.Issues)
            {
                string where;
                if (issue.SourceKind == PipeNumberSourceKind.Active)
                {
                    where = "活动模型";
                }
                else
                {
                    where = "参考文件 " + (issue.ReferenceName ?? "");
                    if (!string.IsNullOrEmpty(issue.ModelName)) where += " / " + issue.ModelName;
                    if (issue.Depth > 0)
                        where += "（第 " + issue.Depth.ToString(CultureInfo.InvariantCulture) + " 层）";
                }
                messages.Add(where + "：" + issue.Message);
            }

            IssuesText.ToolTip = string.Join(Environment.NewLine, messages.ToArray());
            int shown = Math.Min(4, messages.Count);
            string text = "读取问题 " + messages.Count.ToString(CultureInfo.InvariantCulture) + " 条："
                + string.Join("；", messages.Take(shown).ToArray());
            if (messages.Count > shown) text += " ……（悬停查看全部）";
            IssuesText.Text = text;
            IssuePanel.Visibility = Visibility.Visible;
        }

        private static bool Contains(string value, string query)
        {
            return !string.IsNullOrEmpty(value)
                && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
