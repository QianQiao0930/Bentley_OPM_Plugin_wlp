using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bentley.DgnPlatformNET;
using Bentley.MstnPlatformNET;

namespace Bentley.MstnPlatformNET
{
    internal class AddIn
    {
        internal class SelectionChangedEventArgs : EventArgs { }
        internal class ModelChangedEventArgs : EventArgs { }
        internal class NewDesignFileEventArgs : EventArgs { }

        internal event Action<AddIn, SelectionChangedEventArgs> SelectionChangedEvent;
        internal event Action<AddIn, ModelChangedEventArgs> ModelChangedEvent;
        internal event Action<AddIn, NewDesignFileEventArgs> NewDesignFileEvent;
        internal void ChangeSelection() => SelectionChangedEvent?.Invoke(this, new SelectionChangedEventArgs());
        internal void ChangeModel() => ModelChangedEvent?.Invoke(this, new ModelChangedEventArgs());
        internal void ChangeFile() => NewDesignFileEvent?.Invoke(this, new NewDesignFileEventArgs());
    }
}

namespace SteelSectionProbe
{
    internal sealed class SteelSectionAddIn : AddIn
    {
        internal static readonly SteelSectionAddIn Instance = new SteelSectionAddIn();
    }

    internal static class NozzleTagRefresh
    {
        internal static NozzleTagSelection Selection;
        internal static int Reads, Refreshes;
        internal static Func<string> OnRefresh;

        internal static NozzleTagSelection ReadSelection()
        {
            Reads++;
            return Selection;
        }

        internal static string RefreshSelected()
        {
            Refreshes++;
            return OnRefresh();
        }
    }

    internal static class NozzleTagUiChecks
    {
        internal static NozzleTagPage Run(Action<bool, string> check)
        {
            var page = new NozzleTagPage();
            var button = (Button)page.FindName("RefreshButton");
            var summary = (TextBlock)page.FindName("SelectionSummary");
            var list = (ItemsControl)page.FindName("EquipmentItems");
            var host = SteelSectionAddIn.Instance;
            const string device = "4008-PQE-MP-0001-ABL03";
            const string stale = "4008-PQE-MP-0002";

            NozzleTagRefresh.Selection = new NozzleTagSelection();
            page.OnActivated();
            check(!button.IsEnabled && list.Items.Count == 0, "无设备选择时禁用管嘴刷新");
            NozzleTagRefresh.Selection = Sample(device, stale, 2);
            host.ChangeSelection();
            host.ChangeSelection();
            int reads = NozzleTagRefresh.Reads;
            Drain(page);
            check(NozzleTagRefresh.Reads == reads + 1, "同批选择变化合并读取");
            check(button.IsEnabled && summary.Text.Contains("2 个"), "已选设备与管嘴数量");
            var item = (EquipmentNozzleTags)list.Items[0];
            check(item.Tag == device && item.Nozzles[0].Number == "N1" && item.Nozzles[0].Tag == stale + "-N1",
                "设备位号、短编号和当前完整位号可同时显示");

            NozzleTagRefresh.Selection = Sample(device, stale, 2);
            host.ChangeSelection();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(NozzleTagRefresh.Refreshes == 0, "选择变化后先回读再允许操作");
            NozzleTagRefresh.OnRefresh = () =>
            {
                check(page.IsBusy && !button.IsEnabled, "提交期间按钮禁用");
                NozzleTagRefresh.Selection = Sample(device, device, 2);
                return "已更新 2 个";
            };
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(NozzleTagRefresh.Refreshes == 1 && ((EquipmentNozzleTags)list.Items[0]).Nozzles[0].Tag == device + "-N1",
                "按钮调用刷新并回读结果");
            check(!MainWindow.Current.Error && MainWindow.Current.Status == "已更新 2 个", "刷新结果进入公共状态栏");

            NozzleTagRefresh.Selection = Sample(device, device, 0);
            TransactionManager.RaiseUndo();
            Drain(page);
            check(!button.IsEnabled && list.Items.Count == 1, "零管嘴仍显示设备位号");
            NozzleTagRefresh.Selection = Sample(device, device, 2);
            NozzleTagRefresh.Selection.CanWrite = false;
            host.ChangeModel();
            Drain(page);
            check(!button.IsEnabled && list.Items.Count == 1, "只读模型可查看，禁用写入");

            host.ChangeFile();
            reads = NozzleTagRefresh.Reads;
            page.OnDeactivated();
            host.ChangeSelection();
            Drain(page);
            check(NozzleTagRefresh.Reads == reads && list.Items.Count == 0, "离开时中止排队读取并释放宿主事件");

            NozzleTagRefresh.Selection = Sample(device, device, 20);
            NozzleTagRefresh.Selection.Equipment.Add(new EquipmentNozzleTags("4008-PQE-MP-0001-ABL04"));
            page.OnActivated();
            check(list.Items.Count == 2 && summary.Text.Contains("20 个"), "多台设备按设备分组");
            return page;
        }

        private static NozzleTagSelection Sample(string device, string nozzlePrefix, int count)
        {
            var result = new NozzleTagSelection { CanWrite = true, NozzleCount = count };
            var equipment = new EquipmentNozzleTags(device);
            for (int i = 1; i <= count; i++)
                equipment.Nozzles.Add(new NozzleTagItem("N" + i, nozzlePrefix + "-N" + i));
            result.Equipment.Add(equipment);
            return result;
        }

        private static void Drain(DispatcherObject element)
        {
            element.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }
}
