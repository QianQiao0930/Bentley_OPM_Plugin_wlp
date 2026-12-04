using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Bentley.ECObjects.Instance;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET.InteropServices;
using Bentley.OpenPlant.Modeler.Api;
using SteelSectionProbe.WorkSetCel;
using Com = Bentley.Interop.MicroStationDGN;

namespace SteelSectionProbe
{
    internal static class SurfaceInstrumentPlacement
    {
        internal const string ClassName = "SSP_SURFACE_INSTRUMENT";
        internal const string LibraryName = "LocalSurfaceInstruments.cel";
        internal const string TagField = "SSP_INSTRUMENT_TAG";
        internal const string CellField = "SSP_INSTRUMENT_CELL";

        internal static string LibraryPath()
        {
            return Path.Combine(WorkSetCelLibrary.ResolveLibraryDirectory(), LibraryName);
        }

        internal static double[] CenterAt(PipeClampSelection selection, double offsetMm) => AxisPlacementCalculator.Shift(
            selection.ProjectedCenter(), Start(selection), End(selection), offsetMm, true);

        internal static double OffsetAt(PipeClampSelection selection, DPoint3d point)
        {
            double scale = selection.SourceUorPerMm;
            return AxisPlacementCalculator.Offset(selection.ProjectedCenter(),
                new[] { point.X / scale, point.Y / scale, point.Z / scale }, Start(selection), End(selection));
        }

        internal static double[] Start(PipeClampSelection selection) => new[] { selection.StartX, selection.StartY, selection.StartZ };
        internal static double[] End(PipeClampSelection selection) => new[] { selection.EndX, selection.EndY, selection.EndZ };
        internal static DPoint3d ToUor(PipeClampSelection selection, double[] point) => new DPoint3d(
            point[0] * selection.SourceUorPerMm, point[1] * selection.SourceUorPerMm, point[2] * selection.SourceUorPerMm);

        internal static Com.CellElement CreatePreviewCell(PipeClampSelection selection, CelLibraryEntry entry, double angleDegrees, double offsetMm)
        {
            if (entry == null || !CelLibraryReader.SamePath(entry.LibraryPath, LibraryPath()))
                throw new InvalidOperationException("请选择当前工作集的外形单元。");
            var center = CenterAt(selection, offsetMm);
            NativePipeSupportSource.Resolve(selection, center, checked((int)Math.Round(selection.NominalMm.Value)));
            var placement = PlacementTransform(selection, center, angleDegrees);
            var matrix = placement.Matrix;
            return CelLibraryGeometry.Create(entry, placement.Translation, new Com.Matrix3d
            {
                RowX = ToComPoint(matrix.RowX),
                RowY = ToComPoint(matrix.RowY),
                RowZ = ToComPoint(matrix.RowZ)
            });
        }

        internal static Com.TransientElementContainer Display(Com.CellElement cell)
        {
            return Utilities.ComApp.CreateTransientElementContainer1(cell,
                Com.MsdTransientFlags.Overlay | Com.MsdTransientFlags.DontIncludeInFit,
                Com.MsdViewMask.AllViews, Com.MsdDrawingMode.Normal)
                ?? throw new InvalidOperationException("无法显示外贴式仪表预览。");
        }

        internal static double UorPerMaster() => Utilities.ComApp.ActiveModelReference.UORsPerMasterUnit;

        internal static void Create(PipeClampSelection selection, string tag, string cellName, double angleDegrees, double offsetMm)
        {
            if (!NativePipeSupportSource.Eligible(selection) || !selection.NominalMm.HasValue)
                throw new InvalidOperationException("请选择活动模型中有公称直径的原生直管。");
            if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(cellName))
                throw new InvalidOperationException("请填写仪表位号并选择外形单元。");
            int dn = checked((int)Math.Round(selection.NominalMm.Value));
            double[] center = CenterAt(selection, offsetMm);
            var parent = NativePipeSupportSource.Resolve(selection, center, dn);
            var placement = PlacementTransform(selection, center, angleDegrees);
            var instance = BMECInstanceManager.Instance.CreateECInstance(ClassName, true);
            if (instance == null)
                throw new InvalidOperationException("当前工作集尚未安装外贴式仪表 Schema。");

            WriteText(instance, TagField, tag);
            WriteText(instance, CellField, cellName);
            WriteText(instance, "DESCRIPTION", "Surface instrument " + tag);
            WriteText(instance, "DEVICE_TYPE_CODE", "SSPSI");
            WriteText(instance, "SPECIFICATION", parent["SPECIFICATION"].StringValue ?? "");
            var nominal = instance.ClassDefinition.Properties(true).FirstOrDefault(p => p.Name == "NOMINAL_DIAMETER");
            if (nominal == null)
                throw new InvalidOperationException("当前工作集缺少附件的 NOMINAL_DIAMETER 属性。");
            if (string.Equals(nominal.Type.Name, "string", StringComparison.OrdinalIgnoreCase))
                instance["NOMINAL_DIAMETER"].StringValue = dn.ToString(CultureInfo.InvariantCulture);
            else
                instance["NOMINAL_DIAMETER"].DoubleValue = parent["NOMINAL_DIAMETER"].DoubleValue;

            NativeSupportLog.Run(log => NativePipeSupportWriter.Create(instance, parent, placement, center, null,
                (_, __) => { }, () => { }, log, placed =>
                {
                    if (placed.Instance.ClassDefinition.Name != ClassName ||
                        placed.Instance[TagField].StringValue != tag || placed.Instance[CellField].StringValue != cellName)
                        throw new InvalidOperationException("外贴式仪表位号或外形绑定未保存。");
                }, parametric: true));
        }

        private static DTransform3d PlacementTransform(PipeClampSelection selection, double[] center, double angleDegrees)
        {
            NativeSupportData.Finite(angleDegrees);
            var origin = ToUor(selection, center);
            var axis = new DVector3d(selection.AxisX, selection.AxisY, selection.AxisZ);
            NativePipeSupportSource.Frame(origin, axis, out DTransform3d frame, out _);
            var rotation = DTransform3d.FromRotationAroundLine(DPoint3d.Zero, DVector3d.UnitX, Angle.FromDegrees(angleDegrees));
            return DTransform3d.Multiply(frame, rotation);
        }

        private static Com.Point3d ToComPoint(DVector3d vector)
        {
            return new Com.Point3d { X = vector.X, Y = vector.Y, Z = vector.Z };
        }

        private static void WriteText(IECInstance instance, string property, string value)
        {
            NativeSupportData.RequireProperty(instance, property);
            instance[property].StringValue = value;
        }
    }
}
