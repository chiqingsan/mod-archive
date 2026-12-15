local entries, positions = {}, {}
local count = 0
local labelPosition = {}
local customLabels = {
    Nest = "LOOT [NEST]",
    SO_DiggingSpot = "LOOT [DIG]",
    Stash = "LOOT [STASH]",
    StashCorpse = "LOOT [STASH]",
    Lockpickable = "LOOT [LOCK]",
    CarryItemPile = "LOOT [PILE]",
    Book = "LOOT [BOOK]",
    RecipesBook = "LOOT [BOOK]",
}

function LootBeacon.Highlighter:clearClassicLabels()
    for index = 1, count do
        entries[index], positions[index] = nil, nil
    end
    count = 0
    self.focusedEntry = nil
end

local function selectFocus(highlighter, origin, refresh)
    local direction = System.GetViewCameraDir and System.GetViewCameraDir()
    if not direction then return nil end
    local camera = System.GetViewCameraPos and System.GetViewCameraPos()
    camera = camera or {x = origin.x, y = origin.y, z = origin.z + 1.615}
    local magnitude = math.sqrt(direction.x ^ 2 + direction.y ^ 2 + direction.z ^ 2)
    if magnitude <= 0.0001 then return nil end

    local radiusSquared = LootBeacon.Config.detectionRadius ^ 2
    local threshold = highlighter.focusDotThreshold
    local best, bestDot, bestDistance = nil, threshold, math.huge
    for index = 1, count do
        local entry = entries[index]
        if not entry.removed then
            local position
            if refresh then
                position = highlighter:getEntryMarkerPosition(entry)
                if position and highlighter:distanceSq(position, origin) > radiusSquared then
                    position = nil
                end
            else
                position = positions[index]
            end
            if position then
                local dx, dy = position.x - camera.x, position.y - camera.y
                local dz = position.z + highlighter.markerLabelZOffset - camera.z
                local distance = math.sqrt(dx * dx + dy * dy + dz * dz)
                if distance > 0.05 then
                    local dot = (dx * direction.x + dy * direction.y + dz * direction.z) / (magnitude * distance)
                    if dot >= threshold and (not best or dot > bestDot + 0.00025
                        or (math.abs(dot - bestDot) <= 0.00025 and distance < bestDistance)) then
                        best, bestDot, bestDistance = index, dot, distance
                    end
                end
            end
        end
    end
    return best
end

function LootBeacon.Highlighter:getSubmittedFocus()
    local origin = player and player:GetPos()
    if not origin or not self.focusedEntry then return nil end
    local ok, index = pcall(selectFocus, self, origin, true)
    return ok and index and entries[index] or nil
end

function LootBeacon.Highlighter:drawActiveWorldMarkers()
    if not self.isActive then return end

    local frameId = System.GetFrameID and System.GetFrameID()
    if frameId and frameId == self.classicMarkerFrameId then return end
    self.classicMarkerFrameId = frameId
    self:clearClassicLabels()

    local origin = player and player:GetPos()
    if not origin or not System.DrawLabel then return end
    local radiusSquared = LootBeacon.Config.detectionRadius ^ 2
    local limit = self.markerMaxEntities
    for pass = 1, 2 do
        for _, marker in ipairs(self.highlightedEntities) do
            if count >= limit then break end
            if (marker.kind == "custom") == (pass == 2) then
                local pos = self:getEntryMarkerPosition(marker)
                if pos and self:distanceSq(pos, origin) <= radiusSquared then
                    count = count + 1
                    entries[count], positions[count] = marker, pos
                end
            end
        end
    end

    local ok, focusIndex = pcall(selectFocus, self, origin, false)
    if not ok then focusIndex = nil end
    for index = 1, count do
        local marker, pos = entries[index], positions[index]
        labelPosition.x, labelPosition.y = pos.x, pos.y
        labelPosition.z = pos.z + self.markerLabelZOffset
        local size = index == focusIndex and 2.75 or 2.35
        if marker.checked then
            System.DrawLabel(labelPosition, size, "CHECKED", 0.84, 0.95, 0.81, 1)
        else
            local customLabel = index == focusIndex and marker.kind == "custom" and marker.entity
                and customLabels[marker.entity.class]
            System.DrawLabel(labelPosition, size, customLabel or "LOOT", 1, 0.95, 0.79, 1)
        end
    end

    if not focusIndex then return end
    local entry, pos = entries[focusIndex], positions[focusIndex]
    self.focusedEntry = entry
    if System.DrawLine then
        local tip = {x = pos.x, y = pos.y, z = pos.z + 0.08}
        local green = entry.checked and 0.81 or 0.37
        local head = pos.z + 0.26
        System.DrawLine({x = pos.x, y = pos.y, z = pos.z + 0.48}, tip, 1, green, 0.08, 0.9)
        System.DrawLine(tip, {x = pos.x - 0.14, y = pos.y, z = head}, 1, green, 0.08, 0.9)
        System.DrawLine(tip, {x = pos.x + 0.14, y = pos.y, z = head}, 1, green, 0.08, 0.9)
    end
end
