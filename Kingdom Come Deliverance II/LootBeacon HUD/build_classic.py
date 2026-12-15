"""Build the classic Loot Beacon update from the original local backup."""

import argparse
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from build import BASE_PAK_HASHES, LUA, replace_once, replace_section


PROJECT = Path(__file__).resolve().parent
CHECKED_LABELS = {
    "chineses_xml.pak": ("已标记为已检查", "已恢复为未检查"),
    "english_xml.pak": ("Marked as checked", "Marked as unchecked"),
    "vietnamese_xml.pak": ("Đã đánh dấu là đã kiểm tra", "Đã bỏ đánh dấu kiểm tra"),
}
CHINESE_MESSAGES = {
    "found_corpse_suffix": "具尸体",
    "found_custom_suffix": "处交互点",
    "not_found": "附近没有可搜刮的目标",
    "not_found_items": "附近没有可拾取的物品",
    "not_found_corpses": "附近没有可搜刮的尸体",
}


def patch_config(text):
    text = replace_once(
        text,
        '    local command = string.format("bind %s loot_beacon_activate", self.keyBinding)',
        '''    local key = self.keyBinding
    if key == "`" or key == "~" then key = "tilde" end
    local scan = key:lower() == "tilde" and "loot_beacon_scan_tilde" or "loot_beacon_activate"
    local command = string.format("bind %s %s", key, scan)''',
    )
    hotkey = (PROJECT / "scan_hotkey.lua").read_text(encoding="utf-8-sig").rstrip()
    return replace_once(text, "\nreturn LootBeacon.Config", f"\n{hotkey}\n\nreturn LootBeacon.Config")


def patch_commands(text):
    marker = "    -- Command to activate illegal item highlights only"
    return replace_once(text, marker, '''    self:registerCommand("loot_beacon_scan_tilde",
        "LootBeacon.Config:scanFromTilde()",
        "Scan with the physical key above Tab")

''' + marker)


def patch_highlighter(text):
    text = replace_once(text, "markerLabelZOffset = 0.82,", "markerLabelZOffset = 0.48,")
    # The recorded entity owns these slots. A recycled ID must never redirect
    # position queries, particle swaps, or FreeSlot to its replacement.
    text = replace_once(text, """        if ok then
            if live then
                entry.entity = live
            end
            return live
        end""", """        if ok and live == entry.entity then return live end
        return nil""")
    text = replace_once(text, "self:getLiveEntity(data) or data.entity", "self:getLiveEntity(data)")
    text = replace_once(text, "    table.remove(self.highlightedEntities, index)",
                        """    data.removed = true
    if self.focusedEntry == data then self.focusedEntry = nil end
    table.remove(self.highlightedEntities, index)""")
    text = replace_once(text, "    self.focusedEntry = nil\n    self.isActive = false",
                        "    self:clearClassicLabels()\n    self.isActive = false")
    text = replace_once(text, "    end\nend\n\nfunction LootBeacon.Highlighter:startCleanupMonitor()",
                        """    end
    if #self.highlightedEntities == 0 then self:removeAllHighlights() end
end

function LootBeacon.Highlighter:startCleanupMonitor()""")
    for method, output in (("activateHighlights", "showHighlightResults"),
                           ("activateIllegalHighlights", "showIllegalHighlightResults")):
        header = f"function LootBeacon.Highlighter:{method}()\n"
        text = replace_once(text, header, header + "    if not player then return end\n")
        notification = f"    LootBeacon.UIManager:{output}(counts)\n"
        text = replace_once(text, notification, notification + """    if counts.total == 0 then
        self:removeAllHighlights()
        return counts
    end
""")
    timer = "    self:startWorldMarkerMonitor()"
    if text.count(timer) != 2:
        raise ValueError("Expected both scan entry points")
    text = text.replace(timer, "    self.classicMarkerFrameId = nil\n" + timer)
    text = replace_once(text, "getItemPickabilityInfo(entity)", "getItemPickabilityInfo(entity, false)")
    custom_filter = (PROJECT / "classic_custom_targets.lua").read_text(encoding="utf-8-sig").rstrip()
    skip = "function LootBeacon.Highlighter:shouldSkipBeforeHighlight(entity, kind)"
    text = replace_once(
        text,
        skip + "\n    if not entity then\n        return true\n    end",
        custom_filter + "\n\n" + skip + """
    if not entity then
        return true
    end
    if kind == "custom" and self:isCustomTargetUnavailable(entity) then
        return true
    end""",
    )
    text = replace_once(
        text, """        self:rememberEmptyEntity(entity)
        return true
    end

    -- Some corpses expose only Actor:HasItemsInInventory""",
        """        -- A custom container may refill while retaining its entity ID.
        if kind ~= "custom" then self:rememberEmptyEntity(entity) end
        return true
    end

    -- Some corpses expose only Actor:HasItemsInInventory""",
    )
    text = replace_once(
        text, """        if entry.emptyInventoryChecks >= 2 then
            self:rememberEmptyEntity(entity)
            return true
        end
        return false
    end

    if state == false then""",
        """        if entry.emptyInventoryChecks >= 2 then
            if entry.kind ~= "custom" then self:rememberEmptyEntity(entity) end
            return true
        end
        return false
    end

    if state == false then""",
    )
    corpse_inventory = (PROJECT / "classic_corpse_inventory.lua").read_text(encoding="utf-8-sig").rstrip()
    text = replace_section(
        text, "-- Corpse inventory in retail KCD2 can look empty",
        "function LootBeacon.Highlighter:confirmEmpty(", corpse_inventory + "\n\n",
    )
    text = replace_once(
        text, '    if entry.kind == "custom" and self:isInventoryBackedCustom(entity) and self:confirmEmpty(entry, entity) then\n        return false\n    end',
        '''    if entry.kind == "custom" then
        if self:isCustomTargetUnavailable(entity) then return false end
        if self:isInventoryBackedCustom(entity) and self:confirmEmpty(entry, entity) then
            return false
        end
    end''',
    )

    text = replace_section(text, "function LootBeacon.Highlighter:getFocusedMarkerEntry()",
                           "function LootBeacon.Highlighter:toggleFocusedCheckedState()")
    text = replace_section(text, "    local entry = self.focusedEntry\n", '    if entry.kind == "herb_static" then',
                           """    local entry = self.focusedEntry
    if not entry or self:getSubmittedFocus() ~= entry then return false end

""")
    for indent in ("        ", "    "):
        line = f"\n{indent}entry.checked = targetChecked\n"
        text = replace_once(text, line, line + f"{indent}LootBeacon.UIManager:showCheckedState(targetChecked)\n")
    renderer = (PROJECT / "classic_display.lua").read_text(encoding="utf-8-sig").rstrip()
    return replace_section(text, "function LootBeacon.Highlighter:drawWorldMarker(",
                           "function LootBeacon.Highlighter:startWorldMarkerMonitor()",
                           renderer + "\n\n")


def patch_detector(text):
    debug_start = """    -- Debug separator start
    LootBeacon.Logger:debug("==============1===============")
    LootBeacon.Logger:debug("Entity: %s", tostring(entity))
    LootBeacon.Logger:debug("Entity Name: %s", self:getEntityName(entity))
    LootBeacon.Logger:debug("Entity Class: %s", tostring(entity.class))"""
    text = replace_once(text, debug_start + "\n\n", "")
    text = replace_once(text, "    -- Initialize metadata for this entity",
                        """    if LootBeacon.Config.logLevel == LootBeacon.Logger.LOG_LEVEL_DEBUG then
        LootBeacon.Logger:debug("Entity %s (%s, %s)", tostring(entity), self:getEntityName(entity), tostring(entity.class))
    end

    -- Initialize metadata for this entity""")
    text = replace_once(text, """    -- Debug separator end - only one place
    LootBeacon.Logger:debug("==============1===============")
""", "")
    text = replace_once(text, "getItemPickabilityInfo(pickableItem)",
                        "getItemPickabilityInfo(pickableItem, checkOwnership)")
    text = replace_once(text, """    -- Get item name for logs
    local itemName = ItemManager.GetItemName(itemEntity.class) or "unknown"
    local itemUIName = pickableItem.item:GetUIName() or ""

    LootBeacon.Logger:debug("Checking item: %s, UI name: %s", itemName, itemUIName)""",
                        """    local itemUIName = pickableItem.item:GetUIName() or ""
    local itemName
    if checkOwnership ~= false and LootBeacon.Config.logLevel == LootBeacon.Logger.LOG_LEVEL_DEBUG then
        itemName = ItemManager.GetItemName(itemEntity.class) or "unknown"
        LootBeacon.Logger:debug("Checking item: %s, UI name: %s", itemName, itemUIName)
    end""")
    for message in ("Item %s is not pickupable by player, skipping", "Item %s requires stealing",
                    "Item %s is NPC only, skipping", "Item %s is being used, skipping"):
        old = f'LootBeacon.Logger:debug("{message}", itemName)'
        text = replace_once(text, old, f"if itemName then {old} end")
    return replace_once(text, "if pickableItem.item:CanSteal(player.id) then",
                        "if checkOwnership ~= false and pickableItem.item:CanSteal(player.id) then")


def patch_ui(text):
    marker = "function LootBeacon.UIManager:showNotification(message)"
    return replace_once(text, marker, '''function LootBeacon.UIManager:showCheckedState(checked)
    if LootBeacon.Config.showMessage then
        local key = checked and "@ui_loot_beacon_marked_checked" or "@ui_loot_beacon_marked_unchecked"
        self:showNotification(key)
    end
end

''' + marker)


def patch_particles(data):
    particles = ET.fromstring(data)
    for effect in particles:
        name = effect.attrib["Name"]
        if name.startswith("pillar_"):
            values = ("26", "1.2", "1.9") if name.endswith("_ultra") else ("18", "1.05", "1.45")
            effect.find("Params").attrib.update(zip(("Count", "ParticleLifeTime", "Speed"), values))
    return ET.tostring(particles, encoding="utf-8")


def patch_pak(path):
    payload = path.read_bytes()
    if sha256(payload).hexdigest() not in BASE_PAK_HASHES:
        raise ValueError("Input PAK must be an original, reviewed Loot Beacon Enhanced backup")
    lua = {
        LUA + "config.lua": patch_config,
        LUA + "command_registry.lua": patch_commands,
        LUA + "entity_detector.lua": patch_detector,
        LUA + "highlighter.lua": patch_highlighter,
        LUA + "ui_manager.lua": patch_ui,
    }
    buffer = BytesIO()
    with ZipFile(BytesIO(payload)) as source, ZipFile(buffer, "w") as target:
        for member in source.infolist():
            data = source.read(member)
            if member.filename in lua:
                data = lua[member.filename](data.decode("utf-8-sig")).encode("utf-8")
            elif member.filename == "Libs/Particles/loot_beacon.xml":
                data = patch_particles(data)
            target.writestr(member, data)
    return buffer.getvalue()


def patch_locale(path):
    language = path.name.lower()
    if language not in CHECKED_LABELS:
        return path.read_bytes()
    buffer = BytesIO()
    with ZipFile(path) as source, ZipFile(buffer, "w") as target:
        for member in source.infolist():
            data = source.read(member)
            if member.filename == "Loot_Beacon_Text.xml":
                table = ET.fromstring(data)
                if language == "chineses_xml.pak":
                    for row in table:
                        key = (row[0].text or "").removeprefix("ui_loot_beacon_")
                        if key in CHINESE_MESSAGES:
                            row[2].text = CHINESE_MESSAGES[key]
                for suffix, english, localized in zip(
                    ("marked_checked", "marked_unchecked"), CHECKED_LABELS["english_xml.pak"], CHECKED_LABELS[language]
                ):
                    row = ET.SubElement(table, "Row")
                    for text in (f"ui_loot_beacon_{suffix}", english, localized):
                        ET.SubElement(row, "Cell").text = text
                data = ET.tostring(table, encoding="utf-8", xml_declaration=True)
            target.writestr(member, data)
    return buffer.getvalue()


def build(source, output):
    content = {
        "mod.manifest": (source / "mod.manifest").read_bytes(),
        "Data/loot_beacon.pak": patch_pak(source / "Data/loot_beacon.pak"),
    }
    config = (source / "mod.cfg").read_bytes()
    for old, new in ((b"loot_beacon_set_log_level =1", b"loot_beacon_set_log_level =2"),
                     (b"Key binding for highlight activation (y is default)",
                      b"Scan key: Y.")):
        if config.count(old) == 1:
            config = config.replace(old, new, 1)
    content["mod.cfg"] = config
    for locale in sorted((source / "Localization").glob("*_xml.pak")):
        content[f"Localization/{locale.name}"] = patch_locale(locale)
    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(output, "w") as package:
        for name, data in content.items():
            package.writestr(ZipInfo(f"loot_beacon/{name}"), data, compress_type=ZIP_DEFLATED)
    return content["Data/loot_beacon.pak"]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Original Loot Beacon Enhanced mod folder")
    parser.add_argument("output", type=Path, help="Classic ZIP path")
    args = parser.parse_args()
    pak = build(args.source, args.output)
    print(args.output)
    print("Package SHA-256:", sha256(args.output.read_bytes()).hexdigest())
    print("Data PAK SHA-256:", sha256(pak).hexdigest())
