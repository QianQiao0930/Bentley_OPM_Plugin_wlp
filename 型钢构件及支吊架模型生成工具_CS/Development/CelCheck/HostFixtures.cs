using System;
using System.IO;
using System.Collections.Generic;
using Bentley.Building.Mechanical.Components;
using Bentley.GeometryNET;

namespace SteelSectionProbe
{
    class MainWindow
    {
        public static MainWindow Current => null;
        public void ShowHome() { }
        public void MinimizeFromHome() { }
        public void Close() { }
        public void BeginTitleDrag() { }
    }
    static class ProductInfo { public const string DisplayVersion = "test"; }
    static class SurfaceInstrumentPlacement
    {
        public const string CellField = "SSP_INSTRUMENT_CELL", LibraryName = "LocalSurfaceInstruments.cel";
    }
    static class CelLibraryReader
    {
        public static CelLibraryCatalog Read(string path)
        {
            var entry = new CelLibraryEntry(path, "DN50", "", true, false, 0,0,0, "mm", 1000);
            return new CelLibraryCatalog(path, new[] { entry }, 0);
        }
    }
    namespace WorkSetCel
    {
        class WorkSetCelLibrary
        {
            public static string Folder;
            public static string ResolveLibraryDirectory() => Folder;
            readonly string[] libraries;
            public WorkSetCelLibrary(params string[] names) { libraries = names; }
            public ElementHolder Clone(string name, out string trace, bool requireValidScale)
            {
                if (!requireValidScale || name != "DN50") throw new Exception("bad binding");
                trace = libraries[0];
                return new ElementHolder { Source = trace };
            }
        }
    }
    namespace LocalValves
    {
        static class ValveCellTranslation
        {
            public static ElementHolder CreateTranslated(ElementHolder h, double x, out bool replaced)
            {
                replaced = true;
                return new ElementHolder { Source = h.Source, X = x };
            }
        }
    }
}
namespace Bentley.MstnPlatformNET.InteropServices
{
    class Utilities
    {
        public static Utilities ComApp => null;
        public Utilities ActiveWorkspace => this;
        public bool IsConfigurationVariableDefined(string key) => false;
        public string ConfigurationVariableValue(string key, bool expand) => "";
    }
}
namespace Bentley.GeometryNET
{
    public struct DPoint3d { public static DPoint3d FromXYZ(double x,double y,double z) => new DPoint3d(); }
}
namespace Bentley.Building.Mechanical.Components
{
    public enum BMdGraphicsType { bmdGraphicsTypeEdge }
    public class ElementHolder : IDisposable
    {
        public string Source;
        public double X;
        public void SetGraphicsType(BMdGraphicsType type, bool inverse) { }
        public void Dispose() { }
    }
    public class Stock
    {
        public string Field, Value;
        public Stock BMECObject => this;
        public string GetStringValue(string key) { Field = key; return Value; }
        public virtual List<ElementHolder> Create3DElements() =>
            new List<ElementHolder> { new ElementHolder { Source = "native" } };
        protected List<ElementHolder> elements;
        protected double _mainLength, mainLength, runLength, Length, insulationThickness;
        protected object mainPort, runPort;
        public string Steps = "";
        protected void Setup() { _mainLength = 82; Steps += "setup "; }
        protected void AddCenterPoint(DPoint3d point) { Steps += "point "; }
        protected void AdjustGeometryForFemaleEndPreps(object port) { Steps += "adjust "; }
        protected void CreateEndPreps() { Steps += "ends "; }
        protected void CreateCenterLine() { Steps += "line "; }
        protected void LengthAdjustment() { Steps += "length "; }
    }
}
namespace Bentley.Building.Mechanical.ComponentLibrary
{
    namespace Valve { public class ReliefValve : Stock { } }
    namespace Fittings.Round { public class NipplePipe : Stock { } }
    namespace Common.DrawGeometry
    {
        public class BaseGeometry
        {
            public List<ElementHolder> CreateInsulation(double thickness) => null;
            public static void SetSymbologyForElementTypes(List<ElementHolder> items,int a,int b,int c,Stock obj) { }
        }
        public class PipeDraw : BaseGeometry { public PipeDraw(double l,object a,object b) { } }
        public class ValveDraw : BaseGeometry { public ValveDraw(object a,object b,double l,double r) { } }
    }
}
