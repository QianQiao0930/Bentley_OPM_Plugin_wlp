using System.Collections.Generic;
using Bentley.Building.Mechanical.ComponentLibrary.Common.DrawGeometry;
using Bentley.Building.Mechanical.ComponentLibrary.Fittings.Round;
using Bentley.Building.Mechanical.ComponentLibrary.Valve;
using Bentley.Building.Mechanical.Components;
using Bentley.GeometryNET;
using SteelSectionProbe.LocalValves;

namespace SteelSectionProbe.WorkSetCel
{
    // Only the solid is supplied by the cell. Native end preps, centerlines and
    // insulation use the same local coordinates and order as the stock classes.
    internal static class FittingCelBody
    {
        internal static ElementHolder Load(WorkSetCelLibrary library, string name, double offsetMm)
        {
            var body = library.Clone(name, out _, requireValidScale: true);
            if (offsetMm == 0) return body;
            using (body)
            {
                var translated = ValveCellTranslation.CreateTranslated(body, offsetMm, out _);
                translated.SetGraphicsType(BMdGraphicsType.bmdGraphicsTypeEdge, false);
                return translated;
            }
        }

        internal static void AddInsulation(List<ElementHolder> target, BaseGeometry draw, double thickness)
        {
            var insulation = draw.CreateInsulation(thickness);
            if (insulation != null) target.AddRange(insulation);
        }
    }

    public sealed class CelReliefValveComponent : ReliefValve
    {
        private static readonly WorkSetCelLibrary Library =
            new WorkSetCelLibrary(CelBinding.Relief.Libraries);

        public override List<ElementHolder> Create3DElements()
        {
            string name = BMECObject.GetStringValue(CelBinding.Relief.Field);
            if (string.IsNullOrWhiteSpace(name)) return base.Create3DElements();

            elements = new List<ElementHolder>();
            Setup();
            // Origin at the intersection of the two axes. Apply the native female
            // end adjustment once, after positioning the body in the valve frame.
            elements.Add(FittingCelBody.Load(Library, name, _mainLength));
            if (insulationThickness > 0.001)
                FittingCelBody.AddInsulation(elements, new ValveDraw(mainPort, runPort, mainLength, runLength), insulationThickness);
            AddCenterPoint(DPoint3d.FromXYZ(_mainLength, 0, 0));
            AdjustGeometryForFemaleEndPreps(mainPort);
            CreateEndPreps();
            CreateCenterLine();
            BaseGeometry.SetSymbologyForElementTypes(elements, 0, -1, 0, BMECObject);
            return elements;
        }
    }

    public sealed class CelNipplePipeComponent : NipplePipe
    {
        private static readonly WorkSetCelLibrary Library =
            new WorkSetCelLibrary(CelBinding.Nipple.Libraries);

        public override List<ElementHolder> Create3DElements()
        {
            string name = BMECObject.GetStringValue(CelBinding.Nipple.Field);
            if (string.IsNullOrWhiteSpace(name)) return base.Create3DElements();

            elements = new List<ElementHolder>();
            Setup();
            // The cell runs from the main end along +X for the full spec LENGTH.
            elements.Add(FittingCelBody.Load(Library, name, 0));
            if (insulationThickness > 0.001)
                FittingCelBody.AddInsulation(elements, new PipeDraw(Length, mainPort, runPort), insulationThickness);
            CreateCenterLine();
            AdjustGeometryForFemaleEndPreps(mainPort);
            CreateEndPreps();
            BaseGeometry.SetSymbologyForElementTypes(elements, 0, -1, 0, BMECObject);
            LengthAdjustment();
            return elements;
        }
    }
}
