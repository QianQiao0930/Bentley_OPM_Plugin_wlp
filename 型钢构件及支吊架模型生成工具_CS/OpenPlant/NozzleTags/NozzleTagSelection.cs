using System.Collections.Generic;

namespace SteelSectionProbe
{
    internal sealed class NozzleTagSelection
    {
        internal List<EquipmentNozzleTags> Equipment { get; } = new List<EquipmentNozzleTags>();
        internal int NozzleCount { get; set; }
        internal bool CanWrite { get; set; }
    }

    internal sealed class EquipmentNozzleTags
    {
        public string Tag { get; }
        public List<NozzleTagItem> Nozzles { get; } = new List<NozzleTagItem>();
        public string Summary => Nozzles.Count == 0 ? "没有关联的管嘴" : $"管嘴 {Nozzles.Count} 个";

        internal EquipmentNozzleTags(string tag) { Tag = tag; }
    }

    internal sealed class NozzleTagItem
    {
        public string Number { get; }
        public string Tag { get; }

        internal NozzleTagItem(string number, string tag)
        {
            Number = string.IsNullOrWhiteSpace(number) ? "—" : number;
            Tag = string.IsNullOrWhiteSpace(tag) ? "—" : tag;
        }
    }
}
