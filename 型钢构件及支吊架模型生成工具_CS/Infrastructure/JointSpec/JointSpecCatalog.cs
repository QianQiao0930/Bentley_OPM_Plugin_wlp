using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace SteelSectionProbe
{
    internal sealed class JointSpecCatalog
    {
        internal readonly string Root;
        internal readonly string[] Names;
        private readonly string file;

        internal JointSpecCatalog(string path, string settingsFolder)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
                throw new InvalidOperationException("未找到当前工作集的等级库目录，请检查 OP_SPEC_DIR。");
            Root = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Names = Directory.EnumerateFiles(Root).Where(p =>
                string.Equals(Path.GetExtension(p), ".mdb", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetExtension(p), ".accdb", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileNameWithoutExtension).Where(n => !n.StartsWith("~"))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            if (Names.Length == 0) throw new InvalidOperationException("等级库目录中未找到 MDB 或 ACCDB 文件。");
            using (var sha = SHA256.Create())
                file = Path.Combine(settingsFolder, BitConverter.ToString(sha.ComputeHash(
                    Encoding.UTF8.GetBytes(Root.ToUpperInvariant()))).Replace("-", "") + ".xml");
        }

        internal JointSpecSettings Load()
        {
            var s = new JointSpecSettings();
            if (!File.Exists(file))
            {
                s.Instrument = Names.FirstOrDefault(n => JointSpecRule.Same(n, "INSTR"));
                return s;
            }
            var xml = XElement.Load(file);
            s.Instrument = Names.FirstOrDefault(n => JointSpecRule.Same(n, (string)xml.Attribute("instrument")));
            var rows = xml.Elements("pipe").Where(e => JointSpecSettings.Has(Names, (string)e.Attribute("name"))
                && !JointSpecRule.Same(s.Instrument,(string)e.Attribute("name"))).ToArray();
            s.Pipes = rows.Select(e => (string)e.Attribute("name")).ToArray();
            s.Gaskets = rows.Where(e => (bool?)e.Attribute("gasket") == true).Select(e => (string)e.Attribute("name")).ToArray();
            s.Bolts = rows.Where(e => (bool?)e.Attribute("bolt") == true).Select(e => (string)e.Attribute("name")).ToArray();
            return s;
        }

        internal void Save(JointSpecSettings s)
        {
            s.Validate(Names, false);
            var xml = new XElement("specs", new XAttribute("instrument", s.Instrument), s.Pipes.Select(p =>
                new XElement("pipe", new XAttribute("name",p), new XAttribute("gasket",JointSpecSettings.Has(s.Gaskets,p)),
                    new XAttribute("bolt",JointSpecSettings.Has(s.Bolts,p)))));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                xml.Save(temp);
                if (File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
