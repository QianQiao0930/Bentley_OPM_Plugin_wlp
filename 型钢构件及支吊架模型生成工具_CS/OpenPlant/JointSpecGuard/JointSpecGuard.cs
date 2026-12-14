using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Bentley.DgnPlatformNET;
using Bentley.ECObjects.Instance;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;
using static SteelSectionProbe.JointSpecAudit;

namespace SteelSectionProbe
{
    internal static partial class JointSpecGuard
    {
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SteelSectionProbe", "logs", "JointSpec");
        private static readonly Dictionary<string,string> pending = new Dictionary<string,string>();
        private static readonly Dictionary<string, long> newJoints = new Dictionary<string, long>();
        private static readonly List<string> lines = new List<string>();
        private static DispatcherTimer timer;
        private static BMECApi api;
        private static string model;
        private static bool busy;
        private static string[] allowed = Array.Empty<string>();
        private static string Context() => Session.Instance.GetActiveDgnFile().GetFileName() + "|" +
            Session.Instance.GetActiveDgnModel().GetModelId();

        internal static void Log(string line)
        {
            if (lines.Count < 2048) lines.Add(DateTime.Now.ToString("HH:mm:ss.fff ") + line);
        }
        private static void Flush()
        {
            if (lines.Count == 0) return;
            Directory.CreateDirectory(Folder);
            File.AppendAllLines(Path.Combine(Folder, DateTime.Now.ToString("yyyyMMdd") + ".log"), lines);
            lines.Clear();
        }

        private static JointSpecSettings settings;
        internal static string Instrument => settings?.Instrument;
        internal static string LastQuery { get; private set; }
        internal static bool Installed => processor != null;
        internal static bool Running => Installed && processor.Enabled && allowed.Length > 0 &&
            LicenseService.IsActivated && Context() == model && ReferenceEquals(api.SpecProcessor, processor);
        internal static string Summary => Running
            ? Instrument + "  ·  垫片 " + settings.Gaskets.Length + " 级  /  螺栓 " + settings.Bolts.Length + " 级"
            : Installed ? "模型或运行状态已变化，请重新启用" : "仅影响启用后新建的法兰连接";

        internal static bool Covers(string name, string target) =>
            JointSpecRule.IsItem(name) && JointSpecSettings.Has(settings.For(new[] { name }), target);

        internal static string CheckSelected(string target, string[] classes, string[] specs)
        {
            bool gasket = Covers("GASKET", target), bolt = Covers("BOLT", target);
            if (!gasket && !bolt) return "未启用";
            if (gasket && bolt) return JointSpecRule.Check(target, classes, specs);
            if (classes.Length != 1 || string.IsNullOrEmpty(specs[0])) return "无法核对";
            return JointSpecRule.Same(specs[0], target) ? "等级一致" : "等级不符";
        }

        internal static JointSpecCatalog Scan()
        {
            var ws = Bentley.MstnPlatformNET.InteropServices.Utilities.ComApp?.ActiveWorkspace;
            if (ws == null) throw new InvalidOperationException("当前没有活动工作集。");
            string root = ws.IsConfigurationVariableDefined("OP_SPEC_DIR")
                ? ws.ConfigurationVariableValue("OP_SPEC_DIR", true)?.Trim().Trim('"') : null;
            if (string.IsNullOrWhiteSpace(root) && ws.IsConfigurationVariableDefined("_USTN_WORKSETSTANDARDS"))
                root = Path.Combine(ws.ConfigurationVariableValue("_USTN_WORKSETSTANDARDS", true), "OpenPlant", "Specs");
            return new JointSpecCatalog(root, Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "SteelSectionProbe", "JointSpec"));
        }

        internal static void Apply(JointSpecSettings next, string root, bool enable)
        {
            if (busy) throw new InvalidOperationException("正在核对法兰连接，请稍后再试。");
            if (!LicenseService.IsActivated) throw new InvalidOperationException("请先激活软件。");
            var catalog = Scan();
            if (!JointSpecRule.Same(catalog.Root, root)) throw new InvalidOperationException("工作集已变化，请刷新等级库。");
            next.Validate(catalog.Names, enable);
            catalog.Save(next);
            if (!enable) { Stop(); return; }
            var context = Context();
            Stop();
            try
            {
                model = context;
                settings = next;
                LastQuery = null;
                allowed = next.Gaskets.Concat(next.Bolts).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                Log("START " + model + " instrument=" + Instrument + " gasket=" + string.Join(",", next.Gaskets) +
                    " bolt=" + string.Join(",", next.Bolts));
                timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(650) };
                timer.Tick += Drain;
                api = BMECApi.Instance;
                api.PreGraphicsInstancePersistedEvent += PreGraphic;
                api.PreNonGraphicsInstancePersistedEvent += PreOther;
                api.PostGraphicsInstancePersistedEvent += PostGraphic;
                api.PostNonGraphicsInstancePersistedEvent += PostOther;
                processor = new JointSpecProcessor(api.SpecProcessor);
                api.SpecProcessor = processor;
                if (!ReferenceEquals(api.SpecProcessor, processor)) throw new InvalidOperationException("查询服务注册未生效");
                processor.Enabled = true;
                Log("HOOK " + processor.Original.GetType().FullName + " JOINTSPEC");
                Flush();
            }
            catch { Stop(); throw; }
        }
        internal static void Stop()
        {
            if (busy) throw new InvalidOperationException("正在核对法兰连接，请稍后再停用");
            allowed = Array.Empty<string>();
            if (timer != null) { timer.Stop(); timer.Tick -= Drain; timer = null; }
            pending.Clear();
            newJoints.Clear();
            settings = null;
            LastQuery = null;
            if (api == null) return;
            if (processor != null)
            {
                processor.Enabled = false;
                processor.Cleanup(true);
                if (ReferenceEquals(api.SpecProcessor, processor)) api.SpecProcessor = processor.Original;
                processor = null;
            }
            api.PreGraphicsInstancePersistedEvent -= PreGraphic;
            api.PreNonGraphicsInstancePersistedEvent -= PreOther;
            api.PostGraphicsInstancePersistedEvent -= PostGraphic;
            api.PostNonGraphicsInstancePersistedEvent -= PostOther;
            api = null;
            Log("STOP");
            try { Flush(); } catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); }
        }

        private static void PreGraphic(object s, IECInstance x, InstancePersistedReason r) => Capture("pre-G", x, r, false);
        private static void PreOther(object s, IECInstance x, InstancePersistedReason r) => Capture("pre-N", x, r, false);
        private static void PostGraphic(object s, IECInstance x, InstancePersistedReason r) => Capture("post-G", x, r, true);
        private static void PostOther(object s, IECInstance x, InstancePersistedReason r) => Capture("post-N", x, r, true);

        // Only IDs cross the event boundary. Never write to the model from a persistence callback.
        private static void Capture(string phase, IECInstance x, InstancePersistedReason reason, bool post)
        {
            if (busy || timer == null || !timer.Dispatcher.CheckAccess() || x == null || allowed.Length == 0) return;
            try
            {
                if (TransactionManager.IsUndoInProgress) { ResetPending(); return; }
                if (Context() != model)
                {
                    pending.Clear();
                    allowed = Array.Empty<string>();
                    Log("模型切换，已关闭生成前选库");
                    timer.Start();
                    return;
                }
                var name = Name(x);
                var relevant = JointSpecRule.IsItem(name) || Flange(x);
                if (!relevant && name != "JOINT" && !name.EndsWith("FLANGE", StringComparison.Ordinal)) return;
                Log(phase + " " + reason + " " + Describe(x));
                if (phase == "pre-G" && JointSpecRule.IsItem(name)) processor?.Forget(x);
                if (post && relevant && !string.IsNullOrEmpty(x.InstanceId))
                {
                    if (reason == InstancePersistedReason.Added && Flange(x))
                    {
                        if (newJoints.Count >= 128) newJoints.Clear();
                        newJoints[x.InstanceId] = System.Diagnostics.Stopwatch.GetTimestamp();
                    }
                    if (reason == InstancePersistedReason.Deleted)
                    {
                        pending.Remove(x.InstanceId);
                        newJoints.Remove(x.InstanceId);
                    }
                    else if (reason == InstancePersistedReason.Added || allowed.Length == 0)
                    {
                        if (pending.Count >= 256) throw new InvalidOperationException("事件过多");
                        pending[x.InstanceId] = name;
                    }
                }
                timer.Stop();
                timer.Start();
            }
            catch (Exception e)
            {
                allowed = Array.Empty<string>();
                pending.Clear();
                Log("事件读取失败，已关闭生成前选库 " + e.Message);
                timer.Start();
            }
        }

        private static void ResetPending()
        {
            pending.Clear();
            newJoints.Clear();
            processor?.Cleanup(true);
        }

        private static void Drain(object sender, EventArgs args)
        {
            if (busy || sender != timer) return;
            timer.Stop();
            busy = true;
            try
            {
                if (TransactionManager.IsUndoInProgress) { ResetPending(); return; }
                if (Context() != model || !LicenseService.IsActivated)
                    throw new InvalidOperationException("已切换模型或授权状态改变");
                processor?.Cleanup(false);
                if (processor?.HasPendingListeners == true) timer.Start();
                var seen = new HashSet<string>();
                foreach (var entry in pending)
                {
                    try
                    {
                        if (Context() != model || TransactionManager.IsUndoInProgress) throw new InvalidOperationException("活动模型或事务已改变");
                        var item = Load(entry.Key);
                        if (Name(item) != entry.Value) throw new InvalidOperationException("实例类型发生变化");
                        var joint = Flange(item) ? item : api.GetJointForSealOrFastener(item);
                        if (joint == null || string.IsNullOrEmpty(joint.InstanceId)) throw new InvalidOperationException("未读取到连接");
                        if (seen.Add(joint.InstanceId) && Inspect(joint)) newJoints.Remove(joint.InstanceId);
                    }
                    catch (Exception ex)
                    {
                        Log(entry.Key + " " + ex);
                        // Inspection is read-only. A later item event may complete this joint.
                    }
                }
                Flush();
            }
            catch (Exception ex)
            {
                allowed = Array.Empty<string>();
                Log("停止生成前选库 " + ex.Message);
                try { Flush(); } catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
                NotificationManager.OutputPrompt("法兰生成前选库已停用 " + ex.Message);
            }
            finally { pending.Clear(); busy = false; }
        }
    }
}
