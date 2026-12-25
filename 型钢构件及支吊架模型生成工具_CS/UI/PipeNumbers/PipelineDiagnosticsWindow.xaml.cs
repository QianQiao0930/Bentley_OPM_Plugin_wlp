using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bentley.ECObjects.Instance;
using Bentley.OpenPlant.Modeler.Api;
using Microsoft.Win32;

namespace SteelSectionProbe.PipeNumbers
{
    internal partial class PipeNumbersWindow
    {
        private void Diagnose_Click(object sender, RoutedEventArgs e)
        {
            new PipelineDiagnosticsWindow { Owner = this }.ShowDialog();
        }
    }

    internal partial class PipelineDiagnosticsWindow : Window
    {
        private readonly Dictionary<int, IECInstance> targets = new Dictionary<int, IECInstance>();
        private List<PipelineDiagnostic> rows = new List<PipelineDiagnostic>();
        private string context;
        private IECInstance highlighted;

        internal PipelineDiagnosticsWindow() { InitializeComponent(); }

        private void Scan(object sender, EventArgs e)
        {
            ClearHighlight();
            targets.Clear();
            rows.Clear();
            Rows.ItemsSource = null;
            try
            {
                context = OpenPlantPipeSync.Context();
                rows = OpenPlantPipeNumberScanner.Diagnose(targets);
                Filter(null, null);
                Info.Text = "双击定位首个关联组件。红色表示 GUID 键重复。导出包含全部记录，包括参考来源。";
            }
            catch (Exception ex)
            {
                Summary.Text = "扫描失败";
                Info.Text = ex.Message;
            }
        }

        private void Filter(object sender, RoutedEventArgs e)
        {
            if (Rows == null || Query == null || Issues == null) return;
            string query = Query.Text.Trim();
            var visible = rows.Where(r => (Issues.IsChecked != true || r.Issue)
                && (query.Length == 0 || r.Matches(query))).OrderByDescending(r => r.Collision)
                .ThenByDescending(r => r.Issue).ThenBy(r => r.GuidText, StringComparer.Ordinal).ToList();
            Rows.ItemsSource = visible;
            Summary.Text = $"共 {rows.Count} 条记录    GUID 重复 {rows.Count(r => r.Collision)} 条" +
                $"    GUID 空或不可用 {rows.Count(r => string.IsNullOrWhiteSpace(r.GuidText))} 条" +
                $"    异常 {rows.Count(r => r.Issue)} 条    当前显示 {visible.Count} 条";
        }

        private void ClearHighlight()
        {
            if (highlighted == null) return;
            try { BMECApi.Instance.ViewComponent(highlighted, false, false, false); }
            catch (Exception ex) { Info.Text = ex.Message; }
            highlighted = null;
        }

        protected override void OnClosed(EventArgs e)
        {
            ClearHighlight();
            targets.Clear();
            base.OnClosed(e);
        }

        private void Locate(object sender, MouseButtonEventArgs e)
        {
            try
            {
                var row = (PipelineDiagnostic)((DataGridRow)sender).Item;
                ClearHighlight();
                if (context != OpenPlantPipeSync.Context()) throw new InvalidOperationException("模型已切换，请重新扫描。");
                if (!targets.TryGetValue(row.Index, out var component))
                    throw new InvalidOperationException("未读取到可定位的关联组件。");
                highlighted = component;
                BMECApi.Instance.ViewComponent(highlighted, true, true, false);
                Info.Text = "已请求定位首个组件，可移动窗口查看模型。";
            }
            catch (Exception ex) { Info.Text = ex.Message; }
        }

        private void Export(object sender, RoutedEventArgs e)
        {
            if (rows.Count == 0) { Info.Text = "没有可导出的记录。"; return; }
            var dialog = new SaveFileDialog { FileName = "管线诊断_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"),
                DefaultExt = ".csv", Filter = "CSV 文件|*.csv" };
            try
            {
                if (dialog.ShowDialog(this) != true) return;
                if (!string.Equals(Path.GetExtension(dialog.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请使用 .csv 扩展名。");
                File.WriteAllText(dialog.FileName, PipelineDiagnostic.Report(rows, context), new UTF8Encoding(true));
                Info.Text = "已导出 " + dialog.FileName;
            }
            catch (Exception ex) { Info.Text = ex.Message; }
        }
    }
}
