using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Bentley.Building.Mechanical.Components;
using Bentley.DgnPlatformNET;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET;
using Bentley.MstnPlatformNET.InteropServices;
using Com = Bentley.Interop.MicroStationDGN;

namespace SteelSectionProbe.LocalInstruments
{
    /// <summary>
    /// CEL geometry source for localized instruments (pressure transmitter first).
    /// Mirrors OpenPlant/ValveActuator/ActuatorCelGraphics but additionally rescales the
    /// cloned cell from the library's units to the active model's units: GetCellElement
    /// returns raw library UOR, so an un-rescaled clone shows up far too small/large.
    /// </summary>
    internal static class InstrumentCelLibrary
    {
        private const string LibraryName = "LocalInstruments.cel";
        private const string WorkSetStandardsVariable = "_USTN_WORKSETSTANDARDS";

        private sealed class Template
        {
            internal DgnFile File;
            internal DgnModel Model;
            internal string FileName, LibraryPath, CellName;
            internal ElementHolder Holder;
        }

        private static readonly List<Template> templates = new List<Template>();
        private static readonly Dictionary<string, double> sourceUorPerMetreCache =
            new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        internal static unsafe ElementHolder Clone(string cellName, out string trace)
        {
            RequireContext();
            if (string.IsNullOrWhiteSpace(cellName))
                throw new InvalidOperationException("仪表实例缺少 CELL_NAME 属性，无法确定单元。");

            string cell = cellName.Trim();
            string path = ResolveLibraryPath();
            var model = Session.Instance.GetActiveDgnModel();
            var file = Session.Instance.GetActiveDgnFile();
            ElementHolder template = null;

            foreach (var item in templates)
                if (ReferenceEquals(item.File, file) && ReferenceEquals(item.Model, model)
                    && item.FileName == file.GetFileName()
                    && item.LibraryPath == path && item.CellName == cell)
                { template = item.Holder; break; }

            if (template == null)
            {
                if (templates.Count >= 32)
                    throw new InvalidOperationException("仪表 CEL 已缓存 32 个模型/单元组合，请正常退出 OPM 后重开。");
                using (var app = new BMApplication())
                {
                    var descriptor = app.GetCellElement(path, cell);
                    if (descriptor == null)
                        throw new InvalidOperationException("无法读取单元 " + cell + " 的原生几何（" + path + "）。");
                    template = new ElementHolder(descriptor);
                    template.SetGraphicsType(BMdGraphicsType.bmdGraphicsTypeEdge, false);
                    templates.Add(new Template
                    {
                        File = file, Model = model, FileName = file.GetFileName(),
                        LibraryPath = path, CellName = cell, Holder = template
                    });
                }
            }

            var clone = template.Clone() as ElementHolder;
            if (clone == null) throw new InvalidOperationException("仪表 CEL 原生几何克隆失败：" + cell);

            double scale = 1.0;
            string scaleTrace;
            try
            {
                scale = ComputeScaleToActiveModel(path, cell, out scaleTrace);
                // 第二个参数是 inverse，必须传 false：之前传 true 把放大做成了缩小。
                if (Math.Abs(scale - 1.0) > 1e-9)
                    clone.Transform(DTransform3d.Scale(scale), false);
            }
            catch (Exception error)
            {
                scaleTrace = "ScaleFailed=" + error.Message + "; applied 1.0";
            }

            trace = "Cell=" + cell + "; Library=" + path + "; Scale=" +
                    scale.ToString("R", CultureInfo.InvariantCulture) + "; " + scaleTrace +
                    "; TargetUorPerMeter=" + model.GetModelInfo().UorPerMeter.ToString("R", CultureInfo.InvariantCulture);
            return clone;
        }

        /// <summary>
        /// GetCellElement returns coordinates in the library's own UOR. Convert them to the
        /// active model by comparing UOR-per-metre on both sides (master unit included).
        /// </summary>
        private static double ComputeScaleToActiveModel(string libraryPath, string cellName, out string trace)
        {
            var app = Utilities.ComApp;
            if (app == null || !app.HasActiveModelReference)
                throw new InvalidOperationException("无法连接 OPM 图形接口。");

            var active = app.ActiveModelReference;
            double targetUorPerMaster = active.UORsPerMasterUnit;
            string targetLabel = active.get_MasterUnit().Label;
            double targetUorPerMetre = targetUorPerMaster / MetresPerMasterUnit(targetLabel);

            double sourceUorPerMetre;
            string sourceKey = libraryPath + "|" + cellName;
            string sourceTrace;
            double cached;
            if (sourceUorPerMetreCache.TryGetValue(sourceKey, out cached))
            {
                sourceUorPerMetre = cached;
                sourceTrace = "cached";
            }
            else
            {
                double sourceUorPerMaster;
                string sourceLabel;
                ReadLibraryUnit(libraryPath, cellName, out sourceUorPerMaster, out sourceLabel);
                sourceUorPerMetre = sourceUorPerMaster / MetresPerMasterUnit(sourceLabel);
                sourceUorPerMetreCache[sourceKey] = sourceUorPerMetre;
                sourceTrace = "UorPerMaster=" + sourceUorPerMaster.ToString("R", CultureInfo.InvariantCulture) +
                              "; MasterUnit=" + sourceLabel;
            }

            trace = sourceTrace + "; TargetMasterUnit=" + targetLabel +
                    "; TargetUorPerMaster=" + targetUorPerMaster.ToString("R", CultureInfo.InvariantCulture) +
                    "; SourceUorPerMetre=" + sourceUorPerMetre.ToString("R", CultureInfo.InvariantCulture) +
                    "; TargetUorPerMetre=" + targetUorPerMetre.ToString("R", CultureInfo.InvariantCulture);
            return targetUorPerMetre / sourceUorPerMetre;
        }

        private static void ReadLibraryUnit(string libraryPath, string cellName,
            out double uorPerMaster, out string masterLabel)
        {
            var app = Utilities.ComApp;
            Com.DesignFile library = null;
            bool owns = false;
            try
            {
                if (app.HasActiveDesignFile && SamePath(app.ActiveDesignFile.FullName, libraryPath))
                    library = app.ActiveDesignFile;
                else
                {
                    library = app.OpenDesignFileForProgram(libraryPath, true);
                    owns = true;
                }
                if (library == null) throw new InvalidOperationException("无法以只读方式打开单元库。");
                foreach (Com.ModelReference model in library.Models)
                {
                    if (!string.Equals(model.Name, cellName, StringComparison.OrdinalIgnoreCase)) continue;
                    uorPerMaster = model.UORsPerMasterUnit;
                    masterLabel = model.get_MasterUnit().Label;
                    if (!(uorPerMaster > 0)) throw new InvalidOperationException("单元源库单位无效。");
                    return;
                }
                throw new InvalidOperationException("单元库中找不到单元 " + cellName + "。");
            }
            finally
            {
                if (owns && library != null)
                {
                    try { library.Close(); } catch { }
                }
            }
        }

        private static bool SamePath(string left, string right)
        {
            try { return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        private static double MetresPerMasterUnit(string label)
        {
            switch ((label ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "m": case "meter": case "metre": return 1.0;
                case "mm": case "millimeter": case "millimetre": return 0.001;
                case "cm": case "centimeter": case "centimetre": return 0.01;
                case "km": return 1000.0;
                case "in": case "inch": case "英寸": return 0.0254;
                case "ft": case "foot": case "feet": case "英尺": return 0.3048;
                case "usft": return 0.3048006096012192;
                case "yd": return 0.9144;
                case "毫米": return 0.001;
                case "米": return 1.0;
                case "厘米": return 0.01;
                default:
                    throw new InvalidOperationException("无法识别主单位“" + label + "”，未做缩放。");
            }
        }

        private static string ResolveLibraryPath()
        {
            var workspace = Utilities.ComApp?.ActiveWorkspace;
            string standards = workspace != null && workspace.IsConfigurationVariableDefined(WorkSetStandardsVariable)
                ? workspace.ConfigurationVariableValue(WorkSetStandardsVariable, true)?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(standards) || !Path.IsPathRooted(standards))
                throw new InvalidOperationException("无法定位当前工作集的 Standards 目录，请检查 OPM 配置变量 " +
                    WorkSetStandardsVariable + "。");

            string path = Path.GetFullPath(Path.Combine(standards, "OpenPlant", "Modeler", "Cell", LibraryName));
            if (!File.Exists(path))
                throw new FileNotFoundException("当前工作集缺少仪表单元库：" + path, path);
            return path;
        }

        internal static void RequireContext()
        {
            var model = Session.Instance.GetActiveDgnModel();
            if (!Utilities.IsMicroStationMainThread || model == null || !model.Is3d)
                throw new InvalidOperationException("仪表 CEL 几何回调只能在 OPM 主线程的活动三维模型中执行。");
        }
    }
}
