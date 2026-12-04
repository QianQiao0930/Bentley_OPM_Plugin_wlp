using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Bentley.Building.Mechanical.ComponentLibrary.Fittings.Round;
using Bentley.Building.Mechanical.Components;
using Bentley.DgnPlatformNET;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET.InteropServices;
using SteelSectionProbe.WorkSetCel;

namespace SteelSectionProbe.LocalInstruments
{
    /// <summary>
    /// Component handler for localized instruments (压力变送器 etc.).
    /// Same contract as CelHandwheelComponent / CelValveActuatorComponent:
    /// stay parametric (no SetNonParametricElement), keep the inherited Setup and
    /// native placement behaviour, replace only the 3D body with a CEL cell.
    /// The cell, its orientation and (optionally) extra rotation come from EC properties,
    /// so one handler serves every instrument type and size.
    /// </summary>
    public sealed class CelInstrumentComponent : InstrumentGauge
    {
        private const string SharedLibrary = "LocalInstruments.cel";
        private const string PressureLibrary = "LocalPressureInstruments.cel";
        private const string TemperatureLibrary = "LocalTemperatureInstruments.cel";
        private static readonly WorkSetCelLibrary Pressure = new WorkSetCelLibrary(PressureLibrary, SharedLibrary);
        private static readonly WorkSetCelLibrary Temperature = new WorkSetCelLibrary(TemperatureLibrary, SharedLibrary);
        private static readonly WorkSetCelLibrary Gauge = new WorkSetCelLibrary(PressureLibrary, TemperatureLibrary, SharedLibrary);
        private static readonly WorkSetCelLibrary Shared = new WorkSetCelLibrary(SharedLibrary);

        public override List<ElementHolder> Create3DElements()
        {
            var trace = new StringBuilder();
            trace.AppendLine("Route=parametric InstrumentGauge.Create3DElements override; CellName from EC property CELL_NAME");
            try
            {
                string cellName = null;
                try { cellName = BMECObject.GetStringValue("CELL_NAME"); }
                catch { cellName = null; }

                // GAUGES 里没有绑单元的旧行 → 回落到原厂表盘几何，避免整类仪表失效。
                if (string.IsNullOrWhiteSpace(cellName))
                {
                    trace.AppendLine("CellName empty; falling back to stock InstrumentGauge geometry.");
                    return base.Create3DElements();
                }

                double rotX = ReadDegrees("CELL_ROT_X");
                double rotY = ReadDegrees("CELL_ROT_Y");
                double rotZ = ReadDegrees("CELL_ROT_Z");
                var instance = BMECObject.Instance;
                string className = instance.ClassDefinition.Name;
                trace.AppendLine("Instance=" + instance.InstanceId + "; Class=" + className +
                    "; Transform=" + BMECObject.Transform3d + "; CellName=" + cellName);
                trace.AppendLine("CellRotationDeg X=" + rotX + "; Y=" + rotY + "; Z=" + rotZ);

                string scaleTrace;
                var result = new List<ElementHolder> { LibraryFor(className).Clone(cellName, out scaleTrace) };
                trace.AppendLine(scaleTrace);

                if (rotX != 0 || rotY != 0 || rotZ != 0)
                {
                    var holder = result[0];
                    // 第二参数是 inverse：必须 false。
                    if (rotX != 0) holder.Transform(DTransform3d.FromRotationAroundLine(DPoint3d.Zero, DVector3d.UnitX, Angle.FromDegrees(rotX)), false);
                    if (rotY != 0) holder.Transform(DTransform3d.FromRotationAroundLine(DPoint3d.Zero, DVector3d.UnitY, Angle.FromDegrees(rotY)), false);
                    if (rotZ != 0) holder.Transform(DTransform3d.FromRotationAroundLine(DPoint3d.Zero, DVector3d.UnitZ, Angle.FromDegrees(rotZ)), false);
                    trace.AppendLine("CallbackResult=CEL geometry clone with cell rotation");
                }
                else
                {
                    trace.AppendLine("CallbackResult=CEL geometry clone; StockInstrumentGeometryCalled=false");
                }
                return result;
            }
            catch (Exception error)
            {
                trace.AppendLine("CallbackFailed=" + error);
                throw;
            }
            finally
            {
                InstrumentCelLog.Save("callback", trace.ToString());
            }
        }

        private static WorkSetCelLibrary LibraryFor(string className)
        {
            switch (className)
            {
                case "PRESSURE_GAUGE":
                    return Pressure;
                case "TEMPERATURE_GAUGE":
                case "BIMETAL_THERMOMETER":
                    return Temperature;
                case "GAUGE":
                    return Gauge;
                default:
                    return Shared;
            }
        }

        /// <summary>
        /// 属性用字符串存角度，避免 OPM 的主单位换算（double 属性会被单位规格影响）。
        /// </summary>
        private double ReadDegrees(string propertyName)
        {
            string raw;
            try { raw = BMECObject.GetStringValue(propertyName); }
            catch { return 0; }
            if (string.IsNullOrWhiteSpace(raw)) return 0;
            double value;
            return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
        }
    }

    internal static class InstrumentCelLog
    {
        internal static void Save(string stage, string text, string featureFolder = "LocalInstruments")
        {
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SteelSectionProbe", "logs", featureFolder);
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder,
                    DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + stage + "_" +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + ".log");
                File.WriteAllText(file, DateTimeOffset.Now.ToString("o") + "\r\n" + text, new UTF8Encoding(false));
            }
            catch
            {
                // 日志失败不得影响放置。
            }
        }
    }
}
