"""Build the standalone Loot Beacon HUD mod from a reviewed Loot Beacon Enhanced baseline."""

import argparse
import hashlib
import io
from pathlib import Path
import re
from zipfile import ZIP_DEFLATED, ZipFile


BASE_PAK_HASHES = {
    "644a8787137e487cc6848d8b187d8d42e91bb7a88035693306172d19dad1051c",  # Stock v1.1.1
    "c67eeb333210749aebe568761418da385dc6b88d4ab7a05d261c19f46a3771e1",  # Localized notifications
}
LUA = "Scripts/LootBeacon/"
BOOTSTRAP = "Scripts/Systems/loot_beacon.lua"
MOD_ID = "loot_beacon_hud"
MOD_NAME = "Loot Beacon HUD"
HUD_LUA = "Scripts/LootBeaconHUD/"
HUD_BOOTSTRAP = f"Scripts/Systems/{MOD_ID}.lua"
VERSION = "0.1.1"


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"Expected one occurrence of {old!r}")
    return text.replace(old, new, 1)


def replace_section(text, start, end, replacement=""):
    first = text.index(start)
    last = text.index(end, first + len(start))
    return text[:first] + replacement + text[last:]


def patch_highlighter(text):
    text = text[text.index("LootBeacon.Highlighter = {"):]
    text = replace_section(
        text, "    -- 5 ms is below", "    focusedEntry",
        """    -- Short scheduling interval; the renderer submits once per available frame ID.
    markerIntervalMs = 5,
    highlightedEntities = {},
    knownEmptyEntities = {},
    checkedEntities = {},
""",
    )
    old_start = "    self:startWorldMarkerMonitor()"
    if text.count(old_start) != 2:
        raise ValueError("Expected both scan entry points")
    text = text.replace(old_start, "    self:prepareMarkerFrame()\n" + old_start)
    for name in ("activateHighlights", "activateIllegalHighlights"):
        header = f"function LootBeacon.Highlighter:{name}()\n"
        text = replace_once(text, header, header + "    if not player then return end\n")
    for name in ("showHighlightResults", "showIllegalHighlightResults"):
        notification = f"    LootBeacon.UIManager:{name}(counts)\n"
        text = replace_once(text, notification, notification + """    if counts.total == 0 then
        self:removeAllHighlights()
        return counts
    end
""")
    text = replace_section(
        text,
        "function LootBeacon.Highlighter:loadEffectOnEntity",
        "function LootBeacon.Highlighter:getCheckedIdentity",
    )
    text = replace_section(
        text, "function LootBeacon.Highlighter:swapEntryParticle",
        "function LootBeacon.Highlighter:getLiveEntity",
        """function LootBeacon.Highlighter:registerMarker(entity, kind, metadata)
    table.insert(self.highlightedEntities, {
        entity = entity,
        entityId = entity.id,
        kind = kind,
        displayClass = entity.class,
        illegal = metadata and (metadata.requires_stealing or metadata.illegal_corpse) or false,
        checked = self:isCheckedEntity(entity),
        emptyInventoryChecks = 0,
        corpseInventoryWasNonEmpty = false
    })
    return true
end

""",
    )
    for kind, option in (
        ("item", "item"), ("corpse", "humanCorpse"), ("animal", "animalCorpse")
    ):
        text = replace_once(
            text,
            f'self:applyEffectToEntity(entity, LootBeacon.Config.{option}ParticleEffectPath, "{kind}", metadata)',
            f'self:registerMarker(entity, "{kind}", metadata)',
        )
    text = replace_once(
        text,
        """self:applyEffectToEntity(
                        entity,
                        LootBeacon.Config.customEntityParticleEffectPath,
                        "custom",
                        metadata)""",
        'self:registerMarker(entity, "custom", metadata)',
    )
    text = replace_once(text, """    local entity = self:getLiveEntity(data) or data.entity
    if entity and data.slots then
        for _, slot in ipairs(data.slots) do
            if slot and slot >= 0 then
                pcall(function() entity:FreeSlot(slot) end)
            end
        end
    end
""", """    if self.focusedEntry == data then self.focusedEntry = nil end
""")
    text = replace_section(
        text, "function LootBeacon.Highlighter:getFocusedMarkerEntry",
        "function LootBeacon.Highlighter:toggleFocusedCheckedState",
    )
    text = replace_section(
        text, "    local entry = self.focusedEntry\n", '    if entry.kind == "herb_static" then',
        """    local entry = self.focusedEntry
    if not entry or self:getFocusedMarkerEntry() ~= entry then return false end

""",
    )
    text = replace_once(text, """    if not self:swapEntryParticle(entry, targetChecked) then
        return false
    end
""", "")
    text = replace_once(
        text,
        """    local entity = self:getLiveEntity(entry)
    if not entity then return false end

    local currentlyChecked""",
        """    local entity = self:getLiveEntity(entry)
    if not entity or self:getCheckedIdentity(entity) ~= entry.focusIdentity then return false end

    local currentlyChecked""",
    )
    text = replace_section(
        text, "function LootBeacon.Highlighter:drawWorldMarker",
        "function LootBeacon.Highlighter:startWorldMarkerMonitor",
    )
    text = replace_section(
        text, "function LootBeacon.Highlighter:adjustParticleOrientation",
        "function LootBeacon.Highlighter:removeAllHighlights",
    )
    return text


def isolate_lua(contents):
    # The original locale resource IDs use ui_loot_beacon_* and are shared
    # verbatim with the existing localization packs.
    contents = re.sub(rb"\bLootBeacon(?=\b|_)", b"LootBeaconHUD", contents)
    return re.sub(rb"\bloot_beacon_(?!hud(?:\b|_))", b"loot_beacon_hud_", contents)


def patch_data(payload):
    if hashlib.sha256(payload).hexdigest() not in BASE_PAK_HASHES:
        raise ValueError("Input PAK does not match a reviewed v1.1.1 baseline")
    edited = io.BytesIO()
    with ZipFile(io.BytesIO(payload)) as source, ZipFile(edited, "w", ZIP_DEFLATED) as target:
        for member in source.namelist():
            contents = source.read(member)
            if member == LUA + "highlighter.lua":
                contents = patch_highlighter(contents.decode("utf-8")).encode("utf-8")
            elif member == LUA + "config.lua":
                text = replace_once(
                    contents.decode("utf-8"), '    keyBinding = "y",', '    keyBinding = "tilde",'
                )
                text = replace_section(
                    text, "    configPaths = {", "\n}",
                    f'    configPaths = {{ "Mods/{MOD_ID}/mod.cfg" }}',
                )
                contents = replace_once(
                    text,
                    '    local command = string.format("bind %s loot_beacon_activate", self.keyBinding)',
                    """    local key = self.keyBinding
    if key == "`" or key == "~" then key = "tilde" end
    local scan = key:lower() == "tilde" and "loot_beacon_scan_tilde" or "loot_beacon_activate"
    local command = string.format("bind %s %s", key, scan)""",
                ).encode("utf-8")
            elif member == LUA + "command_registry.lua":
                contents = replace_once(
                    contents.decode("utf-8"),
                    "    -- Command to activate illegal item highlights only",
                    """    self:registerCommand("loot_beacon_scan_tilde",
        "LootBeacon.Config:scanFromTilde()",
        "Scan with the physical key above Tab")

    -- Command to activate illegal item highlights only""",
                ).encode("utf-8")
            elif member == LUA + "core.lua":
                text = replace_once(contents.decode("utf-8"), '    MOD_NAME = "Loot Beacon",',
                                    f'    MOD_NAME = "{MOD_NAME}",')
                contents = replace_once(
                    text, '    VERSION = "1.4.6",', f'    VERSION = "{VERSION}",'
                ).encode("utf-8")
            elif member == BOOTSTRAP:
                contents = replace_once(
                    contents.decode("utf-8"),
                    '        "/highlighter.lua",',
                    '        "/highlighter.lua",\n        "/marker_renderer.lua",\n        "/scan_hotkey.lua",',
                ).encode("utf-8")
            if member.startswith(LUA):
                member = HUD_LUA + member[len(LUA):]
            elif member == BOOTSTRAP:
                member = HUD_BOOTSTRAP
            if member.endswith(".lua"):
                contents = isolate_lua(contents)
            target.writestr(member, contents)
        for filename in ("marker_renderer.lua", "scan_hotkey.lua"):
            contents = Path(__file__).with_name(filename).read_bytes()
            target.writestr(HUD_LUA + filename, isolate_lua(contents))
    return edited.getvalue()


def build(source, output):
    members = {}
    data_member = f"Data/{MOD_ID}.pak"
    members[data_member] = patch_data((source / "Data/loot_beacon.pak").read_bytes())
    for locale in sorted((source / "Localization").glob("*_xml.pak")):
        members[f"Localization/{locale.name}"] = locale.read_bytes()

    manifest = (source / "mod.manifest").read_text(encoding="ascii")
    manifest = replace_once(manifest, "<name>Loot Beacon</name>", f"<name>{MOD_NAME}</name>")
    manifest = replace_once(manifest, "<modid>loot_beacon</modid>", f"<modid>{MOD_ID}</modid>")
    manifest = replace_once(
        manifest,
        "<description>Loot Beacon - Never Miss a Drop or Corpse (Highlight Pickable Items)</description>",
        "<description>Compact loot markers based on Loot Beacon by tkhquang and Loot Beacon Enhanced by NK2003Nami1504.</description>",
    )
    members["mod.manifest"] = replace_once(manifest, "<version>1.1</version>", f"<version>{VERSION}</version>")
    config = (source / "mod.cfg").read_text(encoding="utf-8-sig")
    config, replaced = re.subn(r"(?m)^loot_beacon_set_key_binding\s*=\s*[^\r\n]+", "loot_beacon_set_key_binding =tilde", config)
    if replaced != 1:
        raise ValueError("Expected one installed scan binding")
    config = replace_once(config, "-- Key binding for highlight activation (y is default)",
                          "-- Scan key: tilde is the physical key above Tab.")
    members["mod.cfg"] = re.sub(r"\bloot_beacon_set_", f"{MOD_ID}_set_", config)

    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(output, "w", ZIP_DEFLATED) as package:
        for name, contents in members.items():
            package.writestr(f"{MOD_ID}/{name}", contents)
    print(output)
    print("package SHA-256", hashlib.sha256(output.read_bytes()).hexdigest())
    print("data PAK SHA-256", hashlib.sha256(members[data_member]).hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Original installed loot_beacon folder")
    parser.add_argument("output", type=Path, help="Preview ZIP path")
    args = parser.parse_args()
    build(args.source, args.output)
