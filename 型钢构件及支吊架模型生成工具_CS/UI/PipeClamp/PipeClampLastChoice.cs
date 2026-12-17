using System;
using System.IO;
using System.Web.Script.Serialization;

namespace SteelSectionProbe
{
    /// <summary>记住上次选择的管夹类型与各类型参数（跨会话，存 %LOCALAPPDATA%\SteelSectionProbe）。</summary>
    internal static class PipeClampLastChoice
    {
        internal sealed class Data
        {
            public int KindIndex;
            public int J3DnIndex=3,J3MaterialIndex;
            public string J3Insulation="0",J3Displacement="0",J3Length="";
            public int U3DnIndex,U3ItemIndex,U3MaterialIndex;
            public string U3Steel="10",U3Top="25",U3Rubber="3",U3Wall="6";
            public int A1DnIndex,A2DnIndex,E1DnIndex,E1ItemIndex,K1DnIndex,K1SubitemIndex,T4DnIndex;
            public string A1MaterialCode="C1",A2MaterialCode="C1";
            public int A22DnIndex=9;
            public string A22Cold="50",A22Name="A22";
            public int A24DnIndex=9;
            public string A24Cold="50",A24Name="A24";
            public int L2DnIndex=9;
            public string L2Cold="50",L2FCode="";
            public bool L2Pipe,L2InsulationBuild;
            // 新增小管径后列表索引会移动；按实际 DN 保存，兼容旧文件中的 T4DnIndex。
            public int? T4Dn;
            public string A2Insulation="0",E1Material="",K1Width="100",K1Material="Q235B";
            public string T4Insulation="50",T4Length="300",T4Name="T4",T4Temp="A",T4Material="C1",T4F="";
            public bool E1Stainless,T4Pipe,T4InsulationBuild;
            /// <summary>按外径选择管夹：勾选状态与上次外径（mm）。</summary>
            public bool CustomOutside;
            public double? CustomOutsideMm;
        }
        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SteelSectionProbe","pipe_clamp_last.json");
            }
        }
        internal static Data Load()
        {
            try
            {
                if(!File.Exists(FilePath)) return new Data();
                string json;
                using(var reader=new StreamReader(FilePath)) json=reader.ReadToEnd();
                return new JavaScriptSerializer().Deserialize<Data>(json) ?? new Data();
            }
            catch { return new Data(); }
        }
        internal static void Save(Data data)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath,new JavaScriptSerializer().Serialize(data));
            }
            catch { /* 记不住就记不住，别影响建模 */ }
        }
    }
}
