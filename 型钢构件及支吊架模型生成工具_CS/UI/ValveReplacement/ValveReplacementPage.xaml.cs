using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bentley.MstnPlatformNET.InteropServices;

namespace SteelSectionProbe
{
    internal partial class ValveReplacementPage : UserControl, IWorkspacePage
    {
        private const string WorkSetRootVariable = "_USTN_WORKSETROOT";
        private readonly DispatcherTimer refreshTimer;

        public string PageId => "valve-replacement";
        public string PageTitle => "阀门替换";
        public string PageSubtitle => "原生放置 · CEL 外形 · 加载状态";
        public FrameworkElement View => this;

        internal ValveReplacementPage()
        {
            InitializeComponent();
            refreshTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            refreshTimer.Tick += (sender, args) => RefreshLoadStatus();
            IsVisibleChanged += (sender, args) =>
            {
                if (!IsVisible) refreshTimer.Stop();
                else if (IsLoaded) RefreshAndStart();
            };
            Loaded += (sender, args) => RefreshAndStart();
            Unloaded += (sender, args) => refreshTimer.Stop();
        }

        public void OnActivated()
        {
            RefreshAndStart();
        }

        public void OnDeactivated() => refreshTimer.Stop();
        public void OnWorkspaceClosing() => refreshTimer.Stop();

        private void RefreshAndStart()
        {
            if (!IsVisible) return;
            RefreshLoadStatus();
            refreshTimer.Start();
        }

        private void RefreshLoadStatus()
        {
            var assembly = typeof(ValveReplacementPage).Assembly;
            string loadedVersion = ProductInfo.DisplayVersion;
            string loadedPath = assembly.Location;
            string workSetPath = null;
            string workSetVersion = "无法读取";
            string status;
            try
            {
                var workspace = Utilities.ComApp?.ActiveWorkspace;
                var root = workspace != null && workspace.IsConfigurationVariableDefined(WorkSetRootVariable)
                    ? workspace.ConfigurationVariableValue(WorkSetRootVariable, true)?.Trim()
                    : null;
                if (string.IsNullOrWhiteSpace(root))
                {
                    status = "已加载插件，当前未取得活动工作集路径。";
                }
                else
                {
                    workSetPath = Path.GetFullPath(Path.Combine(root, "UsersPlugins", assembly.GetName().Name + ".dll"));
                    if (!File.Exists(workSetPath))
                    {
                        workSetVersion = "未找到 DLL";
                        status = "当前工作集的 UsersPlugins 中未找到插件。";
                    }
                    else
                    {
                        string diskVersion = FileVersionInfo.GetVersionInfo(workSetPath).ProductVersion;
                        workSetVersion = string.IsNullOrWhiteSpace(diskVersion) ? "无版本信息" : "V" + diskVersion.Trim();
                        if (!string.Equals(Path.GetFullPath(loadedPath), workSetPath, StringComparison.OrdinalIgnoreCase))
                            status = "当前插件从其他路径加载，请核对自动加载配置。";
                        else if (!string.Equals(loadedVersion, workSetVersion, StringComparison.OrdinalIgnoreCase))
                            status = "已加载版本与工作集文件不一致，请重启 OpenPlant。";
                        else
                            status = "已加载当前工作集版本，路径和版本一致。";
                    }
                }
            }
            catch (Exception ex)
            {
                status = "无法核验工作集插件。" + ex.Message;
            }

            LoadedVersionText.Text = "当前已加载 " + loadedVersion;
            WorkSetVersionText.Text = "工作集 DLL " + workSetVersion;
            LoadStatusText.Text = status;
            string paths = "实际加载路径\n" + loadedPath + "\n\n工作集路径\n" + (workSetPath ?? "无法读取");
            if (PathsText.Text != paths) PathsText.Text = paths;
        }
    }
}
