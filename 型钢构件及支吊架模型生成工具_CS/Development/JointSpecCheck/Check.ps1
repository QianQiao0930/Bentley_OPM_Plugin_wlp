$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$rule = Get-Content "$root/Domain/JointSpecGuard/JointSpecRule.cs" -Raw
Add-Type -TypeDefinition ($rule + @"
namespace SteelSectionProbe {
    public static class JointTests {
        public static string Parse(string file, string args) => string.Join(",", JointSpecRule.TestSpecs(file, args));
        public static void Run() {
            var items = new[] {"GASKET", "STUD_BOLT"};
            var allow = new[] { "A1B" };
            var flange = "SOCKET_WELDED_FLANGE";
            if (JointSpecRule.Choose("INSTR", items, allow, "INSTR", "A1B", "GAUGE", flange, true) != "A1B" ||
                JointSpecRule.Choose("INSTR", new[]{"GASKET"}, allow, "A1B", "INSTR", flange, "GAUGE", true) != "A1B" ||
                JointSpecRule.Choose("B1B", new[]{"BOLT"}, allow, "INSTR","A1B","GAUGE",flange,true) != "A1B" ||
                JointSpecRule.Choose("INSTR", items, allow, "A1B","INSTR",flange,"GAUGE",false) != "INSTR" ||
                JointSpecRule.Choose("INSTR", items, allow, "B1B","INSTR",flange,"GAUGE",true) != "INSTR" ||
                JointSpecRule.Choose("INSTR", items, allow, "A1B","INSTR","PIPE","GAUGE",true) != "INSTR" ||
                JointSpecRule.Choose("INSTR", items, new string[0], "A1B","INSTR",flange,"GAUGE",true) != "INSTR" ||
                JointSpecRule.Choose("INSTR", new[]{"BOLT","PIPE"}, allow, "A1B","INSTR",flange,"GAUGE",true) != "INSTR" ||
                JointSpecRule.Choose("INSTR", new string[0], allow, "A1B","INSTR",flange,"GAUGE",true) != "INSTR" ||
                JointSpecRule.Choose("INSTR", items, allow, "A1B","B1B",flange,flange,true) != "INSTR")
                throw new System.Exception("preselection regression");
            var good = new[] {"A1B","a1b "};
            var mixed = new[] {"A1B","INSTR"};
            if (!JointSpecRule.IsFlangeJoint("JOINT","FLANGE_JOINT") ||
                !JointSpecRule.IsFlangeJoint("FLANGE_JOINT","") ||
                JointSpecRule.IsFlangeJoint("JOINT","WELD_JOINT") ||
                JointSpecRule.IsFlangeJoint("VALVE","FLANGE_JOINT") ||
                JointSpecRule.Target(" INSTR", "A1B") != "A1B" ||
                JointSpecRule.Target("B1C", "instr") != "B1C" ||
                JointSpecRule.Target("INSTR","INSTR") != null ||
                JointSpecRule.Target("A1B","B1B") != null ||
                JointSpecRule.Target("INSTR",null) != null ||
                JointSpecRule.Target(" ","INSTR") != null ||
                JointSpecRule.Check("A1B",items,good) != "等级一致" ||
                JointSpecRule.Check("A1B",items,mixed) != "等级不符" ||
                JointSpecRule.Check("A1B",new[]{"BOLT","GASKET"},good) != "等级一致" ||
                JointSpecRule.Check("A1B",new[]{"BOLT","BOLT"},mixed) == "等级不符" ||
                JointSpecRule.Check("A1B",new[]{"NUT","GASKET"},mixed) == "等级不符" ||
                JointSpecRule.Check("A1B",items,new[]{"","INSTR"}) == "等级不符" ||
                JointSpecRule.Check("A1B",items,new[]{"INSTR"}) == "等级不符")
                    throw new System.Exception("JointSpecRule regression");
        }
    }
}
"@)
[SteelSectionProbe.JointTests]::Run()
[xml]$tree = Get-Content "$root/Registration/commands.xml" -Raw
foreach ($command in 'JOINTTRACE','JOINTWATCH','JOINTAUTO','JOINTOFF','SHOW','PLACE') {
    if ("STEELPROBE $command" -notin $tree.KeyinTree.KeyinHandlers.KeyinHandler.Keyin) { throw $command }
}
'17 audit checks, 10 preselection checks and 6 key-ins passed'
$cases = @(
    @('测试文件-261214220633.dgn','A1B','JointTest_'),
    @('JointTest_AB.dgn','','缺少管道等级'),
    @('JointTest_AB.dgn','A1B INSTR','仪表等级'),
    @('测试文件.dgn','','JointTest_.*缺少管道等级')
)
foreach ($case in $cases) {
    $msg = ''
    try { [SteelSectionProbe.JointTests]::Parse($case[0],$case[1]) }
    catch { $msg = $_.Exception.Message }
    if ($msg -notmatch $case[2]) { throw "unexpected validation result $msg" }
}
if ([SteelSectionProbe.JointTests]::Parse('E:\test\jointtest_AB.dgn','A1B B1B') -ne 'A1B,B1B') { throw 'valid test' }
'5 startup checks passed'
# Exercise the production decorator without loading OPM native binaries.
$processor = Get-Content "$root/OpenPlant/JointSpecGuard/JointSpecProcessor.cs" -Raw
Add-Type -TypeDefinition ($processor.Replace('JointSpecRule','ProcessorRule') + @'
namespace Bentley.ECObjects.Schema { public class IECClass { public string Name = "GASKET"; } }
namespace Bentley.ECObjects.Instance {
    public class ECPropertyValueChangedEventArgs : EventArgs { public Value PropertyValue; }
    public class Value {
        public IECInstance Instance;
        public string AccessString = "SPECIFICATION";
        string data = "A1B";
        public string StringValue { get => data; set { data = value; Instance.Notify(this); } }
    }
    public class IECInstance {
        public IECClass ClassDefinition = new IECClass();
        public string InstanceId = "mechanical", Code = "ABC", Id = "row-1";
        readonly Value spec = new Value();
        public IECInstance() { spec.Instance = this; }
        public event EventHandler<ECPropertyValueChangedEventArgs> ECPropertyValueChanged;
        public void Notify(Value v) => ECPropertyValueChanged?.Invoke(this,new ECPropertyValueChangedEventArgs{PropertyValue=v});
        public int Listeners => ECPropertyValueChanged?.GetInvocationList().Length ?? 0;
        public Value this[string key] => spec;
    }
    public class ECInstanceList : List<IECInstance> { }
}
namespace Bentley.OpenPlant.Modeler.Api {
    public interface ISpecProcessor {
        int SelectSpec(IECInstance x,bool d,bool c);
        ECInstanceList SelectSpec(IECInstance x,bool d);
        ECInstanceList SelectSpec(List<IECClass> c,Hashtable h,string s,bool d,string t,Hashtable settings);
        ECInstanceList SelectSpec(List<IECClass> c,Hashtable h,string s,bool d,string t);
        ECInstanceList SelectSpec(IECClass c,Hashtable h,string s,bool d,string t);
        ECInstanceList SelectSpec(IECClass c,double n,string s,bool d,string t);
        ECInstanceList SelectSpec(List<IECClass> c,double n,string s,bool d,IECInstance old);
        IECInstance UpdateInstanceFromSpec(IECInstance x);
        string GetCurrentPreferenceValue(string p);
        void FillCurrentPreferences(IECInstance x,bool f);
        void FillCurrentPreferences(IECInstance x,IECInstance y);
    }
}
namespace SteelSectionProbe {
    static class ProcessorRule {
        public static bool Same(string a, string b) => a == b;
        public static bool IsItem(string n) => n == "GASKET" || n == "STUD_BOLT";
    }
    static class JointSpecAudit {
        public static string Read(IECInstance x,string key) => key == "CODE" ? x.Code : x.Id;
        public static string Spec(IECInstance x) => x["SPECIFICATION"].StringValue;
        public static string Describe(IECInstance x) => Spec(x);
    }
    static class JointSpecGuard {
        public static bool CanTrace = true, Auto = true;
        public static bool CanPreserve(string target) => Auto && target == "A1B";
        public static void Log(string line) {}
        public static bool Fail;
        public static void QueryError(Exception ex) { }
        public static string BeforeQuery(string kind,string[] names,string spec,bool explicitSpec) {
            if (Fail) throw new Exception();
            return explicitSpec ? "A1B" : spec;
        }
    }
    public class ProcessorTest : ISpecProcessor {
        List<string> calls = new List<string>();
        ECInstanceList rows;
        ECInstanceList Record(string x) { calls.Add(x); return rows; }
        public int SelectSpec(IECInstance x,bool d,bool c){ Record("count"); return 7; }
        public ECInstanceList SelectSpec(IECInstance x,bool d)=>Record("instance");
        public ECInstanceList SelectSpec(List<IECClass> c,Hashtable h,string s,bool d,string t,Hashtable settings)=>Record("settings"+s);
        public ECInstanceList SelectSpec(List<IECClass> c,Hashtable h,string s,bool d,string t)=>Record("list"+s);
        public ECInstanceList SelectSpec(IECClass c,Hashtable h,string s,bool d,string t)=>Record("filter"+s);
        public ECInstanceList SelectSpec(IECClass c,double n,string s,bool d,string t)=>Record("size"+s);
        public ECInstanceList SelectSpec(List<IECClass> c,double n,string s,bool d,IECInstance old)=>Record("sizes"+s);
        public IECInstance UpdateInstanceFromSpec(IECInstance x)=>x;
        public string GetCurrentPreferenceValue(string p)=>p;
        public void FillCurrentPreferences(IECInstance x,bool f){
            x["SPECIFICATION"].StringValue = "INSTR";
            if (!f) x.Id = "changed";
        }
        public void FillCurrentPreferences(IECInstance x,IECInstance y){FillCurrentPreferences(x,true);}
        public static void Run() {
            var service = new ProcessorTest();
            var proxy = new JointSpecProcessor(service) { Enabled = true };
            var x = new IECInstance();
            var c = x.ClassDefinition;
            var list = new List<IECClass>{c};
            var h = new Hashtable();
            if (proxy.SelectSpec(x,false,true)!=7) throw new Exception("count");
            proxy.SelectSpec(x,false);
            proxy.SelectSpec(list,h,"INSTR",false,"",h);
            proxy.SelectSpec(list,h,"INSTR",false,"");
            proxy.SelectSpec(c,h,"INSTR",false,"");
            proxy.SelectSpec(c,50,"INSTR",false,"");
            proxy.SelectSpec(list,50,"INSTR",false,null);
            proxy.SelectSpec(list,50,"INSTR",false,x);
            JointSpecGuard.Fail = true;
            proxy.SelectSpec(c,50,"INSTR",false,"");
            JointSpecGuard.Fail = false;
            proxy.Enabled = false;
            proxy.SelectSpec(c,50,"INSTR",false,"");
            if (string.Join(",",service.calls) != "count,instance,settingsA1B,listA1B,filterA1B,sizeA1B,sizesA1B,sizesINSTR,sizeINSTR,sizeINSTR")
                throw new Exception(string.Join(",",service.calls));
            proxy.Enabled = true;
            // Replay the two template fills before pre-G Added in the 23:14 OPM trace.
            foreach (bool resetBetween in new[]{false,true})
            foreach (var source in new[]{"A1B.mdb48","A1B.mdb49","INSTR.mdb48","A1B.mdb","A1B.mdb48x",":56FF00000001:158C450000"}) {
                bool bolt = source == "A1B.mdb49";
                bool valid = source == "A1B.mdb48" || bolt;
                var row = new IECInstance { InstanceId = source, Code = bolt ? "STBBL00178" : "GASGK00272",
                    Id = bolt ? "BHcGWlPaQEzL9j360MqLrmeP8" : "1Kb2SU0bQD5IdwhwLpebAyKh4" };
                row.ClassDefinition.Name = bolt ? "STUD_BOLT" : "GASKET";
                var classes = new List<IECClass>{row.ClassDefinition};
                if (bolt) classes.Insert(0,new IECClass{Name="BOLT"});
                service.rows = new ECInstanceList {row};
                proxy.SelectSpec(classes,h,"INSTR",false,"");
                for (int pass=1;pass<=2;pass++) {
                    if (resetBetween && pass == 2) row["SPECIFICATION"].StringValue = "INSTR";
                    proxy.FillCurrentPreferences(row,x);
                    if (JointSpecAudit.Spec(row) != (valid ? "A1B" : "INSTR"))
                        throw new Exception(source + " template pass " + pass);
                }
                row.InstanceId = "mechanical";
                row["SPECIFICATION"].StringValue = "INSTR";
                if (JointSpecAudit.Spec(row) != (valid ? "A1B" : "INSTR"))
                    throw new Exception(source + " late overwrite");
                proxy.Forget(row);
                if (row.Listeners != 0) throw new Exception("listener retained");
                proxy.FillCurrentPreferences(row,x);
                if (JointSpecAudit.Spec(row) != "INSTR") throw new Exception("stale tracking");
            }
            for (int n = 0; n < 6; n++) {
                var fresh = new IECInstance { InstanceId = "A1B.mdb48" };
                service.rows = new ECInstanceList {fresh};
                proxy.SelectSpec(list,h,"INSTR",false,"");
                proxy.FillCurrentPreferences(fresh,x);
                if (fresh.Listeners != 1) throw new Exception("missing listener");
                if (n == 0) fresh.InstanceId = ":56FF00000001:1551630000";
                if (n == 1) fresh.Code = "changed";
                if (n == 2) fresh.Id = "changed";
                if (n == 3) JointSpecGuard.Auto = false;
                if (n == 4) proxy.Cleanup(true);
                fresh["SPECIFICATION"].StringValue = n == 5 ? "OTHER" : "INSTR";
                if (JointSpecAudit.Spec(fresh) == "A1B") throw new Exception("unsafe late restore " + n);
                proxy.Cleanup(true);
                if (fresh.Listeners != 0 || proxy.HasPendingListeners) throw new Exception("cleanup");
                JointSpecGuard.Auto = true;
            }
            for (int i = 0; i < 12; i++) {
                var row = new IECInstance();
                if (i == 1) row.ClassDefinition.Name = "STUD_BOLT";
                if (i == 2) row.InstanceId = "persisted";
                if (i == 3) row.Id = "";
                if (i == 4) row["SPECIFICATION"].StringValue = "INSTR";
                if (i == 5) row.Code = "";
                service.rows = new ECInstanceList { row };
                proxy.SelectSpec(new List<IECClass>{row.ClassDefinition},h,"INSTR",false,"");
                if (i == 6) row = new IECInstance();
                if (i == 7) proxy.Forget(row);
                if (i == 8) row.Code = "changed";
                if (i == 9) row.InstanceId = "persisted";
                JointSpecGuard.Auto = i != 10;
                if (i == 1) proxy.FillCurrentPreferences(row,x);
                else proxy.FillCurrentPreferences(row,i != 11);
                if (JointSpecAudit.Spec(row) != (i < 2 ? "A1B" : "INSTR"))
                    throw new Exception("Preference case " + i);
                JointSpecGuard.Auto = true;
            }
        }
    }
}
'@)
[SteelSectionProbe.ProcessorTest]::Run()
'7 overloads, 3 bypass paths and 12 preference scenarios and 12 late-write replays, 6 exclusion checks passed'
