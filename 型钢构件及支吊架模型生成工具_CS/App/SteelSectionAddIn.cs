using System;
using Bentley.MstnPlatformNET;
using Bentley.DgnPlatformNET;

namespace SteelSectionProbe
{
    [AddInAttribute(MdlTaskID = "SteelSectionProbe")]
    public sealed class SteelSectionAddIn : AddIn
    {
        internal static SteelSectionAddIn Instance;

        private SteelSectionAddIn(IntPtr descriptor) : base(descriptor)
        {
            Instance = this;
            UnloadingEvent += OnUnloading;
        }

        protected override int Run(string[] args) { return 0; }

        private void OnUnloading(AddIn sender, AddIn.UnloadingEventArgs eventArgs)
        {
            if (eventArgs.UnloadKind == AddIn.UnloadReasons.Shutdown) ValveActuatorPlacement.OnHostShutdown();
            if (ValveActuatorPlacement.HasNativeObjects && (eventArgs.UnloadKind == AddIn.UnloadReasons.Command
                || eventArgs.UnloadKind == AddIn.UnloadReasons.LibraryUnload))
            {
                eventArgs.ResponseCode = AddIn.UnloadingEventArgs.Response.UnloadAbort;
                NotificationManager.OutputPrompt("执行机构原生资源已被宿主使用，请正常退出 OPM 后更新插件。");
                return;
            }
            try { MainWindow.UnloadWindow(); JointSpecGuard.Stop(); }
            catch (Exception ex)
            {
                eventArgs.ResponseCode = AddIn.UnloadingEventArgs.Response.UnloadAbort;
                MainWindow.Current?.SetStatus("卸载前清理失败，请重试：" + ex.Message, true);
            }
        }
    }
}
