"""Add live markers to the reviewed, installed Loot Beacon Enhanced build."""

import argparse
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from xml.etree import ElementTree as ET
from zipfile import ZIP_DEFLATED, ZipFile

from build import LUA, replace_once


BASE_HASH = "b075ed2c1547836e865bb3a98b038b4cf1db495f83c3d75c0c545d4a5720e066"
OPTIONS = (
    ("enemies", "highlightLivingEnemies", "Hostile humans"),
    ("wolves", "highlightLivingWolves", "Wolves"),
    ("game", "highlightLivingGame", "Deer, wild boar and pigs"),
)
HOTKEYS = (
    ("living_display_key", "livingDisplayKey", "lbracket", "toggle_living_display", "toggleLivingDisplay"),
    ("interaction_log_key", "interactionLogKey", "rbracket", "log_interaction", "logFocusedInteraction"),
)
LOCALIZED_MESSAGES = {
    "found_living_suffix": ("Living targets", "个活体目标", "mục tiêu sống"),
    "living_shown": ("NPC and animal markers shown", "已显示 NPC 和动物标记", "Đã hiện dấu NPC và động vật"),
    "living_hidden": ("NPC and animal markers hidden", "已隐藏 NPC 和动物标记", "Đã ẩn dấu NPC và động vật"),
    "interaction_logged": ("Interaction recorded in game log", "交互点已写入游戏日志", "Đã ghi tương tác vào nhật ký"),
    "interaction_no_focus": ("Aim at an interaction marker", "请先瞄准一个交互标记", "Hãy ngắm vào dấu tương tác"),
}


def patch_config(text):
    bindings = []
    for _, field, key, command, _ in HOTKEYS:
        text = replace_once(text, "    -- Internal state", f'    {field} = "{key}",\n    -- Internal state')
        bindings.append(f'    self:bindOptionalKey(self.{field}, "loot_beacon_{command}")')
    marker = "    -- Log configuration summary"
    text = replace_once(text, marker, "\n".join(bindings) + "\n\n" + marker)
    return replace_once(text, "\nreturn LootBeacon.Config", '''
function LootBeacon.Config:bindOptionalKey(key, command)
    if key ~= "none" then
        System.ExecuteCommand(string.format("bind %s %s", key, command))
    end
end

function LootBeacon.Config:setOptionalKey(option, line)
    local key = self:parseStringFromLine(line)
    if key == "[" then key = "lbracket" end
    if key == "]" then key = "rbracket" end
    if key and key:match("^[%w_]+$") then
        self[option] = key:lower()
    else
        LootBeacon.Logger:warning("Invalid key for %s", option)
    end
end

function LootBeacon.Config:setLivingMarker(option, line)
    local value = self:parseNumberFromLine(line)
    if value == 0 or value == 1 then
        self[option] = value == 1
    else
        LootBeacon.Logger:warning("Living marker setting expects 0 or 1")
    end
end

return LootBeacon.Config''')


def patch_commands(text):
    lines = []
    for key, field, label in OPTIONS:
        lines.append(f'''    self:registerCommand("loot_beacon_set_living_{key}",
        'LootBeacon.Config:setLivingMarker("{field}", %line)',
        "{label} (0=off, 1=on; applies on the next scan)")''')
    for option, field, _, command, method in HOTKEYS:
        lines.append(f'''    self:registerCommand("loot_beacon_{command}",
        "LootBeacon.Highlighter:{method}()",
        "{command.replace("_", " ").capitalize()}")

    self:registerCommand("loot_beacon_set_{option}",
        'LootBeacon.Config:setOptionalKey("{field}", %line)',
        "Set the shortcut (none disables the binding)")''')
    section = "    -- Utility commands"
    return replace_once(text, section, "\n\n".join(lines) + "\n\n" + section)


def read_enemy_factions(tables_path):
    with ZipFile(tables_path) as tables:
        root = ET.fromstring(tables.read("Libs/Tables/rpg/FactionTree.xml"))

    factions = set()
    quest_neutral = {"kutnohorsko_enemies_bandits_bratriZCimburkaMercenaries"}

    def collect(faction, hostile):
        name = faction.attrib["Name"]
        if "neutral" in name.lower() or name in quest_neutral:
            hostile = False
        relation = faction.find("./Relations/Relation[@target='player']")
        if relation is not None:
            hostile = float(relation.attrib["reputation"]) <= -0.9
        if hostile:
            factions.add(name)
        for child in faction.findall("./Children/Faction"):
            collect(child, hostile)

    for faction in root.findall(".//Faction[@Name='enemies']/Children/Faction"):
        if "publicEnemy" in faction.get("Labels", "").split(","):
            collect(faction, True)
    if not factions:
        raise ValueError("No enemy factions found in the vanilla FactionTree")
    return factions


def patch_detector(text, enemy_factions):
    text = replace_once(text, "        custom = {},\n", """        custom = {},
        living = {},
        livingHumans = 0,
        relationshipEnemies = 0,
        factionEnemies = 0,
""")
    text = replace_once(text, "function LootBeacon.EntityDetector:detectEntities()",
                        "function LootBeacon.EntityDetector:detectEntities(includeLiving)")
    text = replace_once(text, "    -- Process and filter entities\n", '''    local playerSoulId
    if includeLiving and LootBeacon.Config.highlightLivingEnemies and player.soul then
        playerSoulId = player.soul:GetId()
    end

    -- Process and filter entities
''')
    text = replace_once(text, "        self:processEntity(entity)",
                        "        self:processEntity(entity, includeLiving, playerSoulId)")
    marker = "    -- Log counts"
    text = replace_once(text, marker, '''    if includeLiving and LootBeacon.Config.highlightLivingEnemies then
        local result = self.results
        LootBeacon.Logger:info("[Living scan] humans=%d relationshipEnemies=%d factionEnemies=%d livingCandidates=%d",
            result.livingHumans, result.relationshipEnemies, result.factionEnemies, #result.living)
    end

''' + marker)
    header = "function LootBeacon.EntityDetector:processEntity(entity)"
    faction_lines = "".join(f'    ["{name}"] = true,\n' for name in sorted(enemy_factions))
    text = replace_once(text, header, "local enemyFactions = {\n" + faction_lines + "}\n\n" + '''local gameClasses = {
    Boar = true,
    RedDeerDoe = true,
    RedDeerStag = true,
    RoeDeerBuck = true,
    RoeDeerHind = true,
}

function LootBeacon.EntityDetector:processEntity(entity, includeLiving, playerSoulId)''')
    text = replace_once(text, '    if not entity or entity:IsHidden() == true then',
                        '    if not entity or entity == player or entity:IsHidden() == true then')
    return replace_once(text, '''        else
            LootBeacon.Logger:debug("Actor is alive, skipping")
        end''', '''        elseif includeLiving and entity.id and not entity.actor:IsUnconscious() then
            local config = LootBeacon.Config
            local label
            if config.highlightLivingWolves and entity.class == "Wolf" then
                label = "WOLF"
            elseif config.highlightLivingGame and gameClasses[entity.class] then
                label = "GAME"
            elseif config.highlightLivingGame and entity.class == "Pig" then
                label = "PIG"
            elseif config.highlightLivingEnemies and entity.human and entity.soul then
                self.results.livingHumans = self.results.livingHumans + 1
                local relationship
                if playerSoulId then
                    local ok, value = pcall(entity.soul.GetRelationship, entity.soul, playerSoulId)
                    if ok and type(value) == "number" then relationship = value end
                end
                if relationship and relationship <= -0.9 then
                    label = "ENEMY"
                    self.results.relationshipEnemies = self.results.relationshipEnemies + 1
                elseif not relationship or relationship <= 0 then
                    -- Vanilla enemy camps can have a neutral personal relationship.
                    local ok, faction = pcall(entity.soul.GetFactionID, entity.soul)
                    if ok and enemyFactions[faction] then
                        label = "ENEMY"
                        self.results.factionEnemies = self.results.factionEnemies + 1
                    end
                end
            end
            if label then
                table.insert(self.results.living, {entity = entity, label = label})
            end
        end''')


def patch_highlighter(text):
    text = replace_once(text, "    markerMaxEntities = 192,", "    markerMaxEntities = 192,\n    livingVisible = true,")
    text = replace_once(text, '''    local entitiesFound = LootBeacon.EntityDetector:detectEntities()
    local counts = self:applyHighlightEffects(entitiesFound, false)''', '''    local entitiesFound = LootBeacon.EntityDetector:detectEntities(true)
    local counts = self:applyHighlightEffects(entitiesFound, false)''')
    marker = '    LootBeacon.Logger:info("Applied highlights to %d entities", counts.total)'
    text = replace_once(text, marker, '''    if not illegalOnly and #entities.living > 0 then
        local origin = player:GetPos()
        local candidates = {}
        for _, target in ipairs(entities.living) do
            local pos = self:getEntityMarkerPosition(target.entity)
            if pos then
                target.distance = self:distanceSq(pos, origin)
                if target.distance <= LootBeacon.Config.detectionRadius ^ 2 then
                    table.insert(candidates, target)
                end
            end
        end
        table.sort(candidates, function(a, b) return a.distance < b.distance end)
        counts.living = math.min(#candidates, 24)
        local enemyMarkers = 0
        for index = 1, counts.living do
            local target = candidates[index]
            if target.label == "ENEMY" then enemyMarkers = enemyMarkers + 1 end
            table.insert(self.highlightedEntities, {
                entity = target.entity,
                entityId = target.entity.id,
                kind = "living",
                label = target.label,
            })
        end
        counts.total = counts.total + counts.living
        LootBeacon.Logger:info("[Living markers] inRange=%d accepted=%d enemies=%d visible=%s",
            #candidates, counts.living, enemyMarkers, tostring(self.livingVisible))
    end

''' + marker)
    marker = '    if entry.kind == "item" then\n        local ok, isPickable'
    text = replace_once(text, marker, '''    if entry.kind == "living" then
        return not entity.actor:IsDead() and not entity.actor:IsUnconscious()
    end

''' + marker)
    text = replace_once(text, "            self:clearCheckedEntry(entry)",
                        '            if entry.kind ~= "living" then self:clearCheckedEntry(entry) end')
    text = replace_once(text, '''        local inventory = entity:GetInventoryToOpen()
        if inventory and inventory ~= 0 and EntityModule.CanUseInventory(inventory) then''',
                        '''        local inventory = entity:GetInventoryToOpen()
        if class == "Stash" and inventory == 0 then return true end

        local canUseInventory = inventory and inventory ~= 0 and EntityModule.CanUseInventory(inventory)
        if class == "Stash" and entity.bOpened ~= 1 and entity.bLocked ~= true
            and (entity.interactive == false or canUseInventory == false) then
            return true
        end
        if canUseInventory then''')
    text = replace_once(text, '            if (marker.kind == "custom") == (pass == 2) then',
                        '''            if marker.kind ~= "living" and (marker.kind == "custom") == (pass == 2) then''')
    text = replace_once(text, "function LootBeacon.Highlighter:clearClassicLabels()", '''
local investigationClasses = {
    Nest = true,
    SO_DiggingSpot = true,
    Book = true,
    RecipesBook = true,
}

function LootBeacon.Highlighter:toggleLivingDisplay()
    self.livingVisible = not self.livingVisible
    local suffix = self.livingVisible and "living_shown" or "living_hidden"
    if LootBeacon.Config.showMessage then
        LootBeacon.UIManager:showNotification("@ui_loot_beacon_" .. suffix)
    end
    return self.livingVisible
end

function LootBeacon.Highlighter:logFocusedInteraction()
    local entry = self:getSubmittedFocus()
    local pos = entry and entry == self.focusedEntry and self:getEntryMarkerPosition(entry)
    if not pos then
        if LootBeacon.Config.showMessage then
            LootBeacon.UIManager:showNotification("@ui_loot_beacon_interaction_no_focus")
        end
        return false
    end

    local entity = self:getLiveEntity(entry)
    local class = entity and entity.class or entry.kind
    local label = entry.checked and "CHECKED" or customLabels[class] or "LOOT"
    local name = entity and entity:GetName() or entry.herbKey or "unknown"
    local origin = player:GetPos()
    local observedInventory = entry.corpseInventoryWasNonEmpty and "previously_nonempty" or "unknown"
    local stashDetails = ""
    if class == "Stash" then
        local inventory = entity:GetInventoryToOpen()
        local canUseInventory
        if inventory and inventory ~= 0 then
            canUseInventory = EntityModule.CanUseInventory(inventory)
        end
        stashDetails = string.format(" stashInventory=%s stashCanUseInventory=%s stashInteractive=%s"
                .. " stashLocked=%s stashOpened=%s stashUsedByNPC=%s stashPositionUsable=%s",
            tostring(inventory), tostring(canUseInventory), tostring(entity.interactive),
            tostring(entity.bLocked), tostring(entity.bOpened), tostring(entity.beingUsedByNPC),
            tostring(entity:IsUsable(player)))
        local okBounds, boundsMin, boundsMax = pcall(entity.GetWorldBBox, entity)
        local okSlots, slotCount = pcall(entity.GetSlotCount, entity)
        local modelSlots = {}
        if okSlots and type(slotCount) == "number" then
            for slot = 0, slotCount - 1 do
                local okGeometry, geometry = pcall(entity.IsSlotGeometry, entity, slot)
                local okCharacter, character = pcall(entity.IsSlotCharacter, entity, slot)
                if (okGeometry and (geometry == true or geometry == 1))
                    or (okCharacter and (character == true or character == 1)) then
                    local okPos, slotPos = pcall(entity.GetSlotWorldPos, entity, slot)
                    modelSlots[#modelSlots + 1] = slot .. ":" .. self:diagFormatValue(okPos and slotPos or nil)
                end
            end
        end
        local okChildren, childCount = pcall(entity.GetChildCount, entity)
        stashDetails = stashDetails .. string.format(
            " stashModel=%q stashBoundsMin=%s stashBoundsMax=%s stashSlotCount=%s stashModelSlots=%q stashChildCount=%s",
            tostring(entity.Properties.object_Model), self:diagFormatValue(okBounds and boundsMin or nil),
            self:diagFormatValue(okBounds and boundsMax or nil), tostring(okSlots and slotCount or "unknown"),
            table.concat(modelSlots, ","), tostring(okChildren and childCount or "unknown"))
    end
    System.LogAlways(string.format(
        "[Loot Beacon] [INFO] [Interaction] class=%s id=%s name=%q kind=%s label=%q checked=%s illegal=%s"
            .. " pos=(%.2f,%.2f,%.2f) distance=%.2fm observedInventory=%s emptyChecks=%s%s",
        tostring(class), tostring(entry.entityId), name, entry.kind, label, tostring(entry.checked == true),
        tostring(entry.illegal == true), pos.x, pos.y, pos.z, math.sqrt(self:distanceSq(pos, origin)),
        observedInventory, tostring(entry.emptyInventoryChecks or "unknown"), stashDetails))
    if LootBeacon.Config.showMessage then
        LootBeacon.UIManager:showNotification("@ui_loot_beacon_interaction_logged")
    end
    return true
end

function LootBeacon.Highlighter:clearClassicLabels()'''.lstrip("\n"))
    text = replace_once(text, '''            System.DrawLabel(labelPosition, size, customLabel or "LOOT", 1, 0.95, 0.79, 1)''',
                        '''            local class = marker.kind == "custom" and marker.entity and marker.entity.class
            if class == "Lockpickable" then
                System.DrawLabel(labelPosition, size, customLabel or "LOOT", 1, 0.67, 0.32, 1)
            elseif investigationClasses[class] then
                System.DrawLabel(labelPosition, size, customLabel or "LOOT", 0.64, 0.85, 1, 1)
            else
                System.DrawLabel(labelPosition, size, customLabel or "LOOT", 1, 0.95, 0.79, 1)
            end''')
    marker = "    local ok, focusIndex = pcall(selectFocus, self, origin, false)"
    return replace_once(text, marker, '''    -- Live labels share the existing draw timer and cannot take LOOT focus.
    for index = self.livingVisible and #self.highlightedEntities or 0, 1, -1 do
        local marker = self.highlightedEntities[index]
        if marker.kind ~= "living" then break end
        local pos = self:getEntryMarkerPosition(marker)
        if pos and self:distanceSq(pos, origin) <= radiusSquared then
            labelPosition.x, labelPosition.y = pos.x, pos.y
            labelPosition.z = pos.z + (marker.label == "ENEMY" and 1.8 or 1.1)
            if marker.label == "ENEMY" or marker.label == "WOLF" then
                System.DrawLabel(labelPosition, 2.35, marker.label, 1, 0.5, 0.4, 1)
            else
                System.DrawLabel(labelPosition, 2.35, marker.label, 0.72, 1, 0.65, 1)
            end
        end
    end

''' + marker)


def patch_ui(text):
    marker = "    if #parts == 0 then"
    return replace_once(text, marker, '''    if counts.living and counts.living > 0 then
        if LootBeacon.Highlighter.livingVisible then
            table.insert(parts, counts.living .. " @ui_loot_beacon_found_living_suffix")
        end
    end

''' + marker)


def patch_archive(payload, transforms):
    out = BytesIO()
    with ZipFile(BytesIO(payload)) as source, ZipFile(out, "w") as target:
        for member in source.infolist():
            data = source.read(member)
            if member.filename in transforms:
                data = transforms[member.filename](data.decode("utf-8-sig")).encode("utf-8")
            target.writestr(member, data)
    return out.getvalue()


def append_locale(text, language_index):
    table = ET.fromstring(text)
    for key, messages in LOCALIZED_MESSAGES.items():
        row = ET.SubElement(table, "Row")
        for value in ("ui_loot_beacon_" + key, messages[0], messages[language_index]):
            ET.SubElement(row, "Cell").text = value
    return ET.tostring(table, encoding="unicode")


def build(installed, output, tables_path):
    pak = (installed / "Data/loot_beacon.pak").read_bytes()
    if sha256(pak).hexdigest() != BASE_HASH:
        raise ValueError("Expected the reviewed installed Loot Beacon Enhanced package")
    enemy_factions = read_enemy_factions(tables_path)
    transforms = {
        LUA + "config.lua": patch_config,
        LUA + "command_registry.lua": patch_commands,
        LUA + "entity_detector.lua": lambda text: patch_detector(text, enemy_factions),
        LUA + "highlighter.lua": patch_highlighter,
        LUA + "ui_manager.lua": patch_ui,
    }
    config = (installed / "mod.cfg").read_bytes().rstrip()
    for key, _, label in OPTIONS:
        config += f"\n\n-- {label} (0=off, 1=on)\nloot_beacon_set_living_{key} =1".encode("ascii")
    config += b"\n\n-- Shortcuts: toggle living markers and log focused interaction (none disables a key)."
    for option, _, key, _, _ in HOTKEYS:
        config += f'\nloot_beacon_set_{option} ="{key}"'.encode("ascii")
    locale_indices = {"english_xml.pak": 0, "chineses_xml.pak": 1, "vietnamese_xml.pak": 2}
    updated_pak = patch_archive(pak, transforms)
    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(output, "w", compression=ZIP_DEFLATED) as target:
        target.write(installed / "mod.manifest", "loot_beacon/mod.manifest")
        target.writestr("loot_beacon/mod.cfg", config + b"\n")
        target.writestr("loot_beacon/Data/loot_beacon.pak", updated_pak)
        for path in sorted((installed / "Localization").glob("*_xml.pak")):
            payload = path.read_bytes()
            language_index = locale_indices.get(path.name.lower())
            if language_index is not None:
                payload = patch_archive(payload, {
                    "Loot_Beacon_Text.xml": lambda text: append_locale(text, language_index),
                })
            target.writestr(f"loot_beacon/Localization/{path.name}", payload)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("installed", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--tables", type=Path, required=True, help="Vanilla Data/Tables.pak")
    args = parser.parse_args()
    build(args.installed, args.output, args.tables)
    print(f"{args.output} SHA-256 {sha256(args.output.read_bytes()).hexdigest()}")
