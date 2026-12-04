using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Bentley.Building.Mechanical.ComponentLibrary.Common.DrawGeometry;
using Bentley.Building.Mechanical.ComponentLibrary.Valve;
using Bentley.Building.Mechanical.Components;
using SteelSectionProbe.LocalInstruments;
using SteelSectionProbe.WorkSetCel;

namespace SteelSectionProbe.LocalValves
{
    /// <summary>
    /// Replaces butterfly-valve geometry while inheriting the native valve setup and ports.
    /// </summary>
    public sealed class CelButterflyValveComponent : ButterflyValve
    {
        public override List<ElementHolder> Create3DElements()
        {
            string cellName = BMECObject.GetStringValue("SSP_VALVE_CELL_NAME");
            return string.IsNullOrWhiteSpace(cellName)
                ? base.Create3DElements()
                : ValveCelGeometry.CreateCentered(ValveCelGeometry.Butterfly, cellName, Setup, () => mainLength - BMEndPrepHelper.GetEngagementLength(mainPort));
        }
    }

    internal static class ValveCelGeometry
    {
        private const string SharedLibrary = "LocalValves.cel";
        internal static readonly WorkSetCelLibrary Ball = new WorkSetCelLibrary("LocalBallValves.cel", SharedLibrary);
        internal static readonly WorkSetCelLibrary Butterfly = new WorkSetCelLibrary("LocalButterflyValves.cel", SharedLibrary);
        internal static readonly WorkSetCelLibrary Gate = new WorkSetCelLibrary("LocalGateValves.cel", SharedLibrary);
        internal static readonly WorkSetCelLibrary Diaphragm = new WorkSetCelLibrary("LocalDiaphragmValves.cel", SharedLibrary);
        internal static readonly WorkSetCelLibrary Check = new WorkSetCelLibrary("LocalCheckValves.cel", SharedLibrary);

        internal static List<ElementHolder> CreateCentered(WorkSetCelLibrary library, string cellName, Action setup,
            Func<double> getCenterFromMainMm)
        {
            var trace = new StringBuilder();
            trace.AppendLine("CellName=" + cellName);
            try
            {
                // Follow the stock callback's initialization order before reading ports.
                trace.AppendLine("Stage=NativeSetup");
                setup();
                double centerFromMainMm = getCenterFromMainMm();
                trace.AppendLine("CenterFromMainMm=" + centerFromMainMm.ToString("R", CultureInfo.InvariantCulture));
                return Create(library, cellName, centerFromMainMm, trace);
            }
            catch (Exception error)
            {
                trace.AppendLine("CallbackFailed=" + error);
                throw;
            }
            finally
            {
                InstrumentCelLog.Save("callback", trace.ToString(), "LocalValves");
            }
        }

        private static List<ElementHolder> Create(WorkSetCelLibrary library, string cellName, double offsetXMillimeters,
            StringBuilder trace)
        {
            try
            {
                trace?.AppendLine("Stage=CloneCell");
                var geometry = library.Clone(cellName, out string cloneTrace, requireValidScale: true);
                trace?.AppendLine(cloneTrace);
                if (offsetXMillimeters != 0)
                {
                    // Pass the offset in the same units as the native valve's
                    // local placement points. The host applies model units.
                    trace?.AppendLine("OffsetXMm=" + offsetXMillimeters.ToString("R", CultureInfo.InvariantCulture));
                    try
                    {
                        var translated = ValveCellTranslation.CreateTranslated(geometry, offsetXMillimeters, out bool replaced);
                        geometry.Dispose();
                        geometry = translated;
                        trace?.AppendLine("TranslationDescriptorReplaced=" + replaced);
                    }
                    catch (Exception error)
                    {
                        trace?.AppendLine("TranslationFailed; returning unshifted CEL: " + error);
                    }
                }
                trace?.AppendLine("CallbackResult=CEL geometry");
                return new List<ElementHolder> { geometry };
            }
            catch (Exception error)
            {
                throw new InvalidOperationException("无法生成阀门 CEL 单元“" + cellName + "”。" + error.Message, error);
            }
        }
    }
}
