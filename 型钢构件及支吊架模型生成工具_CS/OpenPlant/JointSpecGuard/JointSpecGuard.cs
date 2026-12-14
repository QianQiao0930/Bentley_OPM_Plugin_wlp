using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Bentley.DgnPlatformNET;
using Bentley.ECObjects.Instance;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;
using static SteelSectionProbe.JointSpecUpdate;

namespace SteelSectionProbe
{
    internal static class JointSpecGuard
    {
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SteelSectionProbe", "logs", "JointSpec");
        private static readonly Dictionary<string,string> pending = new Dictionary<string,string>();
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

        internal static void Start(string specs, bool test)
        {
            try
            {
                if (busy) throw new InvalidOperationException("正在处理连接");
                if (!LicenseService.IsActivated) throw new InvalidOperationException("请先激活软件");
                var names = (specs ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (test && (names.Length == 0 || names.Any(s => JointSpecRule.Same(s, "INSTR")) ||
                    !Path.GetFileName(Session.Instance.GetActiveDgnFile().GetFileName()).StartsWith("JointTest_", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("仅限 JointTest_ 开头的测试副本，需指定管道等级，如 JOINTAUTO A1B");
                Stop();
                model = Context();
                allowed = test ? names : Array.Empty<string>();
                Log("START " + model + (test ? " TEST " + string.Join(",", allowed) : " AUDIT"));
                Flush();
                timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(650) };
                timer.Tick += Drain;
                api = BMECApi.Instance;
                api.PreGraphicsInstancePersistedEvent += PreGraphic;
                api.PreNonGraphicsInstancePersistedEvent += PreOther;
                api.PostGraphicsInstancePersistedEvent += PostGraphic;
                api.PostNonGraphicsInstancePersistedEvent += PostOther;
                NotificationManager.OutputPrompt(test ? "已启用测试副本自动更新 " + string.Join(",", allowed) : "法兰只读监听已启用 " + Folder);
            }
            catch (Exception e)
            {
                if (!busy) Stop();
                NotificationManager.OutputPrompt("启用失败 " + e.Message);
            }
        }

        internal static void Stop()
        {
            if (busy) throw new InvalidOperationException("正在更新法兰连接，请稍后再停用");
            allowed = Array.Empty<string>();
            if (timer != null) { timer.Stop(); timer.Tick -= Drain; timer = null; }
            pending.Clear();
            if (api == null) return;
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
            if (busy || timer == null || !timer.Dispatcher.CheckAccess() || x == null) return;
            try
            {
                if (TransactionManager.IsUndoInProgress || Context() != model)
                {
                    pending.Clear();
                    allowed = Array.Empty<string>();
                    Log("撤销或模型切换，已关闭自动更新");
                    timer.Start();
                    return;
                }
                var name = Name(x);
                var relevant = JointSpecRule.IsItem(name) || Flange(x);
                if (!relevant && name != "JOINT" && !name.EndsWith("FLANGE", StringComparison.Ordinal)) return;
                Log(phase + " " + reason + " " + Describe(x));
                if (post && relevant && !string.IsNullOrEmpty(x.InstanceId))
                {
                    if (reason == InstancePersistedReason.Deleted) pending.Remove(x.InstanceId);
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
                Log("事件读取失败，已关闭自动更新 " + e.Message);
                timer.Start();
            }
        }

        private static void Drain(object sender, EventArgs args)
        {
            if (busy || sender != timer) return;
            timer.Stop();
            busy = true;
            try
            {
                if (Context() != model || TransactionManager.IsUndoInProgress || !LicenseService.IsActivated)
                    throw new InvalidOperationException("已切换模型、撤销或授权状态改变");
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
                        if (seen.Add(joint.InstanceId)) Inspect(joint, allowed);
                    }
                    catch (Exception ex)
                    {
                        Log(entry.Key + " " + ex);
                        if (allowed.Length > 0) throw;
                    }
                }
                Flush();
            }
            catch (Exception ex)
            {
                allowed = Array.Empty<string>();
                Log("停止自动更新 " + ex.Message);
                try { Flush(); } catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
                NotificationManager.OutputPrompt("法兰自动更新已停用 " + ex.Message);
            }
            finally { pending.Clear(); busy = false; }
        }
    }
}
