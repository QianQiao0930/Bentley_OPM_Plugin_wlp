using System.Collections.Generic;
using Bentley.Building.Mechanical.ComponentLibrary.Common.DrawGeometry;
using Bentley.Building.Mechanical.ComponentLibrary.Valve;
using Bentley.Building.Mechanical.Components;

namespace SteelSectionProbe.LocalValves
{
    public sealed class CelDiaphragmValveComponent : DiaphragmValve
    {
        public override List<ElementHolder> Create3DElements()
        {
            string cellName = BMECObject.GetStringValue("SSP_VALVE_CELL_NAME");
            return string.IsNullOrWhiteSpace(cellName)
                ? base.Create3DElements()
                : ValveCelGeometry.CreateCentered(ValveCelGeometry.Diaphragm, cellName, Setup, () => mainLength - BMEndPrepHelper.GetEngagementLength(mainPort));
        }
    }
}
