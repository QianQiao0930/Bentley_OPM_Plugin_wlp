using System;
using System.Collections.Generic;
using System.Text;
using Bentley.Building.Mechanical.ComponentLibrary.Supports;
using Bentley.Building.Mechanical.Components;
using SteelSectionProbe.LocalInstruments;
using SteelSectionProbe.WorkSetCel;

namespace SteelSectionProbe
{
    public sealed class SurfaceInstrumentComponent : Supports
    {
        private static readonly WorkSetCelLibrary Library = new WorkSetCelLibrary(SurfaceInstrumentPlacement.LibraryName);

        // The native constructor may call Setup before the placement data is set.
        public override void Setup() { }

        public override List<ElementHolder> Create3DElements()
        {
            var trace = new StringBuilder();
            ElementHolder geometry = null;
            try
            {
                string cell = BMECObject.GetStringValue(SurfaceInstrumentPlacement.CellField);
                if (string.IsNullOrWhiteSpace(cell) || !SetPipeDiameter())
                    throw new InvalidOperationException("外贴式仪表缺少 CEL 绑定或无法初始化母管。");
                geometry = Library.Clone(cell, out string libraryTrace, requireValidScale: true);
                trace.AppendLine(libraryTrace);
                // CEL is authored in the pipe frame. Only the host transform
                // positions it in the model, so regenerating follows the pipe.
                var point = BMECObject.Transform3d.Translation;
                if (!BMECObject.SetDoubleValueFromUors("SUPPORT_POINT_X", point.X) ||
                    !BMECObject.SetDoubleValueFromUors("SUPPORT_POINT_Y", point.Y) ||
                    !BMECObject.SetDoubleValueFromUors("SUPPORT_POINT_Z", point.Z))
                    throw new InvalidOperationException("无法同步外贴式仪表的轴测图定位点。");
                trace.AppendLine("ISO point=" + point);
                return new List<ElementHolder> { geometry };
            }
            catch (Exception error)
            {
                geometry?.Dispose();
                trace.AppendLine(error.ToString());
                throw;
            }
            finally
            {
                InstrumentCelLog.Save("callback", trace.ToString(), "SurfaceInstruments");
            }
        }
    }
}
