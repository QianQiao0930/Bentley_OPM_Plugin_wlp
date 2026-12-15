using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Bentley.Windowing;
using Microsoft.Win32;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管道号清单模态窗：模型管线清单、来源筛选，以及和外部管线表的对比。
    /// <para>
    /// Owner 设为 MicroStation 主窗口；扫描在 Loaded 后的 Dispatcher 回调用主线程执行，
    /// 因为 EC 实例只能在入口线程的遍历作用域里访问，不能丢到 Task.Run。
    /// </para>
    /// </summary>
    internal partial class PipeNumbersWindow : Window
    {
        private readonly List<PipeNumberRow> allRows = new List<PipeNumberRow>();
        private readonly List<PipeNumberComparisonRow> allComparisonRows =
            new List<PipeNumberComparisonRow>();
        private PipeNumberQueryResult result;
        private PipeNumberTable currentTable;
        private PipeNumberComparisonResult comparison;
        private string scanError;
        private string tableError;
        private bool loaded;
        private bool refreshing;

        internal PipeNumbersWindow()
        {
            InitializeComponent();
            if (SearchHint != null) SearchHint.Visibility = Visibility.Visible;
            UpdateFilterControls();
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
            ApplyModelFilter();
            ApplyComparisonFilter();
            UpdateStatusText();
        }

        private void SourceFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PipeGrid == null) return;
            ApplyModelFilter();
            UpdateStatusText();
        }

        private void ComparisonFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ComparisonGrid == null) return;
            ApplyComparisonFilter();
            UpdateStatusText();
        }

        private void ViewTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewTabs == null) return;
            if (e.AddedItems == null || e.AddedItems.Count == 0
                || !(e.AddedItems[0] is TabItem)) return;
            UpdateFilterControls();
            UpdateStatusText();
        }

        private void LoadTable_Click(object sender, RoutedEventArgs e)
        {
            if (result == null)
            {
                if (StatusText != null) StatusText.Text = "请先刷新模型管线，再载入管线表。";
                return;
            }

            var dialog = new OpenFileDialog
            {
                Title = "载入管线号台账",
                Filter = "管线表 CSV (*.csv;*.txt)|*.csv;*.txt|所有文件 (*.*)|*.*",
                DefaultExt = ".csv",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                PipeNumberTable table = PipeNumberTableParser.ParseCsv(dialog.FileName);
                currentTable = table;
                tableError = null;
                comparison = PipeNumberComparisonService.Compare(result, table);
                allComparisonRows.Clear();
                allComparisonRows.AddRange(comparison.Rows);
                if (ComparisonFilterBox != null) ComparisonFilterBox.SelectedIndex = 0;
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyComparisonFilter();
                if (ViewTabs != null) ViewTabs.SelectedIndex = 1;
                UpdateFilterControls();
                UpdateStatusText();
            }
            catch (Exception ex)
            {
                currentTable = null;
                comparison = null;
                allComparisonRows.Clear();
                tableError = "载入管线表失败：" + ex.Message;
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyComparisonFilter();
                UpdateStatusText();
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (comparison == null)
            {
                if (StatusText != null) StatusText.Text = "没有可导出的对比结果。";
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "导出管线号对比结果",
                Filter = "Excel 工作簿 (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = SuggestedExportName()
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                PipeNumberComparisonExporter.WriteExcel(dialog.FileName, comparison);
                if (StatusText != null)
                {
                    StatusText.Text = "对比结果已导出：" + dialog.FileName;
                    StatusText.ToolTip = dialog.FileName;
                }
                MessageBox.Show(this, "对比结果已导出：\n" + dialog.FileName,
                    "导出对比结果", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                if (StatusText != null) StatusText.Text = "导出失败：" + ex.Message;
                MessageBox.Show(this, "导出对比结果失败：" + ex.Message,
                    "导出对比结果", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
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
            if (StatusText != null)
            {
                StatusText.Text = "正在读取…";
                StatusText.ToolTip = null;
            }

            try
            {
                result = OpenPlantPipeNumberScanner.Scan();
                scanError = null;
                allRows.Clear();
                allRows.AddRange(result.Rows);
                if (currentTable != null)
                {
                    comparison = PipeNumberComparisonService.Compare(result, currentTable);
                    allComparisonRows.Clear();
                    allComparisonRows.AddRange(comparison.Rows);
                }
                else
                {
                    comparison = null;
                    allComparisonRows.Clear();
                }

                UpdateSummary();
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyModelFilter();
                ApplyComparisonFilter();
                UpdateStatusText();
            }
            catch (Exception ex)
            {
                result = null;
                scanError = ex.Message;
                allRows.Clear();
                comparison = null;
                allComparisonRows.Clear();
                UpdateSummary();
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyModelFilter();
                ApplyComparisonFilter();
                UpdateStatusText();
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

        private void UpdateComparisonInfo()
        {
            if (TableInfoText == null) return;
            if (!string.IsNullOrEmpty(tableError))
            {
                TableInfoText.Text = tableError;
                TableInfoText.Foreground = (Brush)FindResource("ErrorBrush");
                TableInfoText.ToolTip = tableError;
                return;
            }
            if (currentTable == null)
            {
                TableInfoText.Text = "未载入管线表。点击“载入管线表…”选择 CSV 文件。";
                TableInfoText.Foreground = (Brush)FindResource("MutedBrush");
                TableInfoText.ToolTip = null;
                return;
            }
            if (!string.IsNullOrEmpty(scanError))
            {
                TableInfoText.Text = "模型读取失败，无法与管线表对比。";
                TableInfoText.Foreground = (Brush)FindResource("ErrorBrush");
                TableInfoText.ToolTip = scanError;
                return;
            }
            if (comparison == null)
            {
                TableInfoText.Text = "已载入管线表，等待模型数据后对比。";
                TableInfoText.Foreground = (Brush)FindResource("MutedBrush");
                TableInfoText.ToolTip = currentTable.FilePath;
                return;
            }

            string info = (currentTable.FileName ?? "") + " · 表格 "
                + comparison.TableUniqueNumberCount.ToString(CultureInfo.InvariantCulture)
                + " 个号 · 匹配 " + comparison.BothCount.ToString(CultureInfo.InvariantCulture)
                + " · 模型有表格无 " + comparison.ModelOnlyCount.ToString(CultureInfo.InvariantCulture)
                + " · 表格有模型无 " + comparison.TableOnlyCount.ToString(CultureInfo.InvariantCulture);
            if (comparison.Issues.Count > 0)
                info += " · 表格问题 "
                    + comparison.Issues.Count.ToString(CultureInfo.InvariantCulture) + " 条";
            TableInfoText.Text = info;
            TableInfoText.Foreground = (Brush)FindResource("InkBrush");
            TableInfoText.ToolTip = info + Environment.NewLine + (currentTable.FilePath ?? "");
        }

        private void UpdateFilterControls()
        {
            bool comparisonTab = ViewTabs != null && ViewTabs.SelectedIndex == 1;
            if (SourceFilterBox != null)
                SourceFilterBox.Visibility = comparisonTab ? Visibility.Collapsed : Visibility.Visible;
            if (ComparisonFilterBox != null)
            {
                ComparisonFilterBox.Visibility = comparisonTab ? Visibility.Visible : Visibility.Collapsed;
                ComparisonFilterBox.IsEnabled = comparison != null;
            }
            if (ExportButton != null) ExportButton.IsEnabled = comparison != null;
        }

        private void ApplyModelFilter()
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
        }

        private void ApplyComparisonFilter()
        {
            if (ComparisonGrid == null) return;
            string query = SearchBox == null ? "" : (SearchBox.Text ?? "").Trim();
            int comparisonFilter = ComparisonFilterBox == null ? 0 : ComparisonFilterBox.SelectedIndex;
            IEnumerable<PipeNumberComparisonRow> rows = allComparisonRows;
            if (comparisonFilter == 1)
                rows = rows.Where(row => row.Kind == PipeNumberComparisonKind.ModelOnly);
            else if (comparisonFilter == 2)
                rows = rows.Where(row => row.Kind == PipeNumberComparisonKind.TableOnly);
            else if (comparisonFilter == 3)
                rows = rows.Where(row => row.Kind == PipeNumberComparisonKind.Both);
            if (query.Length > 0)
            {
                rows = rows.Where(row => Contains(row.Number, query)
                    || Contains(row.Comparison, query)
                    || Contains(row.Source, query)
                    || Contains(row.ReferenceName, query)
                    || Contains(row.ModelName, query)
                    || Contains(row.ModelStatus, query)
                    || Contains(row.TableSequence, query)
                    || Contains(row.TableQuantity, query)
                    || Contains(row.TablePid, query)
                    || Contains(row.TableRemark, query)
                    || Contains(row.TableOther, query)
                    || Contains(row.Note, query)
                    || Contains(row.ModelDetail, query));
            }
            List<PipeNumberComparisonRow> shown = rows.ToList();
            ComparisonGrid.ItemsSource = shown;

            if (ComparisonEmptyText != null)
            {
                if (!string.IsNullOrEmpty(tableError))
                {
                    ComparisonEmptyText.Text = "管线表未成功载入，请查看上方提示。";
                    ComparisonEmptyText.Visibility = Visibility.Visible;
                }
                else if (!string.IsNullOrEmpty(scanError))
                {
                    ComparisonEmptyText.Text = "模型读取失败，无法生成对比结果。";
                    ComparisonEmptyText.Visibility = Visibility.Visible;
                }
                else if (allComparisonRows.Count == 0)
                {
                    ComparisonEmptyText.Text = currentTable == null
                        ? "载入管线表后显示对比结果。"
                        : "没有可显示的对比结果。";
                    ComparisonEmptyText.Visibility = Visibility.Visible;
                }
                else if (shown.Count == 0)
                {
                    ComparisonEmptyText.Text = "没有符合当前筛选的对比结果。";
                    ComparisonEmptyText.Visibility = Visibility.Visible;
                }
                else
                {
                    ComparisonEmptyText.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void UpdateStatusText()
        {
            if (StatusText == null) return;
            string query = SearchBox == null ? "" : (SearchBox.Text ?? "").Trim();
            int issueCount = CountIssues();
            bool comparisonTab = ViewTabs != null && ViewTabs.SelectedIndex == 1;

            if (comparisonTab)
            {
                if (comparison == null)
                {
                    StatusText.Text = !string.IsNullOrEmpty(scanError)
                        ? "读取失败：" + scanError
                        : "对比：尚未生成结果";
                    StatusText.ToolTip = StatusText.Text;
                    return;
                }
                int shown = ComparisonGrid == null || ComparisonGrid.Items == null
                    ? 0
                    : ComparisonGrid.Items.Count;
                string info = "对比：显示 " + shown.ToString(CultureInfo.InvariantCulture)
                    + " / " + allComparisonRows.Count.ToString(CultureInfo.InvariantCulture) + " 条";
                int comparisonFilter = ComparisonFilterBox == null ? 0 : ComparisonFilterBox.SelectedIndex;
                if (comparisonFilter == 1) info += " · 仅模型有，表格无";
                else if (comparisonFilter == 2) info += " · 仅表格有，模型无";
                else if (comparisonFilter == 3) info += " · 仅匹配";
                if (query.Length > 0) info += "（搜索：“" + query + "”）";
                info += " · 匹配 " + comparison.BothCount.ToString(CultureInfo.InvariantCulture)
                    + " · 模型有表格无 " + comparison.ModelOnlyCount.ToString(CultureInfo.InvariantCulture)
                    + " · 表格有模型无 " + comparison.TableOnlyCount.ToString(CultureInfo.InvariantCulture);
                if (issueCount > 0)
                    info += " · 问题 " + issueCount.ToString(CultureInfo.InvariantCulture) + " 条";
                StatusText.Text = info;
                StatusText.ToolTip = info;
                return;
            }

            int modelShown = PipeGrid == null || PipeGrid.Items == null ? 0 : PipeGrid.Items.Count;
            string modelInfo = "显示 " + modelShown.ToString(CultureInfo.InvariantCulture)
                + " / " + allRows.Count.ToString(CultureInfo.InvariantCulture) + " 行";
            int sourceFilter = SourceFilterBox == null ? 0 : SourceFilterBox.SelectedIndex;
            if (sourceFilter == 1) modelInfo += " · 仅活动模型";
            else if (sourceFilter == 2) modelInfo += " · 仅参考模型";
            if (query.Length > 0) modelInfo += "（搜索：“" + query + "”）";
            if (result != null && result.DuplicateElementCount > 0)
                modelInfo += " · 已去重 "
                    + result.DuplicateElementCount.ToString(CultureInfo.InvariantCulture) + " 项";
            if (issueCount > 0)
                modelInfo += " · 问题 " + issueCount.ToString(CultureInfo.InvariantCulture) + " 条";
            if (!string.IsNullOrEmpty(scanError)) modelInfo = "读取失败：" + scanError;
            StatusText.Text = modelInfo;
            StatusText.ToolTip = modelInfo;
        }

        private int CountIssues()
        {
            int count = 0;
            if (result != null && result.Issues != null) count += result.Issues.Count;
            if (comparison != null && comparison.Issues != null) count += comparison.Issues.Count;
            else if (currentTable != null && currentTable.Issues != null)
                count += currentTable.Issues.Count;
            if (!string.IsNullOrEmpty(scanError)) count++;
            if (!string.IsNullOrEmpty(tableError)) count++;
            return count;
        }

        private void ShowIssues()
        {
            if (IssuePanel == null || IssuesText == null) return;
            var messages = new List<string>();

            if (!string.IsNullOrWhiteSpace(scanError))
                messages.Add("模型读取失败：" + scanError);

            if (result != null && result.Issues != null)
            {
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
            }

            if (!string.IsNullOrWhiteSpace(tableError)) messages.Add(tableError);
            if (comparison != null && comparison.Issues != null)
            {
                foreach (string issue in comparison.Issues)
                    if (!string.IsNullOrWhiteSpace(issue)) messages.Add("管线表：" + issue);
            }
            else if (currentTable != null && currentTable.Issues != null)
            {
                foreach (string issue in currentTable.Issues)
                    if (!string.IsNullOrWhiteSpace(issue)) messages.Add("管线表：" + issue);
            }

            if (messages.Count == 0)
            {
                IssuePanel.Visibility = Visibility.Collapsed;
                IssuesText.Text = "";
                IssuesText.ToolTip = null;
                return;
            }

            IssuesText.ToolTip = string.Join(Environment.NewLine, messages.ToArray());
            int shown = Math.Min(4, messages.Count);
            string text = "问题 " + messages.Count.ToString(CultureInfo.InvariantCulture) + " 条："
                + string.Join("；", messages.Take(shown).ToArray());
            if (messages.Count > shown) text += " ……（悬停查看全部）";
            IssuesText.Text = text;
            IssuePanel.Visibility = Visibility.Visible;
        }

        private string SuggestedExportName()
        {
            string baseName = currentTable != null && !string.IsNullOrEmpty(currentTable.FileName)
                ? Path.GetFileNameWithoutExtension(currentTable.FileName)
                : "管线对比";
            return baseName + "_对比结果_"
                + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".xlsx";
        }

        private static bool Contains(string value, string query)
        {
            return !string.IsNullOrEmpty(value)
                && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
