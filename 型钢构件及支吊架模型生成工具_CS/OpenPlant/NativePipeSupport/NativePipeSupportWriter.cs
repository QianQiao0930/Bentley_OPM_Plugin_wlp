using System;
using System.Collections.Generic;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.Elements;
using Bentley.ECObjects.Instance;
using Bentley.GeometryNET;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;

namespace SteelSectionProbe
{
    /// <summary>从离线局部几何创建带父管关系的原生支吊架；成功才替换预览，一次Undo事务。</summary>
    internal static class NativePipeSupportWriter
    {
        private static readonly List<BMECObject> unrecovered = new List<BMECObject>();

        internal static void Create(IECInstance instance, IECInstance pipe, DTransform3d placement,
            double[] pointMm, Func<Element> graphicsFactory, Action<BMECObject, Element> attach,
            Action complete, Action<string> log, Action<BMECObject> validateReadback = null, bool parametric = false,
            string parentClassName = "PIPE", Action<Action<bool>> registerRollback = null)
        {
            if (registerRollback == null)
            {
                InTransaction(rollback => Create(instance, pipe, placement, pointMm, graphicsFactory,
                    attach, complete, log, validateReadback, parametric, parentClassName, rollback));
                return;
            }
            if (!LicenseService.IsActivated) throw new InvalidOperationException("请先激活软件。");
            if (TransactionManager.IsUndoInProgress) throw new InvalidOperationException("正在撤销/重做，请稍后再试。");
            // 现有直管调用仍默认严格PIPE；弯头入口先重读/验证，再显式传入其实际类名。
            if (instance == null || pipe == null || string.IsNullOrEmpty(parentClassName)
                || pipe.ClassDefinition.Name != parentClassName) throw new InvalidOperationException("原生支吊架父构件类型不一致。");
            bool elbowParentAllowed = NativePipeSupportDefinition.IsStockElbowTrunnionClass(instance.ClassDefinition.Name)
                || (parametric && instance.ClassDefinition.Name == NativePipeSupportDefinition.TrunnionClass);
            if (parentClassName != "PIPE" && (!elbowParentAllowed
                || parentClassName.IndexOf("ELBOW", StringComparison.OrdinalIgnoreCase) < 0
                || parentClassName.IndexOf("HVAC", StringComparison.OrdinalIgnoreCase) >= 0))
                throw new InvalidOperationException("非直管关联仅用于已验证的管道弯头原生耳轴。");
            using (var source = NativeSupportElements.Get(pipe, true)) { }
            double scale = Session.Instance.GetActiveDgnModel().GetModelInfo().UorPerMeter / 1000.0;
            NativeSupportData.Finite(scale);
            if (scale <= 0 || pointMm == null || pointMm.Length != 3) throw new InvalidOperationException("模型单位或支撑点无效。");
            foreach (double value in pointMm) NativeSupportData.Finite(value);
            var api = BMECApi.Instance;
            bool deferred = api.DeferCommits;
            BMECObject support = null;
            int cacheKey = -1;
            registerRollback(rolledBack =>
            {
                if (!rolledBack) { Retain(support, cacheKey, log); return; }
                if (cacheKey >= 0) api.ObjectCache.Remove(cacheKey);
                support?.Dispose();
            });
            log("写入前DeferCommits=" + deferred + "；本次立即提交，不提交全局待处理集合。");
            try
            {
                api.DeferCommits = false;
                support = new BMECObject(instance, !parametric);
                support.RelatedInstance = pipe;
                Action finish = () =>
                    {
                        log("原生实例=" + support.Instance.InstanceId);
                        if (!api.IsPersistentId(support.Instance.InstanceId)) throw new InvalidOperationException("原生实例仍未持久化。");
                        api.FindAllInformationOnInstance(support.Instance);
                        api.GetSectionalDataForSupport(support.Instance);
                        NativeSupportData.Write(support, pointMm);
                        if (!new BMECObjectWriter(support).Serialize()) throw new InvalidOperationException("原生支吊架业务数据写入失败。");
                        cacheKey = api.ObjectCache.Add(support);
                        if (cacheKey < 0) throw new InvalidOperationException("原生支吊架未能加入文档缓存。");
                        using (var element = NativeSupportElements.Get(support.Instance, true))
                        {
                            log("新元素=" + (ulong)element.ElementId);
                            attach(support, element);
                        }
                        using (var readback = PipeAlignment.OpenPlantObjectFactory.Acquire(support.Instance.InstanceId, support.Instance))
                        {
                            if (readback.Object == null || !readback.Object.IsValid) throw new InvalidOperationException("无法重读原生支吊架。");
                            if (readback.Object.Instance.InstanceId != support.Instance.InstanceId) throw new InvalidOperationException("重读的原生支吊架身份不一致。");
                            NativeSupportData.Validate(readback.Object, pipe.InstanceId, pointMm, scale, log, parametric);
                            validateReadback?.Invoke(readback.Object);
                        }
                        complete?.Invoke();
                    };
                if (parametric)
                {
                    support.Transform3d = placement;
                    int status = support.Create();
                    log("阶段=原生组件Create；返回=" + status + "；实例=" + support.Instance.InstanceId);
                    if (status != 0) throw new InvalidOperationException("原生组件Create失败：" + status);
                    if (!new BMECObjectWriter(support).Serialize()) throw new InvalidOperationException("原生组件位置写入失败。");
                    finish();
                }
                else using (var graphics = graphicsFactory())
                    NativeSupportGraphics.Create(support, graphics, placement, log, finish);
            }
            finally { api.DeferCommits = deferred; log("已恢复DeferCommits=" + deferred); }
        }

        internal static void InTransaction(Action<Action<Action<bool>>> write)
        {
            if (!LicenseService.IsActivated) throw new InvalidOperationException("请先激活软件。");
            if (TransactionManager.IsUndoInProgress) throw new InvalidOperationException("正在撤销/重做，请稍后再试。");
            if (!TransactionManager.IsActive) TransactionManager.Activate();
            if (!TransactionManager.IsActive) throw new InvalidOperationException("无法启用模型撤销事务。");
            TransactionManager.CloseCurrentTransaction(true);
            var mark = TransactionManager.CurrentTransactionPosition;
            var cleanup = new List<Action<bool>>();
            try
            {
                write(cleanup.Add);
                TransactionManager.CloseCurrentTransaction(true);
            }
            catch (Exception error)
            {
                var errors = new List<Exception> { error };
                bool rolledBack = false;
                try
                {
                    var status = TransactionManager.CancelToPosition(mark, false);
                    rolledBack = status == StatusInt.Success;
                    if (!rolledBack) errors.Add(new InvalidOperationException("模型回滚返回：" + status));
                }
                catch (Exception rollbackError) { errors.Add(rollbackError); }
                for (int i = cleanup.Count - 1; i >= 0; i--)
                {
                    try { cleanup[i](rolledBack); }
                    catch (Exception cleanupError) { errors.Add(cleanupError); }
                }
                if (errors.Count > 1)
                    throw new AggregateException("支吊架写入失败且回滚或缓存清理未完成，请检查模型。", errors);
                throw new InvalidOperationException("支吊架写入失败，已回滚本次写入：" + error.Message, error);
            }
        }

        private static void Retain(BMECObject support, int cacheKey, Action<string> log)
        {
            if (support != null && cacheKey < 0) unrecovered.Add(support);
            log("回滚失败，保留对象所有权；请按上方实例/元素ID检查残留。");
        }
    }
}
