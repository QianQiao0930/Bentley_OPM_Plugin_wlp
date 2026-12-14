extern alias NativeOPM;
using System;
using System.Collections.Generic;
using Bentley.DgnPlatformNET;
using Bentley.DgnPlatformNET.Elements;
using Bentley.EC.Persistence;
using Bentley.ECObjects.Instance;
using Bentley.ECObjects.Schema;
using Bentley.MstnPlatformNET;
using Bentley.OpenPlant.Modeler.Api;
using SteelSectionProbe.PipeAlignment;
using NativeElementRef = NativeOPM::Bentley.DgnPlatform.ElementRefBase;
using NativeModelRef = NativeOPM::Bentley.DgnPlatform.DgnModelRef;

namespace SteelSectionProbe
{
    internal static class NozzleTagRefresh
    {
        private const string Ownership = "EQUIPMENT_HAS_NOZZLE";

        private sealed class Change
        {
            internal IECInstance Nozzle;
            internal string EquipmentId;
            internal string EquipmentTag;
            internal string NewTag;
        }

        internal static void Run()
        {
            try { NotificationManager.OutputPrompt(RefreshSelected()); }
            catch (Exception error)
            {
                NotificationManager.OutputPrompt("管嘴位号刷新失败：" + error.Message);
            }
        }

        internal static NozzleTagSelection ReadSelection()
        {
            var result = new NozzleTagSelection();
            var model = Session.Instance.GetActiveDgnModel();
            if (model == null || SelectionSetManager.NumSelected() == 0) return result;

            var api = BMECApi.Instance;
            IntPtr activeModel = ModelPointer(model);
            result.CanWrite = CanWrite(api);
            foreach (var equipment in SelectedEquipment(api, activeModel))
            {
                string tag = Read(equipment, "NAME");
                if (string.IsNullOrWhiteSpace(tag)) result.CanWrite = false;
                var item = new EquipmentNozzleTags(string.IsNullOrWhiteSpace(tag) ? "设备未设置位号" : tag);
                foreach (var nozzle in RelatedNozzles(api, equipment, activeModel))
                {
                    VerifyOwner(api, nozzle, equipment.InstanceId);
                    string number = Read(nozzle, "NUMBER");
                    if (!string.IsNullOrWhiteSpace(number))
                        number = Read(nozzle, "DEVICE_TYPE_CODE") + number;
                    item.Nozzles.Add(new NozzleTagItem(number, Read(nozzle, "NAME")));
                }
                result.NozzleCount += item.Nozzles.Count;
                result.Equipment.Add(item);
            }
            return result;
        }

        internal static string RefreshSelected()
        {
            if (!LicenseService.IsActivated) throw new InvalidOperationException("请先激活软件。");
            var model = Session.Instance.GetActiveDgnModel();
            if (model == null || SelectionSetManager.NumSelected() == 0)
                throw new InvalidOperationException("请先选中活动模型中需要刷新管嘴位号的设备。");

            var api = BMECApi.Instance;
            if (!CanWrite(api))
                throw new InvalidOperationException("此命令适用于独立模式下可编辑的活动模型。");

            IntPtr activeModel = ModelPointer(model);
            var targetTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var changes = new List<Change>();
            int equipmentCount = 0;
            int nozzleCount = 0;
            foreach (var equipment in SelectedEquipment(api, activeModel))
            {
                equipmentCount++;
                string equipmentTag = Read(equipment, "NAME");
                if (string.IsNullOrWhiteSpace(equipmentTag))
                    throw new InvalidOperationException("所选设备缺少位号，请先设置设备位号。");
                foreach (var original in RelatedNozzles(api, equipment, activeModel))
                {
                    var nozzle = api.FindAllInformationOnInstance(original);
                    VerifyOwner(api, nozzle, equipment.InstanceId);
                    nozzleCount++;
                    string oldTag = Read(original, "NAME");
                    string oldEquipmentTag = Read(original, "EQUIPMENT_TAG");
                    SetOwnerTag(nozzle, equipmentTag);
                    string newTag = CalculateTag(nozzle);
                    if (!(newTag == equipmentTag || newTag.StartsWith(equipmentTag + "-", StringComparison.Ordinal)))
                        throw new InvalidOperationException(
                            $"管嘴 {oldTag} 位号校验失败。所选设备为 {equipmentTag}，按 WorkSet 规则算得 {newTag}。");
                    if (!targetTags.Add(newTag))
                        throw new InvalidOperationException("所选设备的管嘴将产生重复位号：" + newTag);
                    if (oldTag == newTag && oldEquipmentTag == equipmentTag) continue;

                    var existing = api.FindInstance(nozzle.ClassDefinition, true, "NAME", newTag, false);
                    if (existing != null && existing.InstanceId != nozzle.InstanceId)
                        throw new InvalidOperationException("活动图纸中已存在管嘴位号：" + newTag);
                    changes.Add(new Change
                    {
                        Nozzle = nozzle,
                        EquipmentId = equipment.InstanceId,
                        EquipmentTag = equipmentTag,
                        NewTag = newTag
                    });
                }
            }

            if (changes.Count > 0) Commit(api, changes, activeModel);
            return nozzleCount == 0
                ? "所选设备没有关联的管嘴。"
                : $"管嘴位号检查完成。设备 {equipmentCount} 台，管嘴 {nozzleCount} 个，已更新 {changes.Count} 个。";
        }

        private static unsafe IntPtr ModelPointer(DgnModel model)
        {
            return (IntPtr)DgnModelRef.GetNativeDgnModelRefP(model, false);
        }

        private static bool CanWrite(BMECApi api)
        {
            return !api.IsActiveModelReadOnly() && !api.isConnectedToiModelHub;
        }

        private static List<IECInstance> SelectedEquipment(BMECApi api, IntPtr activeModel)
        {
            var selected = new List<IECInstance>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            uint count = SelectionSetManager.NumSelected();
            for (uint index = 0; index < count; index++)
            {
                Element element = null;
                DgnModelRef reference = null;
                if (SelectionSetManager.GetElement(index, ref element, ref reference) != StatusInt.Success
                    || element == null || element.GetNativeDgnModelRef() != activeModel)
                    throw new InvalidOperationException("请选择活动模型内的设备。");

                var equipment = LoadEquipment(api, element, activeModel);
                if (equipment == null || !api.InstanceDefinedAsClass(equipment, "EQUIPMENT", true))
                    throw new InvalidOperationException("选择集中含有其他类型的元素，请仅选择设备本体。");
                if (seen.Add(equipment.InstanceId)) selected.Add(equipment);
            }
            return selected;
        }

        private static unsafe IECInstance LoadEquipment(BMECApi api, Element element, IntPtr model)
        {
            return api.LoadInstanceWithAllRelationships(
                (NativeElementRef*)element.GetNativeElementRef(), (NativeModelRef*)model);
        }

        private static IEnumerable<IECInstance> RelatedNozzles(BMECApi api, IECInstance equipment, IntPtr model)
        {
            var related = api.GetRelatedInstances(equipment, Ownership, true, true);
            if (related == null) yield break;
            foreach (IECInstance nozzle in related)
                yield return Reload(api, nozzle, model);
        }

        private static unsafe IECInstance Reload(BMECApi api, IECInstance source, IntPtr activeModel)
        {
            if (source == null || !api.GetElementRefInfo(out var model, out var element, out _, source)
                || element == null || (IntPtr)model != activeModel)
                throw new InvalidOperationException("设备所关联的管嘴不在活动模型内，或无法读取。");

            var nozzle = api.LoadInstanceWithAllRelationships(element, model);
            if (nozzle == null || nozzle.InstanceId != source.InstanceId
                || !api.InstanceDefinedAsClass(nozzle, "NOZZLE", true))
                throw new InvalidOperationException("无法读取原有管嘴实例。");
            return nozzle;
        }

        private static void VerifyOwner(BMECApi api, IECInstance nozzle, string equipmentId)
        {
            var owners = api.GetRelatedInstances(nozzle, Ownership, false, true);
            if (owners == null || owners.Count != 1 || owners[0]?.InstanceId != equipmentId)
                throw new InvalidOperationException("无法确认管嘴的唯一所属设备：" + Read(nozzle, "NAME"));
        }

        private static string Read(IECInstance instance, string property)
        {
            return instance.GetPropertyValue(property)?.StringValue ?? string.Empty;
        }

        private static void SetOwnerTag(IECInstance nozzle, string equipmentTag)
        {
            var value = nozzle.GetPropertyValue("EQUIPMENT_TAG");
            if (value == null)
                throw new InvalidOperationException("管嘴缺少所属设备位号属性。");
            // Supply the name of the verified owner without evaluating the cached relationship again.
            if (value is IECCalculatedStringPropertyValue calculated)
            {
                calculated.SetInternalStringValue(equipmentTag);
                calculated.State = CalculatedPropertyState.DoNotCalculate;
            }
            else if (value is IECCalculatedPropertyValue calculation)
            {
                calculation.State = CalculatedPropertyState.DoNotCalculate;
                value.StringValue = equipmentTag;
                calculation.State = CalculatedPropertyState.DoNotCalculate;
            }
            else
            {
                value.StringValue = equipmentTag;
            }

            if (value.StringValue != equipmentTag)
                throw new InvalidOperationException($"管嘴所属设备位号仍为 {value.StringValue}，预期为 {equipmentTag}。");
        }

        private static string CalculateTag(IECInstance nozzle)
        {
            if (!(nozzle.GetPropertyValue("NAME") is IECCalculatedPropertyValue calculated))
                throw new InvalidOperationException("当前 WorkSet 未定义管嘴位号计算规则。");
            calculated.State = CalculatedPropertyState.NotCalculatedYet;
            string result = calculated.StringValue;
            if (calculated.State != CalculatedPropertyState.Calculated || string.IsNullOrWhiteSpace(result))
                throw new InvalidOperationException("无法根据当前 WorkSet 重算完整管嘴位号。");
            // Persist the result of this calculation. The state belongs to this in-memory property value.
            calculated.State = CalculatedPropertyState.DoNotCalculate;
            return result;
        }

        private static void Commit(BMECApi api, List<Change> changes, IntPtr activeModel)
        {
            var mark = PipeUndoScope.Begin();
            Exception failure = null;
            try
            {
                using (var pending = new ChangeSet())
                {
                    foreach (var change in changes)
                        pending.Add(change.Nozzle, ChangeSetElementState.Modified);
                    api.BMPersistenceService.CommitChangeSet(api.Connection, pending);
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
            try { PipeUndoScope.End(); }
            catch (Exception error)
            {
                failure = failure == null ? error : new AggregateException(failure, error);
            }

            if (failure == null)
            {
                try
                {
                    foreach (var change in changes)
                    {
                        var saved = Reload(api, change.Nozzle, activeModel);
                        VerifyOwner(api, saved, change.EquipmentId);
                        if (Read(saved, "EQUIPMENT_TAG") != change.EquipmentTag || Read(saved, "NAME") != change.NewTag)
                            throw new InvalidOperationException("写入后核对失败，预期管嘴位号为 " + change.NewTag + "。");
                    }
                    return;
                }
                catch (Exception error) { failure = error; }
            }
            try { PipeUndoScope.Cancel(mark); }
            catch (Exception rollback)
            {
                throw new InvalidOperationException(failure.Message + " 自动撤销失败：" + rollback.Message, failure);
            }
            throw new InvalidOperationException(failure.Message + " 本次修改已撤销。", failure);
        }
    }
}
