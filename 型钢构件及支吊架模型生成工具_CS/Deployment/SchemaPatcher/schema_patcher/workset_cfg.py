"""Plan the portable SteelSectionProbe registration without re-encoding the CFG."""
import re

from .features import ADD, CONFLICT, INSTALLED, MODIFY, Item
from .xmlspan import Patch, XmlFormatError, apply_patches


WORKSET_CFG = "workset_cfg"
_LEGACY_CONDITION = "%if exists ($(CINF_USERS_PLUGINS)SteelSectionProbe.dll)"
_MODELER_CONDITION = ('%if defined (OpenPlant_Product) && ($(OpenPlant_Product) == "Modeler")'
                      ' && exists ($(CINF_USERS_PLUGINS)SteelSectionProbe.dll)')
_BLOCK = """# WorkSet-local SteelSectionProbe add-in.
CINF_USERS_PLUGINS = $(_USTN_WORKSETROOT)UsersPlugins/
{condition}
    %level User
    MS_ADDINPATH < $(CINF_USERS_PLUGINS)
    %level WorkSet
    MS_MDLAPPS < $(CINF_USERS_PLUGINS)
    MS_DGNAPPS > $(CINF_USERS_PLUGINS)SteelSectionProbe.dll
%endif""".format(condition=_MODELER_CONDITION)
_REGISTRATION = re.compile(
    rb"(?i)^(?:CINF_USERS_PLUGINS\b|(?:MS_ADDINPATH|MS_MDLAPPS|MS_DGNAPPS)\b.*(?:SteelSectionProbe|UsersPlugins|CINF_USERS_PLUGINS))"
)


class WorkSetDocument:
    def __init__(self, data):
        if b"\x00" in data:
            raise XmlFormatError("工作集 CFG 含空字节。请使用 UTF-8 或本机 ANSI 文本配置。")
        self.data = data
        self.newline = "\r\n" if b"\r\n" in data else "\n"

    def apply(self, patches):
        return apply_patches(self.data, patches, self.newline)

    def line_of(self, offset):
        return self.data.count(b"\n", 0, offset) + 1


def plan_autoload(feature, doc, name):
    # Strip comments and indentation only for comparison. Keep the original bytes for writing.
    data = doc.data
    block_lines = [line.strip() for line in _BLOCK.encode("ascii").splitlines()[1:]]
    legacy_lines = block_lines.copy()
    legacy_lines[1] = _LEGACY_CONDITION.encode("ascii")
    content = data[3:] if data.startswith(b"\xef\xbb\xbf") else data
    lines = [(line.partition(b"#")[0].strip(), index)
             for index, line in enumerate(content.splitlines(), 1)]
    active = [(line, index) for line, index in lines if line]
    size = len(block_lines)
    registrations = sum(bool(_REGISTRATION.match(line)) for line, _ in active)
    target = name + " / SteelSectionProbe 自动加载"
    # Appending inside an unfinished conditional could make the registration unreachable.
    depth = 0
    installed_at = None
    legacy_at = None
    for offset, (line, index) in enumerate(active):
        if depth == 0 and _REGISTRATION.match(line):
            candidate = [value for value, _ in active[offset:offset + size]]
            if candidate == block_lines:
                installed_at = index
            elif candidate == legacy_lines:
                legacy_at = active[offset + 1][1]
        directive = re.match(rb"%\s*(if\w*|endif)\b", line, re.IGNORECASE)
        if directive:
            depth += -1 if directive[1].lower() == b"endif" else 1
            if depth < 0:
                break
    if depth:
        return Item(feature, WORKSET_CFG, target, CONFLICT, "CFG 条件块未正确闭合，停止写入。")
    if installed_at is not None and registrations == 4:
        item = Item(feature, WORKSET_CFG, target, INSTALLED, "已配置仅在 OpenPlant Modeler 中自动加载。")
        item.original_line = installed_at
        return item
    if legacy_at is not None and registrations == 4:
        physical_lines = data.splitlines(keepends=True)
        legacy = legacy_lines[1]
        offset = sum(map(len, physical_lines[:legacy_at - 1])) + physical_lines[legacy_at - 1].index(legacy)
        patch = Patch(offset, len(legacy), _MODELER_CONDITION)
        return Item(feature, WORKSET_CFG, target, MODIFY, "将旧版自动加载限制到 OpenPlant Modeler。",
                    [patch], [_MODELER_CONDITION])
    if registrations:
        return Item(feature, WORKSET_CFG, target, CONFLICT, "已有不同或重复的插件注册，请核对后再写入。")
    prefix = "\n" if not data or data.endswith(b"\n") else "\n\n"
    insertion = prefix + _BLOCK + "\n"
    return Item(feature, WORKSET_CFG, target, ADD, "添加工作集相对路径和自动加载配置。",
                [Patch(len(data), 0, insertion)], [_BLOCK])
