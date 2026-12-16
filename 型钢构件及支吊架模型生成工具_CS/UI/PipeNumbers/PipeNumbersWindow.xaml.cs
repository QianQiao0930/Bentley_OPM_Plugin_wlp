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
    /// 管道号清单模态窗：模型管线清单、管线表对比、统计和复制。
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
        private DataGrid copyMenuGrid;

        internal PipeNumbersWindow()
        {
            InitializeComponent();
            LoadBackupFolder();
            ResetSyncColumns();
            UpdateFilterControls();
            UpdateStatisticsTab();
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
            UpdateSearchHint();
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
            if (ViewTabs.SelectedIndex == 2) UpdateStatisticsTab();
            UpdateStatusText();
        }

        private void LoadTable_Click(object sender, RoutedEventArgs e)
        {
            if (result == null)
            {
                SetStatus("请先刷新模型管线，再载入管线表。");
                return;
            }

            var dialog = new OpenFileDialog
            {
                Title = "载入管线号台账",
                Filter = "管线表 (*.xlsx;*.xlsm;*.csv;*.txt)|*.xlsx;*.xlsm;*.csv;*.txt"
                    + "|Excel 工作簿 (*.xlsx;*.xlsm)|*.xlsx;*.xlsm"
                    + "|CSV 管线表 (*.csv;*.txt)|*.csv;*.txt|所有文件 (*.*)|*.*",
                DefaultExt = ".xlsx",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) return;

            PipeNumberTable table;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                table = PipeNumberTableParser.ParseFile(dialog.FileName);
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                ClearComparison("载入管线表失败：" + ex.Message);
                return;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            if (table == null || table.ColumnCount == 0)
            {
                string message = table != null && table.Issues != null && table.Issues.Count > 0
                    ? table.Issues[0]
                    : "表格为空或没有可用的列。";
                ClearComparison("载入管线表失败：" + message);
                return;
            }

            if (table.NeedsColumnSelection)
            {
                if (table.GetColumnOptions().Count == 0)
                {
                    ClearComparison("表格中没有可选的列，无法指定管线号列。");
                    return;
                }
                string prompt = "未能自动识别管线号列";
                if (!string.IsNullOrEmpty(table.SheetName))
                    prompt += "（工作表：" + table.SheetName + "）";
                prompt += "。请选择包含管线号的列；右侧示例值可以帮助判断。";
                int? selected = PipeNumberColumnPickerWindow.Pick(this, table,
                    prompt,
                    table.NumberColumnIndex);
                if (!selected.HasValue)
                {
                    SetStatus("未选择管线号列，已取消载入。");
                    return;
                }
                PipeNumberTableParser.ApplyNumberColumn(table, selected.Value);
            }

            if (ComparisonFilterBox != null) ComparisonFilterBox.SelectedIndex = 0;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                currentTable = table;
                ResetSyncColumns();
                tableError = null;
                RebuildComparison();
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyComparisonFilter();
                UpdateStatisticsTab();
                if (ViewTabs != null) ViewTabs.SelectedIndex = 1;
                UpdateFilterControls();
                UpdateStatusText();
            }
            catch (Exception ex)
            {
                ClearComparison("载入管线表失败：" + ex.Message);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private void PickColumn_Click(object sender, RoutedEventArgs e)
        {
            if (currentTable == null)
            {
                SetStatus("请先载入管线表。");
                return;
            }
            if (currentTable.GetColumnOptions().Count == 0)
            {
                SetStatus("表格中没有可选的列，无法指定管线号列。");
                return;
            }
            string manualPrompt = "请选择管线号所在列。当前列会预先选中。";
            if (!string.IsNullOrEmpty(currentTable.SheetName))
                manualPrompt = "工作表：" + currentTable.SheetName
                    + "。请选择管线号所在列，当前列会预先选中。";
            int? selected = PipeNumberColumnPickerWindow.Pick(this, currentTable,
                manualPrompt,
                currentTable.NumberColumnIndex);
            if (!selected.HasValue) return;
            if (!currentTable.NeedsColumnSelection
                && selected.Value == currentTable.NumberColumnIndex) return;

            try
            {
                PipeNumberTableParser.ApplyNumberColumn(currentTable, selected.Value);
                ResetSyncColumns();
                RebuildComparison();
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyComparisonFilter();
                UpdateStatisticsTab();
                UpdateStatusText();
                SetStatus("管线号列已改为：" + ColumnLabel(currentTable));
            }
            catch (Exception ex)
            {
                SetStatus("指定管线号列失败：" + ex.Message);
            }
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (comparison == null)
            {
                SetStatus("没有可导出的对比结果。");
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
                SetStatus("对比结果已导出：" + dialog.FileName);
                MessageBox.Show(this, "对比结果已导出：\n" + dialog.FileName,
                    "导出对比结果", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetStatus("导出失败：" + ex.Message);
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
            InvalidateSync();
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
                RebuildComparison();
                UpdateSummary();
                UpdateComparisonInfo();
                UpdateFilterControls();
                ShowIssues();
                ApplyModelFilter();
                ApplyComparisonFilter();
                UpdateStatisticsTab();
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
                UpdateStatisticsTab();
                UpdateStatusText();
            }
            finally
            {
                Mouse.OverrideCursor = null;
                if (RefreshButton != null) RefreshButton.IsEnabled = true;
                refreshing = false;
            }
        }

        private void RebuildComparison()
        {
            if (result != null && currentTable != null)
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
        }

        private void ClearComparison(string message)
        {
            currentTable = null;
            ResetSyncColumns();
            comparison = null;
            allComparisonRows.Clear();
            tableError = message;
            UpdateComparisonInfo();
            UpdateFilterControls();
            ShowIssues();
            ApplyComparisonFilter();
            UpdateStatisticsTab();
            UpdateStatusText();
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
                TableInfoText.Text = "未载入管线表。点击“载入管线表…”选择 CSV / Excel 文件。";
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

            string label = currentTable.FileName ?? "";
            if (!string.IsNullOrEmpty(currentTable.SheetName))
                label += "（" + currentTable.SheetName + "）";
            string info = label + (currentTable.FirstDataRow > 0 ? $" · 第 {currentTable.FirstDataRow} 行起" : "") + " · 列：" + ColumnLabel(currentTable)
                + " · 表格 " + comparison.TableUniqueNumberCount.ToString(CultureInfo.InvariantCulture)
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
            int tabIndex = ViewTabs == null ? 0 : ViewTabs.SelectedIndex;
            if (ModelSummary != null && FilterBar != null)
                ModelSummary.Visibility = FilterBar.Visibility = tabIndex == 3 ? Visibility.Collapsed : Visibility.Visible;
            bool modelTab = tabIndex == 0;
            bool comparisonTab = tabIndex == 1;
            bool statsTab = tabIndex == 2;

            if (SourceFilterBox != null)
                SourceFilterBox.Visibility = modelTab ? Visibility.Visible : Visibility.Collapsed;
            if (ComparisonFilterBox != null)
            {
                ComparisonFilterBox.Visibility = comparisonTab ? Visibility.Visible : Visibility.Collapsed;
                ComparisonFilterBox.IsEnabled = comparison != null;
            }
            if (SearchBox != null)
                SearchBox.Visibility = tabIndex >= 2 ? Visibility.Collapsed : Visibility.Visible;
            if (StatsScopeText != null)
                StatsScopeText.Visibility = statsTab ? Visibility.Visible : Visibility.Collapsed;
            if (PickColumnButton != null) PickColumnButton.IsEnabled = currentTable != null;
            if (ExportButton != null) ExportButton.IsEnabled = comparison != null;
            UpdateSearchHint();
        }

        private void UpdateSearchHint()
        {
            if (SearchHint == null) return;
            bool statsTab = ViewTabs != null && ViewTabs.SelectedIndex >= 2;
            bool show = !statsTab && SearchBox != null && string.IsNullOrEmpty(SearchBox.Text);
            SearchHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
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

        private void UpdateStatisticsTab()
        {
            if (StatsContent == null || StatsEmptyText == null) return;
            if (comparison == null)
            {
                StatsContent.Visibility = Visibility.Collapsed;
                StatsEmptyText.Visibility = Visibility.Visible;
                if (!string.IsNullOrEmpty(tableError))
                    StatsEmptyText.Text = "管线表未成功载入，请查看上方提示。";
                else if (!string.IsNullOrEmpty(scanError))
                    StatsEmptyText.Text = "模型读取失败，无法生成统计。";
                else
                    StatsEmptyText.Text = "载入管线表后显示进度统计。";
                return;
            }

            PipeComparisonStatistics stats = PipeNumberComparisonStatistics.Build(comparison);
            StatsTableCountText.Text = stats.TableCount.ToString(CultureInfo.InvariantCulture);
            StatsModelCountText.Text = stats.ModelCount.ToString(CultureInfo.InvariantCulture);
            StatsBothCountText.Text = stats.BothCount.ToString(CultureInfo.InvariantCulture);
            StatsTableOnlyCountText.Text = stats.TableOnlyCount.ToString(CultureInfo.InvariantCulture);
            StatsModelOnlyCountText.Text = stats.ModelOnlyCount.ToString(CultureInfo.InvariantCulture);
            MetricsGrid.ItemsSource = stats.Metrics;
            SeriesGrid.ItemsSource = stats.Series;
            BuildProgressBars(stats);
            BuildSeriesGapChart(stats);
            StatsRateText.Text = "匹配率（匹配/表格）" + FormatPercent(stats.MatchRate)
                + " · 模型匹配率（匹配/模型）" + FormatPercent(stats.ModelMatchRate)
                + " · 净差 " + FormatSigned(stats.NetDifference) + " 条";
            StatsContent.Visibility = Visibility.Visible;
            StatsEmptyText.Visibility = Visibility.Collapsed;
        }

        private void BuildProgressBars(PipeComparisonStatistics stats)
        {
            ProgressBarsPanel.Children.Clear();
            Brush matchBrush = FindResource("MatchChartBrush") as Brush;
            Brush tableOnlyBrush = FindResource("TableOnlyChartBrush") as Brush;
            Brush modelOnlyBrush = FindResource("ModelOnlyChartBrush") as Brush;
            Brush trackBrush = FindResource("TrackChartBrush") as Brush;
            ProgressBarsPanel.Children.Add(CreateProgressBar(
                "表格进度（" + stats.TableCount.ToString(CultureInfo.InvariantCulture) + "）",
                stats.BothCount, stats.TableOnlyCount, "待补", matchBrush, tableOnlyBrush, trackBrush));
            ProgressBarsPanel.Children.Add(CreateProgressBar(
                "模型构成（" + stats.ModelCount.ToString(CultureInfo.InvariantCulture) + "）",
                stats.BothCount, stats.ModelOnlyCount, "多出", matchBrush, modelOnlyBrush, trackBrush));
        }

        private StackPanel CreateProgressBar(string title, int matched, int other,
            string otherLabel, Brush matchBrush, Brush otherBrush, Brush trackBrush)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var titleText = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("InkBrush")
            };
            var countText = new TextBlock
            {
                Text = "匹配 " + matched.ToString(CultureInfo.InvariantCulture)
                    + " · " + otherLabel + " " + other.ToString(CultureInfo.InvariantCulture),
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(countText, 1);
            header.Children.Add(titleText);
            header.Children.Add(countText);
            panel.Children.Add(header);

            var bar = new Grid
            {
                Height = 18,
                Margin = new Thickness(0, 5, 0, 0),
                Background = trackBrush
            };
            if (matched + other > 0)
            {
                if (matched > 0 && other > 0)
                {
                    bar.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(matched, GridUnitType.Star)
                    });
                    bar.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(other, GridUnitType.Star)
                    });
                    var matchedBorder = new Border
                    {
                        Background = matchBrush,
                        Margin = new Thickness(0, 0, 1, 0)
                    };
                    Grid.SetColumn(matchedBorder, 0);
                    var otherBorder = new Border { Background = otherBrush };
                    Grid.SetColumn(otherBorder, 1);
                    bar.Children.Add(matchedBorder);
                    bar.Children.Add(otherBorder);
                }
                else if (matched > 0)
                {
                    bar.Children.Add(new Border { Background = matchBrush });
                }
                else
                {
                    bar.Children.Add(new Border { Background = otherBrush });
                }
            }
            panel.Children.Add(bar);
            return panel;
        }

        private void BuildSeriesGapChart(PipeComparisonStatistics stats)
        {
            SeriesGapPanel.Children.Clear();
            var gaps = new List<PipeComparisonSeriesStat>();
            foreach (PipeComparisonSeriesStat series in stats.Series)
                if (series.TableOnlyCount > 0) gaps.Add(series);
            if (gaps.Count == 0)
            {
                SeriesGapPanel.Children.Add(new TextBlock
                {
                    Text = "没有待补缺口，表格中的管线号在模型中都已找到。",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            int maximum = gaps[0].TableOnlyCount;
            int show = Math.Min(8, gaps.Count);
            Brush barBrush = FindResource("TableOnlyChartBrush") as Brush;
            Brush trackBrush = FindResource("TrackChartBrush") as Brush;
            for (int index = 0; index < show; index++)
            {
                PipeComparisonSeriesStat series = gaps[index];
                var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star)
                });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = series.Series,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("InkBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = series.Series
                };
                var bar = new Grid
                {
                    Height = 14,
                    Margin = new Thickness(8, 0, 8, 0),
                    Background = trackBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                bar.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(series.TableOnlyCount, GridUnitType.Star)
                });
                int remainder = maximum - series.TableOnlyCount;
                if (remainder > 0)
                {
                    bar.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(remainder, GridUnitType.Star)
                    });
                }
                bar.Children.Add(new Border { Background = barBrush });
                var count = new TextBlock
                {
                    Text = series.TableOnlyCount.ToString(CultureInfo.InvariantCulture) + " 条",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(bar, 1);
                Grid.SetColumn(count, 2);
                row.Children.Add(label);
                row.Children.Add(bar);
                row.Children.Add(count);
                SeriesGapPanel.Children.Add(row);
            }
        }

        private void UpdateStatusText()
        {
            if (StatusText == null) return;
            string query = SearchBox == null ? "" : (SearchBox.Text ?? "").Trim();
            int issueCount = CountIssues();
            int tabIndex = ViewTabs == null ? 0 : ViewTabs.SelectedIndex;

            if (tabIndex == 3)
            {
                StatusText.Text = "仅写入活动模型逻辑管线。按 Ctrl 或 Shift 多选，空白单元格自动跳过。";
                StatusText.ToolTip = StatusText.Text;
                return;
            }
            if (tabIndex == 2)
            {
                if (comparison == null)
                {
                    StatusText.Text = !string.IsNullOrEmpty(scanError)
                        ? "读取失败：" + scanError
                        : "统计：尚未生成结果";
                    StatusText.ToolTip = StatusText.Text;
                    return;
                }
                PipeComparisonStatistics stats = PipeNumberComparisonStatistics.Build(comparison);
                string statsInfo = "统计：表格 "
                    + stats.TableCount.ToString(CultureInfo.InvariantCulture)
                    + " · 模型 " + stats.ModelCount.ToString(CultureInfo.InvariantCulture)
                    + " · 匹配 " + stats.BothCount.ToString(CultureInfo.InvariantCulture)
                    + " · 模型待补 " + stats.TableOnlyCount.ToString(CultureInfo.InvariantCulture)
                    + " · 模型多出 " + stats.ModelOnlyCount.ToString(CultureInfo.InvariantCulture)
                    + " · 匹配率 " + FormatPercent(stats.MatchRate);
                if (issueCount > 0)
                    statsInfo += " · 问题 " + issueCount.ToString(CultureInfo.InvariantCulture) + " 条";
                StatusText.Text = statsInfo;
                StatusText.ToolTip = statsInfo;
                return;
            }

            if (tabIndex == 1)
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
                int comparisonFilter = ComparisonFilterBox == null
                    ? 0
                    : ComparisonFilterBox.SelectedIndex;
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

        private static string FormatPercent(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatSigned(int value)
        {
            return (value > 0 ? "+" : "") + value.ToString(CultureInfo.InvariantCulture);
        }

        private static string ColumnLabel(PipeNumberTable table)
        {
            if (table == null || table.NumberColumnIndex < 0
                || table.NumberColumnIndex >= table.Headers.Count) return "未指定";
            string header = (table.Headers[table.NumberColumnIndex] ?? "").Trim();
            string label = header.Length == 0
                ? "第 " + (table.NumberColumnIndex + 1).ToString(CultureInfo.InvariantCulture) + " 列"
                : header;
            if (table.NumberColumnManual) label += "（人工指定）";
            return label;
        }

        private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid == null) return;
            copyMenuGrid = grid;
            DataGridRow row = ItemsControl.ContainerFromElement(grid,
                e.OriginalSource as DependencyObject) as DataGridRow;
            if (row == null) return;
            grid.SelectedItem = row.Item;
            row.IsSelected = true;
            row.Focus();
        }

        private void Grid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            copyMenuGrid = sender as DataGrid;
        }

        private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.C) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control) return;
            copyMenuGrid = sender as DataGrid;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                CopyVisibleNumbers();
            else
                CopyCurrentNumber();
            e.Handled = true;
        }

        private void CopyCurrentNumber_Click(object sender, RoutedEventArgs e)
        {
            CopyCurrentNumber();
        }

        private void CopyVisibleNumbers_Click(object sender, RoutedEventArgs e)
        {
            CopyVisibleNumbers();
        }

        private void CopyCurrentNumber()
        {
            if (copyMenuGrid == null || copyMenuGrid.SelectedItem == null)
            {
                SetStatus("请先选择一行。");
                return;
            }
            string number = NumberOf(copyMenuGrid.SelectedItem);
            if (string.IsNullOrEmpty(number))
            {
                SetStatus("当前行没有可复制的管线号。");
                return;
            }
            CopyToClipboard(number, "已复制管线号：" + number);
        }

        private void CopyVisibleNumbers()
        {
            if (copyMenuGrid == null) return;
            var numbers = new List<string>();
            foreach (object item in copyMenuGrid.Items)
            {
                string number = NumberOf(item);
                if (!string.IsNullOrEmpty(number)) numbers.Add(number);
            }
            if (numbers.Count == 0)
            {
                SetStatus("当前没有可复制的管线号。");
                return;
            }
            CopyToClipboard(string.Join(Environment.NewLine, numbers.ToArray()),
                "已复制可见管线号 " + numbers.Count.ToString(CultureInfo.InvariantCulture) + " 条。");
        }

        private void CopyToClipboard(string text, string successMessage)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                }
                catch (Exception ex)
                {
                    SetStatus("复制失败：" + ex.Message);
                    return;
                }
            }
            SetStatus(successMessage);
        }

        private static string NumberOf(object item)
        {
            var modelRow = item as PipeNumberRow;
            if (modelRow != null)
            {
                if (modelRow.IsUnnumbered) return null;
                return string.IsNullOrWhiteSpace(modelRow.Number) ? null : modelRow.Number.Trim();
            }
            var comparisonRow = item as PipeNumberComparisonRow;
            if (comparisonRow != null)
                return string.IsNullOrWhiteSpace(comparisonRow.Number)
                    ? null
                    : comparisonRow.Number.Trim();
            return null;
        }

        private void SetStatus(string text)
        {
            if (StatusText == null) return;
            StatusText.Text = text;
            StatusText.ToolTip = text;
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
