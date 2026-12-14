namespace SteelSectionProbe
{
    public static class Keyins
    {
        public static void JointWatch(string args) => JointSpecGuard.Start(null, false);
        public static void JointTrace(string args) => JointSpecGuard.Start(null, false, true);
        public static void JointAuto(string args) => JointSpecGuard.Start(args, true);
        public static void JointOff(string args)
        {
            try
            {
                JointSpecGuard.Stop();
                Bentley.DgnPlatformNET.NotificationManager.OutputPrompt("法兰监听已停止");
            }
            catch (System.Exception error) { Bentley.DgnPlatformNET.NotificationManager.OutputPrompt(error.Message); }
        }

        public static void Show(string args)
        {
            MainWindow.ShowWindow();
        }

        public static void Place(string args)
        {
            MainWindow.ShowWindow();
            if (MainWindow.Current != null)
            {
                if (!LicenseService.IsActivated)
                {
                    MainWindow.Current.ShowActivationPage();
                    MainWindow.Current.SetStatus("请先激活软件，再使用型钢生成。", true);
                    return;
                }

                MainWindow.Current.ShowSteelSectionsPage();
            }
        }

        public static void Query(string args)
        {
            MainWindow.ShowWindow();
            if (MainWindow.Current != null)
            {
                MainWindow.Current.ShowComponentPropertiesPage();
            }
        }

        public static void Actuator(string args)
        {
            MainWindow.ShowWindow();
            MainWindow.Current?.ShowValveActuatorPage();
        }

        public static void ActuatorCheck(string args)
        {
            ValveActuatorInspection.Run();
        }

        /// <summary>
        /// 把选中设备的图形图元批量改到当前活动图层。
        /// 只处理 ElementType = Equipment 的普通单元，其余元素一律跳过。
        /// </summary>
        public static void EquipmentLevel(string args)
        {
            EquipmentLevelCommand.Run();
        }

        /// <summary>
        /// 只读探测：把选中元素能否取到图形图元的各条通道全部写进日志。
        /// </summary>
        public static void EquipmentProbe(string args)
        {
            EquipmentLevelProbe.Run();
        }
    }
}
