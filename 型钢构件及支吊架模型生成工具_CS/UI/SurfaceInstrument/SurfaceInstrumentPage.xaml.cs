using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bentley.GeometryNET;
using Com = Bentley.Interop.MicroStationDGN;

namespace SteelSectionProbe
{
    internal partial class SurfaceInstrumentPage : UserControl, IWorkspacePage
    {
        private PipeClampSelection selection;
        private readonly List<Com.TransientElementContainer> previews = new List<Com.TransientElementContainer>();
        private bool active;
        private bool picking;
        private bool sliding;
        private double offsetMm;
        private int pickRevision;

        public string PageId => "surface-instrument";
        public string PageTitle => "外贴式仪表";
        public string PageSubtitle => "沿管安装并标注仪表位号";
        public FrameworkElement View => this;

        internal SurfaceInstrumentPage()
        {
            InitializeComponent();
        }

        public void OnActivated()
        {
            active = true;
            PipeClampLocateTool.Picked += Picked;
            PipeClampLocateTool.Ended += PickEnded;
            AxisSlideTool.Locked += SlideLocked;
            AxisSlideTool.Ended += SlideEnded;
            Reload();
        }

        public void OnDeactivated()
        {
            active = false;
            StopPicking();
            PipeClampLocateTool.Picked -= Picked;
            PipeClampLocateTool.Ended -= PickEnded;
            AxisSlideTool.Locked -= SlideLocked;
            AxisSlideTool.Ended -= SlideEnded;
        }

        public void OnWorkspaceClosing() { if (active) OnDeactivated(); else ClearPreviews(); }

        private void Reload_Click(object sender, RoutedEventArgs e) => Reload();

        private void Reload()
        {
            string previous = (CellCombo.SelectedItem as CelLibraryEntry)?.Name;
            CellCombo.ItemsSource = null;
            try
            {
                string path = SurfaceInstrumentPlacement.LibraryPath();
                if (!File.Exists(path))
                    throw new FileNotFoundException("当前工作集缺少外贴式仪表单元库：" + path);
                var catalog = CelLibraryReader.Read(path);
                CellCombo.ItemsSource = catalog.Entries;
                CellCombo.SelectedItem = catalog.Entries.FirstOrDefault(entry => entry.Name == previous)
                    ?? catalog.Entries.FirstOrDefault();
                StatusText.Text = selection == null ? "选择与母管外径匹配的单元，填写位号并点选安装位置。" : "单元库已刷新，请更新预览。";
            }
            catch (Exception error) { StatusText.Text = error.Message; }
        }

        private void Pick_Click(object sender, RoutedEventArgs e)
        {
            pickRevision++;
            try
            {
                PipeClampLocateTool.Begin();
                picking = true;
                StatusText.Text = "在活动模型的原生直管上点选安装位置，右键取消。";
            }
            catch (Exception error) { StatusText.Text = error.Message; }
        }

        private void Picked(LocatedElement located)
        {
            int revision = ++pickRevision;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!active || !picking || revision != pickRevision) return;
                try
                {
                    var source = PipeClampReader.Read(located.ModelRef, located.ElementId,
                        located.ClickX, located.ClickY, located.ClickZ);
                    if (!NativePipeSupportSource.Eligible(source) || !source.NominalMm.HasValue)
                        throw new InvalidOperationException("请选择活动模型中有公称直径的原生直管。");
                    selection = source;
                    OffsetBox.Text = "0";
                    PipeText.Text = source.PipeNumber + "  DN" + source.NominalMm +
                        (source.OutsideMm.HasValue ? "  外径 " + source.OutsideMm + " mm" : "");
                    ShowPreview();
                }
                catch (Exception error) { StatusText.Text = error.Message; }
            }), DispatcherPriority.Background);
        }

        private void PickEnded()
        {
            picking = false;
            pickRevision++;
            selection = null;
            PipeText.Text = "尚未选定母管";
            OffsetBox.Text = "0";
            PositionText.Text = "基点：尚未点取。";
            InvalidatePreview();
            StatusText.Text = "已结束点取。";
            ClearPreviews();
        }

        private void StopPicking()
        {
            if (sliding)
            {
                sliding = false;
                AxisSlideTool.End();
            }
            SetSlideControls(true);
            if (picking && PipeClampLocateTool.IsActive) PipeClampLocateTool.End();
            else PickEnded();
        }

        private void ClearPreviews()
        {
            for (int i = previews.Count - 1; i >= 0; i--)
            {
                try
                {
                    previews[i].Reset();
                    previews.RemoveAt(i);
                }
                catch (Exception error) { StatusText.Text = "预览清理失败，可再次取消。" + error.Message; }
            }
        }

        private void PreviewInput_Changed(object sender, RoutedEventArgs e)
        {
            if (selection != null) InvalidatePreview();
        }

        private void InvalidatePreview()
        {
            PlaceButton.IsEnabled = false;
            SlideButton.IsEnabled = false;
            OffsetBox.IsEnabled = selection != null && !sliding;
            ApplyOffsetButton.IsEnabled = selection != null && !sliding;
            UpdateButton.IsEnabled = selection != null && !sliding;
            PreviewUpdateHint.Set(UpdateButton, selection != null && !sliding);
        }

        private void ShowPreview()
        {
            InvalidatePreview();
            double candidate = ReadNumber(OffsetBox.Text, "请输入有效的沿轴偏移（mm）。");
            var cell = SurfaceInstrumentPlacement.CreatePreviewCell(selection, CellCombo.SelectedItem as CelLibraryEntry, ReadAngle(), candidate);
            if (!ReplaceDisplay(cell)) return;
            offsetMm = candidate;
            var point = SurfaceInstrumentPlacement.CenterAt(selection, offsetMm);
            PositionText.Text = $"基点：X={point[0]:0.###}，Y={point[1]:0.###}，Z={point[2]:0.###} mm";
            PreviewUpdateHint.Set(UpdateButton, false);
            PlaceButton.IsEnabled = true;
            SlideButton.IsEnabled = true;
            StatusText.Text = "核对预览后确认放置，或沿轴调整位置。";
        }

        private bool ReplaceDisplay(Com.CellElement cell)
        {
            if (previews.Count > 1)
            {
                ClearPreviews();
                if (previews.Count > 1) return false;
            }
            var replacement = SurfaceInstrumentPlacement.Display(cell);
            ClearPreviews();
            previews.Add(replacement);
            return previews.Count == 1;
        }

        private double ReadAngle() => ReadNumber(AngleBox.Text, "请输入有效的绕管角度。");

        private static double ReadNumber(string text, string error)
        {
            if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) &&
                !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ||
                !CelLibraryReader.IsFinite(value)) throw new InvalidOperationException(error);
            return value;
        }

        private void Update_Click(object sender, RoutedEventArgs e)
        {
            try { ShowPreview(); }
            catch (Exception error) { StatusText.Text = error.Message; }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e) => StopPicking();

        private void Slide_Click(object sender, RoutedEventArgs e)
        {
            if (!SlideButton.IsEnabled || sliding) return;
            try
            {
                var source = selection;
                var cell = SurfaceInstrumentPlacement.CreatePreviewCell(source, CellCombo.SelectedItem as CelLibraryEntry, ReadAngle(), offsetMm);
                var shown = SurfaceInstrumentPlacement.ToUor(source, SurfaceInstrumentPlacement.CenterAt(source, offsetMm));
                double units = SurfaceInstrumentPlacement.UorPerMaster();
                if (picking)
                {
                    PipeClampLocateTool.RetireForHandoff();
                    picking = false;
                }
                pickRevision++;
                sliding = true;
                SetSlideControls(false);
                InvalidatePreview();
                AxisSlideTool.BeginWithDisplay(shown,
                    SurfaceInstrumentPlacement.ToUor(source, SurfaceInstrumentPlacement.Start(source)),
                    SurfaceInstrumentPlacement.ToUor(source, SurfaceInstrumentPlacement.End(source)), point =>
                    {
                        if (!sliding) return;
                        if (point.X == shown.X && point.Y == shown.Y && point.Z == shown.Z && previews.Count == 1) return;
                        var delta = new Com.Point3d { X = (point.X - shown.X) / units,
                            Y = (point.Y - shown.Y) / units, Z = (point.Z - shown.Z) / units };
                        cell.Move(ref delta);
                        shown = point;
                        if (!ReplaceDisplay(cell)) throw new InvalidOperationException("请结束点取后重试。");
                        PositionText.Text = $"沿轴偏移：{SurfaceInstrumentPlacement.OffsetAt(source, point):0.###} mm";
                    });
                StatusText.Text = "移动鼠标或在 AccuDraw 的 X 输入位移，左键锁定，右键恢复。";
            }
            catch (Exception error)
            {
                sliding = false;
                SetSlideControls(true);
                Update_Click(sender, e);
                StatusText.Text = error.Message;
            }
        }

        private void SlideLocked(DPoint3d point)
        {
            if (sliding) QueueSlideResult(SurfaceInstrumentPlacement.OffsetAt(selection, point));
        }

        private void SlideEnded()
        {
            if (sliding) QueueSlideResult(null);
        }

        private void QueueSlideResult(double? lockedOffset)
        {
            sliding = false;
            int revision = pickRevision;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!active || revision != pickRevision || selection == null) return;
                SetSlideControls(true);
                OffsetBox.Text = (lockedOffset ?? offsetMm).ToString("R", CultureInfo.InvariantCulture);
                try
                {
                    ShowPreview();
                    if (PlaceButton.IsEnabled && !lockedOffset.HasValue) StatusText.Text = "已取消滑动，恢复原位置。";
                }
                catch (Exception error) { StatusText.Text = error.Message; }
            }), DispatcherPriority.Background);
        }

        private void SetSlideControls(bool enabled)
        {
            PickButton.IsEnabled = enabled;
            InstrumentInputs.IsEnabled = enabled;
            OffsetBox.IsEnabled = enabled && selection != null;
        }

        private void Place_Click(object sender, RoutedEventArgs e)
        {
            if (!PlaceButton.IsEnabled) return;
            try
            {
                string elapsed = WriteDuration.Measure(() => SurfaceInstrumentPlacement.Create(selection, TagBox.Text.Trim(),
                    (CellCombo.SelectedItem as CelLibraryEntry)?.Name, ReadAngle(), offsetMm));
                StopPicking();
                if (previews.Count == 0) StatusText.Text = "已放置外贴式仪表，用时 " + elapsed + "。";
            }
            catch (Exception error) { StatusText.Text = error.Message; }
        }
    }
}
