using System;
using System.Collections.Generic;
using SteelSectionProbe.WorkSetCel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SteelSectionProbe
{
    internal partial class ValveReplacementPage : UserControl, IWorkspacePage
    {

        public string PageId => "valve-replacement";
        public string PageTitle => "管件阀门外形管理";
        public string PageSubtitle => "原生放置 · CEL 外形 · 加载状态";
        public FrameworkElement View => this;

        internal ValveReplacementPage()
        {
            InitializeComponent();
            Parts.ItemsSource = CelBinding.All;
            Parts.SelectedIndex = 0;
            IsVisibleChanged += (sender, args) => { if (IsVisible && IsLoaded) RefreshPart(); };
            Loaded += (sender, args) => { if (IsVisible) RefreshPart(); };
        }

        public void OnActivated() => RefreshPart();
        public void OnDeactivated() { }
        public void OnWorkspaceClosing() { }

        private void PartChanged(object sender, SelectionChangedEventArgs e) => RefreshPart();

        private void RefreshPart()
        {
            var part = Parts.SelectedItem as CelBinding;
            if (part == null) return;
            BindingInfo.Text = part.Field;
            OriginInfo.Text = part.Guide;
            LibraryInfo.Text = string.Join(" → ", part.Libraries);
            ClearCells();
            ReadStatus.Text = "选择构件后，读取当前工作集的三维单元。";
        }

        private void ClearCells()
        {
            Cells.ItemsSource = null;
            CellResults.Visibility = Visibility.Collapsed;
            CopyStatus.Text = "";
        }

        private void ReadCells(object sender, RoutedEventArgs e)
        {
            ClearCells();
            var part = (CelBinding)Parts.SelectedItem;
            try
            {
                string directory = WorkSetCelLibrary.ResolveLibraryDirectory();
                var found = new List<CelLibraryEntry>();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var missing = new List<string>();
                foreach (string file in part.Libraries)
                {
                    string path = Path.Combine(directory, file);
                    if (!File.Exists(path)) { missing.Add(file); continue; }
                    foreach (var cell in CelLibraryReader.Read(path).Entries)
                        if (cell.Is3D && !cell.IsPointCell && names.Add(cell.Name)) found.Add(cell);
                }
                found.Sort((a,b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
                ReadStatus.Text = "可选三维单元 " + found.Count + " 个" +
                    (missing.Count == 0 ? "" : "。未找到 " + string.Join("、", missing));
                if (found.Count == 0) { ReadStatus.Text += "\n" + directory; return; }
                Cells.ItemsSource = found;
                Cells.SelectedIndex = 0;
                CellResults.Visibility = Visibility.Visible;
            }
            catch (Exception error) { ReadStatus.Text = "读取失败。" + error.Message; }
        }

        private void CellChanged(object sender, SelectionChangedEventArgs e)
        {
            var cell = Cells.SelectedItem as CelLibraryEntry;
            CellSource.Text = cell == null ? "" : Path.GetFileName(cell.LibraryPath) + " · " + cell.UnitText;
            CellSource.ToolTip = cell?.LibraryPath;
            CopyStatus.Text = "";
        }

        private void CopyValue(object sender, RoutedEventArgs e)
        {
            string text = sender == CopyField ? BindingInfo.Text : (Cells.SelectedItem as CelLibraryEntry)?.Name;
            if (string.IsNullOrWhiteSpace(text)) return;
            try { Clipboard.SetText(text); CopyStatus.Text = "已复制 " + text; }
            catch (Exception error) { CopyStatus.Text = "复制失败。" + error.Message; }
        }
    }
}
