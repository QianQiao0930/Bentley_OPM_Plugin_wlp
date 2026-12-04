"""ISO 位号与材料分组。复用工作集现有的仪表样式。"""
import re

from .features import ADD, CONFLICT, ERROR, INSTALLED, MODIFY, SURFACE_CLASS, Item
from .xmlspan import Document, Patch, child, clone_text, same_structure, set_text, to_element

STYLE = "STYLE"
REPORT = "REPORT"
PCF = "PCF"
STYLE_FILES = {STYLE: "style.xml", REPORT: "rep_sortgroups.txt", PCF: "pcf.ini"}
LABEL = "增加外贴式仪表"
TAG_NAME = "Surface Instrument Tags"
TAG_ID = "b015d2fa-f93e-4274-a8ef-c3aa07c67245"
LABEL_STYLE_FIELDS = ("type", "cellName", "flags", "PlaceLabel")
CLASS_FILTER = "EC_CLASS=" + SURFACE_CLASS
UTF16 = {b"\xff\xfe": "utf-16-le", b"\xfe\xff": "utf-16-be"}
XML_ENCODING = re.compile(r"^\ufeff?<\?xml[^?]*?\bencoding\s*=\s*(['\"])([^'\"]+)\1", re.I)


class StyleDocument(Document):
    def __init__(self, data, name):
        self.encoding = UTF16.get(data[:2])
        self.original_declaration = None
        if self.encoding:
            text = data.decode(self.encoding)
            declaration = XML_ENCODING.match(text)
            if declaration:
                self.original_declaration = declaration[0]
                text = text[:declaration.start(2)] + "utf-8" + text[declaration.end(2):]
            data = text.encode("utf-8")
        super().__init__(data, name)

    def apply(self, patches):
        data = super().apply(patches)
        if not self.encoding:
            return data
        text = data.decode("utf-8")
        if self.original_declaration:
            text = XML_ENCODING.sub(lambda _: self.original_declaration, text, count=1)
        return text.encode(self.encoding)


class ReportDocument:
    def __init__(self, data):
        self.encoding = UTF16.get(data[:2], "latin-1")
        self.text = data.decode(self.encoding)

    def line_of(self, offset):
        return self.text.count("\n", 0, offset) + 1

    def apply(self, patches):
        text = self.text
        for patch in sorted(patches, key=lambda p: p.offset, reverse=True):
            text = text[:patch.offset] + patch.text + text[patch.offset + patch.length:]
        return text.encode(self.encoding)


def _entries(node):
    for sub in node.children:
        if sub.local == "entry" and not sub.ns:
            yield sub
        yield from _entries(sub)


def _value(node, name):
    field = child(node, name, "")
    return field.text if field is not None else None


def _label_plan(doc):
    target = "Surface Instrument Tags / Support Tag Labels"
    entries = list(_entries(doc.root))
    instruments = [e for e in entries if _value(e, "name") == "Instrument Tags" and _value(e, "include") == "EC_CLASS=GAUGE"]
    supports = [e for e in entries if _value(e, "name") == "Support Tag Labels" and _value(e, "include") == "IE_TYPE=CT_SUPPORT"]
    if doc.root.local != "isoConfig" or len(instruments) != 1 or len(supports) != 1:
        return Item(LABEL, STYLE, target, ERROR, "缺少唯一的原有仪表标签或支架标签。")
    instrument = instruments[0]
    exclude = child(supports[0], "exclude", "")
    if exclude is None or (exclude.text.strip() and exclude.text != CLASS_FILTER):
        return Item(LABEL, STYLE, target, CONFLICT, "支架标签已有其他排除条件，需人工合并。")
    edits = {"id": TAG_ID, "name": TAG_NAME, "include": CLASS_FILTER, "text": "$(IE_TAG)", "exclude": ""}
    fields = {key: child(instrument, key, "") for key in edits}
    if any(node is None for node in fields.values()):
        return Item(LABEL, STYLE, target, ERROR, "原有仪表标签字段不完整。")
    fragment = clone_text(doc, instrument, {node: edits[key] for key, node in fields.items()})
    existing = [e for e in entries if _value(e, "id") == TAG_ID or _value(e, "name") == TAG_NAME]
    if len(existing) > 1:
        return Item(LABEL, STYLE, target, CONFLICT, "存在多个外贴式仪表标签。")
    differences = []
    if existing:
        actual = to_element(clone_text(doc, existing[0]), "")
        expected = to_element(fragment, "")
        for name in LABEL_STYLE_FIELDS:
            actual_field = actual.find(name)
            expected_field = expected.find(name)
            if actual_field is None or expected_field is None or len(actual_field) or len(expected_field):
                continue
            actual_value = (actual_field.text or "").strip()
            expected_value = (expected_field.text or "").strip()
            if actual_value != expected_value:
                differences.append("%s（现有 %r，模板 %r）" % (name, actual_value, expected_value))
                actual_field.text = expected_field.text
        if not same_structure(actual, expected):
            return Item(LABEL, STYLE, target, CONFLICT,
                        "外贴式仪表标签的关键字段或节点结构与预期不一致。")
    patches, details = [], []
    if not existing:
        patches.append(Patch(instrument.end, 0, fragment))
        details.append(fragment)
    if exclude.text != CLASS_FILTER:
        patches.append(set_text(doc, exclude, CLASS_FILTER))
        details.append("Support Tag Labels / exclude → " + CLASS_FILTER)
    message = "外贴式仪表沿用既有仪表位号样式。"
    if differences:
        message = "提示：保留项目现有标签样式。与模板不同的字段：%s。" % "、".join(differences)
    return Item(LABEL, STYLE, target, MODIFY if patches else INSTALLED, message, patches, details)


def _report_plan(doc):
    target = "FITTINGS / " + CLASS_FILTER
    groups = list(re.finditer(r"^(?:\ufeff|\xef\xbb\xbf)?[ \t]*SORTGROUP[ \t]*=[ \t]*(\w+)[ \t]*(\r?\n|\Z)",
                              doc.text, re.I | re.M))
    fittings = next((i for i, g in enumerate(groups) if g[1].upper() == "FITTINGS"), None)
    supports = next((i for i, g in enumerate(groups) if g[1].upper() == "SUPPORTS"), None)
    if fittings is None or supports is None or fittings >= supports:
        return Item(LABEL, REPORT, target, ERROR, "缺少位于 SUPPORTS 之前的 FITTINGS。")
    group = groups[fittings]
    rules = list(re.finditer(r"^[ \t]*RULE[ \t]*=[^\r\n]*\bSSP_SURFACE_INSTRUMENT\b[^\r\n]*", doc.text, re.I | re.M))
    if rules:
        exact = re.fullmatch(r"[ \t]*RULE[ \t]*=[ \t]*EC_CLASS[ \t]*=[ \t]*SSP_SURFACE_INSTRUMENT[ \t]*", rules[0][0], re.I)
        if len(rules) != 1 or not exact or not group.end() <= rules[0].start() < groups[fittings + 1].start():
            return Item(LABEL, REPORT, target, CONFLICT, "已有分组规则引用外贴式仪表，需人工核对。")
        return Item(LABEL, REPORT, target, INSTALLED, "外贴式仪表已归入 Fittings。")
    rule = "  RULE = " + CLASS_FILTER
    return Item(LABEL, REPORT, target, ADD, "在 SUPPORTS 前将外贴式仪表归入 Fittings。",
                [Patch(group.end(), 0, rule + group[2])], [rule])


def plan_style(docs):
    pcf = docs[PCF].text
    if not re.search(r"^[ \t]*GAUGE\*\*[ \t]*=[ \t]*INSTRUMENT-DIAL", pcf.lstrip("\ufeff\xef\xbb\xbf"), re.I | re.M):
        return [Item(LABEL, PCF, "GAUGE**", ERROR, "所选样式缺少既有 GAUGE 仪表符号。")]
    return [_label_plan(docs[STYLE]), _report_plan(docs[REPORT])]
