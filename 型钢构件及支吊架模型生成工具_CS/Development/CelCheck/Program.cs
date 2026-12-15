using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using SteelSectionProbe.WorkSetCel;

namespace SteelSectionProbe
{
    static class Program
    {
        static void Check(bool pass, string what)
        {
            if (!pass) throw new InvalidOperationException(what);
        }

        [STAThread] static void Main()
        {
            var relief = new CelReliefValveComponent();
            var nipple = new CelNipplePipeComponent { Value = " " };
            Check(relief.Create3DElements()[0].Source == "native" && relief.Steps == "", "unbound relief");
            Check(nipple.Create3DElements()[0].Source == "native" && nipple.Steps == "", "unbound nipple");
            relief.Value = nipple.Value = "DN50";
            var valve = relief.Create3DElements()[0];
            var pipe = nipple.Create3DElements()[0];
            Check(valve.Source == "LocalReliefValves.cel" && valve.X == 82 && relief.Field == "SSP_VALVE_CELL_NAME", "valve origin");
            Check(pipe.Source == "LocalPipeNipples.cel" && pipe.X == 0 && nipple.Field == "SSP_CELL_NAME", "pipe origin");
            Check(relief.Steps == "setup point adjust ends line " && nipple.Steps == "setup line adjust ends length ", "native hooks");

            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            WorkSetCelLibrary.Folder = dir;
            var page = new ValveReplacementPage();
            page.Measure(new Size(380, 760));
            page.Arrange(new Rect(0,0,380,760));
            Check(page.Parts.Items.Count == 12 && page.BindingInfo.Text == relief.Field, "profile list");
            foreach (var file in CelBinding.Relief.Libraries) File.WriteAllText(Path.Combine(dir,file), "");
            page.ReadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(page.Cells.Items.Count == 1 && page.CellSource.Text.StartsWith(valve.Source), "deduplicate dedicated first");
            page.Parts.SelectedIndex = 1;
            Check(page.Cells.Items.Count == 0 && page.BindingInfo.Text == nipple.Field, "no stale result");
            page.ReadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(page.ReadStatus.Text.Contains("未找到"), "missing library");
            File.WriteAllText(Path.Combine(dir,"LocalFittings.cel"), "");
            page.ReadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(page.CellSource.Text.StartsWith("LocalFittings.cel"), "shared fallback");
            page.Parts.SelectedIndex = 7;
            Check(page.BindingInfo.Text == "CELL_NAME", "instrument field");
            page.OnWorkspaceClosing();
            Console.WriteLine("PASS: WPF page, library order and component routing (simulated Bentley host)");
        }
    }
}
