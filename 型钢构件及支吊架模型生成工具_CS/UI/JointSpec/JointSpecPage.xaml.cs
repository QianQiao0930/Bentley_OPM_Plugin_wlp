using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SteelSectionProbe
{
    internal sealed class JointSpecRow : INotifyPropertyChanged
    {
        public string Name { get; }
        private bool pipe, gasket, bolt;
        public bool Pipe
        {
            get => pipe;
            set
            {
                if (pipe == value) return;
                pipe = value;
                if (!pipe) { Gasket = false; Bolt = false; }
                Changed(nameof(Pipe));
            }
        }
        public bool Gasket { get => gasket; set { if (gasket != value) { gasket = pipe && value; Changed(nameof(Gasket)); } } }
        public bool Bolt { get => bolt; set { if (bolt != value) { bolt = pipe && value; Changed(nameof(Bolt)); } } }
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string key) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(key));
        internal JointSpecRow(string name, JointSpecSettings s)
        {
            Name = name;
            pipe = JointSpecSettings.Has(s.Pipes, name);
            gasket = pipe && JointSpecSettings.Has(s.Gaskets, name);
            bolt = pipe && JointSpecSettings.Has(s.Bolts, name);
        }
    }

    internal partial class JointSpecPage : UserControl, IWorkspacePage
    {
        public string PageId => "joint-spec";
        public string PageTitle => "仪表法兰配件选库";
        public string PageSubtitle => "按管道等级选取新建连接的垫片和螺栓";
        public FrameworkElement View => this;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private JointSpecCatalog catalog;
        private List<JointSpecRow> rows = new List<JointSpecRow>();
        private bool loading, dirty;
        private string scanError;
        private string Instrument => InstrumentBox.SelectedItem as string;

        internal JointSpecPage()
        {
            InitializeComponent();
            timer.Tick += (s, e) => UpdateState();
        }

        public void OnActivated() { Refresh(); timer.Start(); }
        public void OnDeactivated() => timer.Stop();
        public void OnWorkspaceClosing() => timer.Stop();
        private static void Status(string text, bool error = false) => MainWindow.Current?.SetStatus(text, error);
        private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

        private void Refresh()
        {
            loading = true;
            try
            {
                var next = JointSpecGuard.Scan();
                scanError = null;
                bool keep = catalog != null && dirty && JointSpecRule.Same(next.Root, catalog.Root);
                var saved = keep ? Snapshot() : next.Load();
                catalog = next;
                dirty = keep;
                rows = catalog.Names.Select(n => new JointSpecRow(n, saved)).ToList();
                foreach (var row in rows) row.PropertyChanged += Edited;
                InstrumentBox.ItemsSource = catalog.Names;
                InstrumentBox.SelectedItem = saved.Instrument;
                InstrumentBox.ToolTip = catalog.Root;
                Search.Clear();
                OnlyPipe.IsChecked = false;
                Status("已读取 " + rows.Count + " 个等级库，悬停仪表等级可查看目录。");
            }
            catch (Exception ex)
            {
                catalog = null;
                scanError = ex.Message;
                InstrumentBox.ItemsSource = null;
                rows.Clear();
                Status("读取等级库失败：" + ex.Message, true);
            }
            finally { loading = false; Filter(); UpdateState(); }
        }
        private void Edited(object sender, PropertyChangedEventArgs e)
        {
            if (loading) return;
            dirty = true;
            if (e.PropertyName == nameof(JointSpecRow.Pipe) && OnlyPipe.IsChecked == true) Filter();
            UpdateState();
        }
        private void Instrument_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loading || catalog == null) return;
            var row = rows.FirstOrDefault(r => r.Name == Instrument);
            if (row != null) row.Pipe = false;
            dirty = true;
            Filter();
            UpdateState();
        }
        private void Filter_Changed(object sender, RoutedEventArgs e) { if (!loading && Rows != null) Filter(); }
        private void Filter()
        {
            var visible = rows.Where(r => r.Name != Instrument && (OnlyPipe.IsChecked != true || r.Pipe)
                && r.Name.IndexOf(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            Rows.ItemsSource = visible;
            Empty.Visibility = visible.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        private JointSpecSettings Snapshot() => new JointSpecSettings
        {
            Instrument = Instrument,
            Pipes = rows.Where(r => r.Pipe).Select(r => r.Name).ToArray(),
            Gaskets = rows.Where(r => r.Gasket).Select(r => r.Name).ToArray(),
            Bolts = rows.Where(r => r.Bolt).Select(r => r.Name).ToArray()
        };
        private void UpdateState()
        {
            try
            {
                bool running = JointSpecGuard.Running;
                State.Text = (running ? "●  已开启" : JointSpecGuard.Installed ? "●  已暂停" : "●  未开启")
                    + (dirty ? "   ·   有未应用的更改" : "");
                State.Foreground = running ? Brushes.SeaGreen : JointSpecGuard.Installed ? Brushes.DarkGoldenrod : Brushes.SlateGray;
                Detail.Text = scanError ?? JointSpecGuard.Summary;
                Detail.ToolTip = JointSpecGuard.LastQuery;
                Count.Text = rows.Count + " 个等级  ·  管道 " + rows.Count(r => r.Pipe);
                StopButton.IsEnabled = JointSpecGuard.Installed;
                ApplyButton.Content = running ? "保存并应用" : "保存并启用";
                ApplyButton.IsEnabled = catalog != null && Instrument != null && rows.Any(r => r.Gasket || r.Bolt);
                SaveButton.IsEnabled = catalog != null && Instrument != null && !JointSpecGuard.Installed;
            }
            catch (Exception ex) { State.Text = "状态不可用"; Detail.Text = ex.Message; StopButton.IsEnabled = true; }
        }
        private void Apply_Click(object sender, RoutedEventArgs e) => Save(true);
        private void Save_Click(object sender, RoutedEventArgs e) => Save(false);
        private void Save(bool enable)
        {
            try
            {
                JointSpecGuard.Apply(Snapshot(), catalog.Root, enable);
                dirty = false;
                Status(enable ? "已启用。离开页面后仍会处理当前模型的新连接。" : "已保存设置，当前未启用。");
            }
            catch (Exception ex) { Status(ex.Message, true); }
            UpdateState();
        }
        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            try { JointSpecGuard.Stop(); Status("已停用，后续连接按 OPM 原设置选库。"); }
            catch (Exception ex) { Status(ex.Message, true); }
            UpdateState();
        }
    }
}
