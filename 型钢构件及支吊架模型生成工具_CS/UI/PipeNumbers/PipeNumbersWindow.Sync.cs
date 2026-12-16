using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace SteelSectionProbe.PipeNumbers
{
    internal partial class PipeNumbersWindow
    {
        private readonly Dictionary<ComboBox, string> mappings = new Dictionary<ComboBox, string>();
        private List<PipeSyncRow> preview;
        private string previewContext;

        private static readonly string DefaultBackupFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteelSectionProbe", "PipeSync");
        private static readonly string FolderSetting = Path.Combine(DefaultBackupFolder, "backup-folder.txt");

        private void LoadBackupFolder()
        {
            BackupPath.Text = DefaultBackupFolder;
            try
            {
                if (File.Exists(FolderSetting))
                {
                    string saved = File.ReadAllText(FolderSetting).Trim();
                    if (Path.IsPathRooted(saved) && Path.GetFullPath(saved) == saved) BackupPath.Text = saved;
                }
            }
            catch (Exception error)
            {
                MessageBox.Show("无法读取上次的备份目录，请核对当前路径。\n" + error.Message, "管线属性备份");
            }
        }

        private void ChooseBackup(object sender, RoutedEventArgs e)
        {
            using (var picker = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "选择管线属性原值备份目录",
                SelectedPath = BackupPath.Text,
                ShowNewFolderButton = true
            })
            {
                if (picker.ShowDialog(new FolderOwner(this)) != System.Windows.Forms.DialogResult.OK) return;
                BackupPath.Text = picker.SelectedPath;
                try
                {
                    Directory.CreateDirectory(DefaultBackupFolder);
                    File.WriteAllText(FolderSetting, BackupPath.Text);
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, "本次选择有效，但无法记住路径。\n" + error.Message, "管线属性备份");
                }
            }
        }

        private sealed class FolderOwner : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; }
            internal FolderOwner(Window window) { Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle; }
        }

        private void ResetSyncColumns()
        {
            MappingPanel.IsExpanded = true;
            mappings.Clear();
            SyncColumns.Children.Clear();
            PressureUnit.SelectedIndex = 0;
            WriteMode.SelectedIndex = 0;
            AddMapping("操作压力", "NORMAL_OPERATING_PRESSURE");
            AddMapping("操作温度", "NORMAL_OPERATING_TEMPERATURE");
            AddMapping("设计压力", "DESIGN_PRESSURE");
            AddMapping("设计温度", "NOMINAL_DESIGN_TEMPERATURE");
            AddMapping("试验压力", "TEST_PRESSURE");
            AddMapping("最大压力", "MAXIMUM_PRESSURE");
            AddMapping("起点", "FROM_COMPONENT");
            AddMapping("终点", "TO_COMPONENT");
            AddMapping("PID图号", "PID_DOC_NO");
            if (currentTable != null)
            {
                var units = mappings.Keys.Where(box => box.SelectedIndex > 0 && mappings[box].EndsWith("压力"))
                    .Select(box => PipeTableHeaders.SuggestedUnit(currentTable.Headers[box.SelectedIndex - 1]))
                    .Distinct().ToList();
                if (units.Count == 1 && units[0] != null)
                    PressureUnit.SelectedItem = PressureUnit.Items.Cast<ComboBoxItem>().First(item => (string)item.Content == units[0]);
            }
            InvalidateSync();
        }

        private void AddMapping(string name, string key)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 4) };
            string label = name == "起点" ? "起点 From" : name == "终点" ? "终点 To"
                : name == "PID图号" ? "P&ID 图号（只读）" : name;
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            var box = new ComboBox { Tag = key, ToolTip = name + " · " + key };
            box.Items.Add("不导入");
            if (currentTable != null)
            {
                for (int i = 0; i < currentTable.ColumnCount; i++)
                {
                    string header = currentTable.Headers[i];
                    string caption = PipeTableHeaders.Property(header) ?? header.Replace("\r", " ").Replace("\n", " ");
                    string sample = currentTable.Rows.Select(row => currentTable.Cell(row, i)).FirstOrDefault(v => v.Length > 0);
                    box.Items.Add(new ComboBoxItem { Content = PipeTableHeaders.Letter(i) + " · " + caption,
                        IsEnabled = i != currentTable.NumberColumnIndex, ToolTip = header + "\n示例：" + sample });
                }
            }
            int match = currentTable == null ? -1 : PipeTableHeaders.UniqueColumn(currentTable.Headers, name);
            box.SelectedIndex = match >= 0 && match != currentTable.NumberColumnIndex ? match + 1 : 0;
            box.IsEnabled = currentTable != null;
            box.SelectionChanged += SyncChanged;
            mappings.Add(box, name);
            panel.Children.Add(box);
            SyncColumns.Children.Add(panel);
        }

        private void SyncChanged(object sender, RoutedEventArgs e) => InvalidateSync();

        private void InvalidateSync()
        {
            if (SyncInfo == null) return;
            preview = null;
            SyncGrid.ItemsSource = null;
            ReferenceNotice.Visibility = Visibility.Collapsed;
            MappingPanel.Header = "表格列映射";
            ExportSyncButton.IsEnabled = ApplySelected.IsEnabled = ApplyAll.IsEnabled = false;
            SyncInfo.Text = currentTable == null ? "请先在上方载入管线表。"
                : (currentTable.FirstDataRow > 0 ? $"第 {currentTable.FirstDataRow} 行起 · " : "")
                    + $"已选 {mappings.Keys.Count(box => box.SelectedIndex > 0)} 项。核对列与单位后检查差异，温度须为 ℃。";
        }

        private void PreviewSync(object sender, RoutedEventArgs e)
        {
            InvalidateSync();
            if (currentTable == null) return;
            try
            {
                var fields = new List<PipeSyncField>();
                foreach (var box in mappings.Keys.Where(b => b.SelectedIndex > 0))
                {
                    string key = (string)box.Tag;
                    bool pressure = key.EndsWith("PRESSURE", StringComparison.Ordinal);
                    string unit = pressure ? (string)((ComboBoxItem)PressureUnit.SelectedItem).Content
                        : key.EndsWith("TEMPERATURE", StringComparison.Ordinal) ? "℃" : "—";
                    string name = mappings[box];
                    var field = new PipeSyncField(name, key, pressure, box.SelectedIndex - 1, unit);
                    field.Validate(currentTable.Headers[field.Column]);
                    fields.Add(field);
                }
                if (fields.Count == 0) throw new InvalidOperationException("请先指定要同步的属性列。");
                previewContext = OpenPlantPipeSync.Context();
                var rows = PipeSyncPlan.BuildPreview(currentTable, fields, OpenPlantPipeSync.Read(fields),
                    (PipeWriteMode)WriteMode.SelectedIndex, out int skipped);
                ShowSyncPreview(rows, fields.Count, skipped);
            }
            catch (Exception error) { SyncInfo.Text = "检查失败。" + error.Message; }
        }

        private void ShowSyncPreview(List<PipeSyncRow> rows, int fieldCount, int skipped)
        {
            preview = rows;
            var view = new ListCollectionView(rows);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PipeSyncRow.GroupKey)));
            SyncGrid.ItemsSource = view;
            MappingPanel.Header = $"表格列映射 · 已选 {fieldCount} 项";
            if (ActualHeight < 670) MappingPanel.IsExpanded = false;
            int pending = rows.Count(r => r.Allowed);
            int lines = rows.Select(r => r.GroupKey).Where(key => key.Length > 0).Distinct().Count();
            ExportSyncButton.IsEnabled = rows.Count > 0;
            ApplySelected.IsEnabled = ApplyAll.IsEnabled = pending > 0;
            SyncInfo.Text = $"{lines} 条管线 · {rows.Count} 项属性 · 待写入 {pending} 项（覆盖已有值 {rows.Count(r => r.Allowed && r.HasOriginal)} 项）";
            ReferenceNotice.Text = $"已跳过 {skipped} 条管线。参考及被引用管线不可修改，请打开参考文件本身进行操作。";
            ReferenceNotice.Visibility = skipped > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // A group can be taller than the viewport. Keep its single number in the visible part.
        private readonly HashSet<Border> numberCells = new HashSet<Border>();

        private void NumberCellLoaded(object sender, RoutedEventArgs e)
        {
            var cell = (Border)sender;
            numberCells.Add(cell);
            PositionNumber(cell);
        }

        private void NumberCellUnloaded(object sender, RoutedEventArgs e) => numberCells.Remove((Border)sender);
        private void NumberCellResized(object sender, SizeChangedEventArgs e) => PositionNumber((Border)sender);

        private void SyncScrolled(object sender, ScrollChangedEventArgs e)
        {
            foreach (var cell in numberCells) PositionNumber(cell);
        }

        private static void PositionNumber(Border cell)
        {
            DependencyObject ancestor = cell;
            while (ancestor != null && !(ancestor is ScrollContentPresenter))
                ancestor = VisualTreeHelper.GetParent(ancestor);
            if (!(ancestor is ScrollContentPresenter viewport) || !(cell.Child is TextBlock text)) return;
            double y = cell.TranslatePoint(new Point(), viewport).Y;
            double top = Math.Max(0, -y);
            double bottom = Math.Min(cell.ActualHeight, viewport.ActualHeight - y);
            if (bottom <= top) return;
            double limit = Math.Max(0, (cell.ActualHeight - text.ActualHeight) / 2);
            double offset = (top + bottom - cell.ActualHeight) / 2;
            double translation = Math.Max(-limit, Math.Min(limit, offset));
            if (text.RenderTransform is TranslateTransform transform && !transform.IsFrozen)
                transform.Y = translation;
            else text.RenderTransform = new TranslateTransform(0, translation);
        }

        private void WriteDetails(string file, IEnumerable<PipeSyncRow> rows)
        {
            var data = new List<object[]> {
                new object[] { "管线号", "属性", "模型原值", "拟写入值", "模型单位", "表格原值", "表格单位",
                    "状态", "实例 ID", "字段", "来源", "工作表", "表头", "活动模型", "预览导出时间" }
            };
            string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            foreach (var row in rows)
                data.Add(new object[] { row.Number, row.Property, row.OldValue, row.NextValue, row.Unit, row.Input,
                    row.Field.Unit, row.Status, row.Id, row.Field.Key, currentTable.FilePath, currentTable.SheetName,
                    currentTable.Headers[row.Field.Column], previewContext, time });
            SupportStatisticsExporter.WriteWorkbook(file, new List<KeyValuePair<string, List<object[]>>> {
                new KeyValuePair<string, List<object[]>>("管线属性", data) });
        }

        private void ExportSync(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog { FileName = "管线属性明细.xlsx", Filter = "Excel 工作簿|*.xlsx" };
            if (preview == null || dialog.ShowDialog(this) != true) return;
            try
            {
                if (string.Equals(dialog.FileName, currentTable.FilePath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请另存为新文件，避免覆盖原管线表。");
                WriteDetails(dialog.FileName, preview);
                SyncInfo.Text = "已导出 " + dialog.FileName;
            }
            catch (Exception error) { SyncInfo.Text = "导出失败。" + error.Message; }
        }

        private string BackupOriginals(List<PipeSyncRow> rows)
        {
            string folder = BackupPath.Text;
            if (folder == DefaultBackupFolder) Directory.CreateDirectory(folder);
            if (!Directory.Exists(folder)) throw new IOException("目录不可用：" + folder);
            string file = Path.Combine(folder, "原值_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".xlsx");
            // Publish the finished workbook without replacing any previous backup.
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                WriteDetails(temp, rows);
                File.Move(temp, file);
                return file;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private void ApplySync(object sender, RoutedEventArgs e)
        {
            if (preview == null) return;
            var chosen = sender == ApplyAll ? preview : SyncGrid.SelectedItems.Cast<PipeSyncRow>().ToList();
            var rows = chosen.Where(r => r.Allowed).ToList();
            if (rows.Count == 0) { SyncInfo.Text = "请选中待补充或待更新的行。"; return; }
            string message = $"将修改 {rows.Select(r => r.Id).Distinct().Count()} 条逻辑管线的 {rows.Count} 项属性，"
                + $"其中覆盖已有值 {rows.Count(r => r.HasOriginal)} 项。\n"
                + string.Join("\n", rows.GroupBy(r => r.Field).Select(g => $"{g.Key.Name}  {g.Count()} 项，表格单位 {g.Key.Unit}"))
                + "\n\n" + previewContext + "\n写入模式：" + ((ComboBoxItem)WriteMode.SelectedItem).Content
                + "\n原值备份目录：" + BackupPath.Text + "\n确认继续？";
            if (MessageBox.Show(this, message, "确认写入活动模型", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            string backup;
            try { backup = BackupOriginals(rows); }
            catch (Exception error)
            {
                SyncInfo.Text = "备份失败，未写入模型。请核对目录后重试。" + error.Message;
                return;
            }
            try
            {
                OpenPlantPipeSync.Apply(previewContext, rows);
            }
            catch (Exception error)
            {
                InvalidateSync();
                SyncInfo.Text = "写入未完成。" + error.Message + "\n原值备份 " + backup;
                return;
            }
            foreach (var row in rows) row.Status = "已回读核对";
            SyncGrid.Items.Refresh();
            ApplySelected.IsEnabled = ApplyAll.IsEnabled = false;
            SyncInfo.Text = $"已写入并回读 {rows.Count} 项。再次写入前请重新检查。原值备份 {backup}";
        }
    }
}
