using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SteelSectionProbe
{
    internal class MainWindow
    {
        public static MainWindow Current => null;
        public void SetStatus(string s, bool error) { }
        public void Close() { }
        public void ShowHome() { }
        public void MinimizeFromHome() { }
        public void BeginTitleDrag() { }
    }
    internal static class JointSpecGuard
    {
        public static readonly string Folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        public static bool Running, Installed;
        public static string Summary => Running ? "INSTR  ·  垫片 2 级  /  螺栓 1 级" : "仅影响启用后新建的法兰连接";
        public static string LastQuery => null;
        public static JointSpecCatalog Scan() => new JointSpecCatalog(Folder, Folder);
        public static void Apply(JointSpecSettings s,string root,bool enable)
        {
            var catalog = Scan();
            s.Validate(catalog.Names, enable);
            catalog.Save(s);
            Running = Installed = enable;
        }
        public static void Stop() { Running = Installed = false; }
    }
    internal static class Program
    {
        static void Check(bool ok,string name) { if(!ok) throw new Exception(name); }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        [STAThread] static void Main()
        {
            var root = JointSpecGuard.Folder;
            Directory.CreateDirectory(root);
            foreach(var name in new[]{"INSTR","A1B","A1E","A2B","A2E","A3B","A4E","B1B","C1A","INST2","VeryLongNameThatShouldTruncate"})
                File.WriteAllText(Path.Combine(root,name+".mdb"),"");
            File.WriteAllText(Path.Combine(root,"Example.mdb.bak"),"");
            var p = new JointSpecPage();
            NativePanelLayout.Apply(p);
            p.OnActivated();
            Check(p.InstrumentBox.Items.Count==11 && p.Rows.Items.Count==10 && !p.ApplyButton.IsEnabled,"scan");
            var a=(JointSpecRow)p.Rows.Items[0];
            var b=(JointSpecRow)p.Rows.Items[1];
            a.Pipe = true;
            a.Gasket = a.Bolt = true;
            b.Pipe = true; b.Gasket = true;
            Click(p.ApplyButton);
            var saved=JointSpecGuard.Scan().Load();
            Check(saved.Bolts.Length==1 && saved.Gaskets.Length==2 && JointSpecGuard.Running,"save");
            Check(saved.For(new[]{"GASKET"}).Contains("A1E") && !saved.For(new[]{"STUD_BOLT"}).Contains("A1E"),"split");
            Check(JointSpecRule.Choose("INST2",new[]{"GASKET"},saved.Gaskets,"A1B","INST2","WELD_NECK_FLANGE","GAUGE",true,"INST2")=="A1B","custom instrument");
            foreach(int dpi in new[]{96,120,144,192})
            foreach(int height in new[]{514,834})
            {
                var size=new Size(400,height);
                p.Measure(size);p.Arrange(new Rect(size));p.UpdateLayout();
                Check(p.Rows.ActualWidth>250 && p.ActualWidth<=400 && p.ApplyButton.TranslatePoint(new Point(0,p.ApplyButton.ActualHeight),p).Y<=height,"layout");
                var bitmap=new RenderTargetBitmap(400*dpi/96,height*dpi/96,dpi,dpi,PixelFormats.Pbgra32);
                bitmap.Render(p);
                if (dpi==96 && height==514)
                {
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
                    using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview.png"))) png.Save(stream);
                }
            }
            p.Search.Text="a1e";Check(p.Rows.Items.Count==1,"filter");
            p.OnDeactivated();Check(JointSpecGuard.Running,"background");p.OnActivated();
            p.InstrumentBox.SelectedItem="A1B";
            Check(!p.Rows.Items.Cast<JointSpecRow>().Any(r=>r.Name=="A1B"),"exclude instrument");
            Click(p.StopButton);Check(!JointSpecGuard.Running,"stop");
            Click(p.SaveButton);Check(JointSpecGuard.Scan().Load().Instrument=="A1B","re-save");
            p.OnWorkspaceClosing();
            Console.WriteLine("PASS scan, separate parts, custom instrument, save, state, filter, 8 layouts");
        }
    }
}
