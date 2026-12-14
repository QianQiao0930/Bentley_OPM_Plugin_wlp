using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bentley.DgnPlatformNET;
using Bentley.MstnPlatformNET;

namespace SteelSectionProbe
{
    internal partial class NozzleTagPage : UserControl, IWorkspacePage, IWorkspaceBusyPage
    {
        private SteelSectionAddIn host;
        private DispatcherOperation pendingRead;
        private bool active;

        public string PageId => "nozzle-tag-refresh";
        public string PageTitle => "管嘴位号刷新";
        public string PageSubtitle => "查看所选设备和管嘴，按设备当前位号刷新";
        public FrameworkElement View => this;
        public bool IsBusy { get; private set; }

        internal NozzleTagPage()
        {
            InitializeComponent();
        }

        public void OnActivated()
        {
            if (active) return;
            active = true;
            host = SteelSectionAddIn.Instance;
            if (host != null)
            {
                host.SelectionChangedEvent += OnSelectionChanged;
                host.ModelChangedEvent += OnModelChanged;
                host.NewDesignFileEvent += OnDesignFileChanged;
            }
            TransactionManager.OnUndoRedoFinished += OnUndoRedoFinished;
            ReadSelection();
        }

        public void OnDeactivated()
        {
            if (!active) return;
            active = false;
            CancelPendingRead();
            if (host != null)
            {
                host.SelectionChangedEvent -= OnSelectionChanged;
                host.ModelChangedEvent -= OnModelChanged;
                host.NewDesignFileEvent -= OnDesignFileChanged;
                host = null;
            }
            TransactionManager.OnUndoRedoFinished -= OnUndoRedoFinished;
            EquipmentItems.ItemsSource = null;
            RefreshButton.IsEnabled = false;
        }

        public void OnWorkspaceClosing() { OnDeactivated(); }

        private void OnSelectionChanged(AddIn sender, AddIn.SelectionChangedEventArgs args) { QueueRead(); }
        private void OnModelChanged(AddIn sender, AddIn.ModelChangedEventArgs args) { QueueRead(); }
        private void OnDesignFileChanged(AddIn sender, AddIn.NewDesignFileEventArgs args) { QueueRead(); }
        private void OnUndoRedoFinished(object sender, EventArgs args) { QueueRead(); }

        private void QueueRead()
        {
            if (!active || IsBusy || pendingRead != null) return;
            // Read Bentley's selection after the native callback has returned.
            pendingRead = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                pendingRead = null;
                if (active && !IsBusy) ReadSelection();
            }));
        }

        private void CancelPendingRead()
        {
            pendingRead?.Abort();
            pendingRead = null;
        }

        private void ReadSelection_Click(object sender, RoutedEventArgs e)
        {
            if (!active || IsBusy) return;
            CancelPendingRead();
            bool success = ReadSelection();
            MainWindow.Current?.SetStatus(SelectionSummary.Text, !success);
        }

        private bool ReadSelection()
        {
            try
            {
                var selection = NozzleTagRefresh.ReadSelection();
                EquipmentItems.ItemsSource = selection.Equipment;
                SelectionSummary.Text = selection.Equipment.Count == 0
                    ? "请在模型中选择设备本体。"
                    : $"已选设备 {selection.Equipment.Count} 台 · 管嘴 {selection.NozzleCount} 个";
                RefreshButton.IsEnabled = selection.CanWrite && selection.NozzleCount > 0;
                RefreshButton.ToolTip = selection.NozzleCount > 0 && !selection.CanWrite
                    ? "刷新需要已设置位号的设备，以及独立模式下可编辑的模型。"
                    : null;
                return true;
            }
            catch (Exception error)
            {
                EquipmentItems.ItemsSource = null;
                RefreshButton.IsEnabled = false;
                RefreshButton.ToolTip = null;
                SelectionSummary.Text = error.Message;
                return false;
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (!active || IsBusy || !RefreshButton.IsEnabled) return;
            if (pendingRead != null)
            {
                CancelPendingRead();
                ReadSelection();
                MainWindow.Current?.SetStatus("所选设备已变化，请核对列表后再刷新。", false);
                return;
            }

            string message;
            bool failed = false;
            IsBusy = true;
            RefreshButton.IsEnabled = false;
            try { message = NozzleTagRefresh.RefreshSelected(); }
            catch (Exception error)
            {
                failed = true;
                message = "管嘴位号刷新失败：" + error.Message;
            }
            finally { IsBusy = false; }

            if (active && !ReadSelection() && !failed)
            {
                failed = true;
                message += " 列表读取失败：" + SelectionSummary.Text;
            }
            MainWindow.Current?.SetStatus(message, failed);
        }
    }
}
