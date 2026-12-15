using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SteelSectionProbe.PipeNumbers
{
    /// <summary>
    /// 管道号清单的轻量诊断日志。每次扫描覆盖 latest.log，只写纯文本摘要，不改模型。
    /// 日志失败不得影响清单读取。
    /// </summary>
    internal static class PipeNumberLog
    {
        internal static void Write(IEnumerable<string> lines)
        {
            try
            {
                if (lines == null) return;
                string directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SteelSectionProbe", "logs", "PipeNumbers");
                Directory.CreateDirectory(directory);
                var builder = new StringBuilder();
                builder.Append("==== ")
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                    .AppendLine(" ====");
                foreach (string line in lines)
                    builder.AppendLine(line ?? "");
                File.WriteAllText(Path.Combine(directory, "latest.log"), builder.ToString(),
                    new UTF8Encoding(false));
            }
            catch
            {
                // 诊断日志失败不影响业务。
            }
        }
    }
}
