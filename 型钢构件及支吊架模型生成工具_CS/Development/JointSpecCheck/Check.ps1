$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$rule = Get-Content "$root/Domain/JointSpecGuard/JointSpecRule.cs" -Raw
Add-Type -TypeDefinition ($rule + @"
namespace SteelSectionProbe {
    public static class JointTests {
        public static void Run() {
            var items = new[] {"GASKET", "STUD_BOLT"};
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
foreach ($command in 'JOINTWATCH','JOINTAUTO','JOINTOFF','SHOW','PLACE') {
    if ("STEELPROBE $command" -notin $tree.KeyinTree.KeyinHandlers.KeyinHandler.Keyin) { throw $command }
}
'17 rule checks and 5 key-ins passed'
