local Highlighter = LootBeacon.Highlighter
local sqrt = math.sqrt
local min = math.min
local max = math.max
local floor = math.floor

local markerLimit = 24
local focusThreshold = 0.999
local focusThresholdSquared = focusThreshold * focusThreshold
local anchorHeight = 0.32
local pulseDuration = 0.9

local shapes = {
    diamond = { 0, -1, 1, 0, 0, 1, -1, 0, 0, -1 },
    item = { 0, -1, 0.81, -0.50, 0.65, 0.45, 0, 1, -0.65, 0.45, -0.81, -0.50, 0, -1 },
    corpse = { 0, 1, 0.35, 0.55, 0, 0.14, 0.90, -0.80, -0.90, -0.80,
        0, 0.14, -0.35, 0.55, 0, 1 },
    animal = { -1, 0.65, 0, -0.78, 1, 0.65, 0, 0.15, -1, 0.65 },
    custom = { -0.82, -0.72, 0.82, -0.72, 0.82, 0.72, -0.82, 0.72, -0.82, -0.72 },
}

local labels = {
    item = "Loot",
    corpse = "Person",
    animal = "Animal",
    Nest = "Nest",
    SO_DiggingSpot = "Dig site",
    Stash = "Stash",
    Lockpickable = "Container",
    Book = "Book",
    RecipesBook = "Recipe book",
}

local visible = {}
local from, to = {}, {}
local frame = {}

local function readView()
    local direction = System.GetViewCameraDir and System.GetViewCameraDir()
    local camera = System.GetViewCameraPos and System.GetViewCameraPos()
    local origin = player and player:GetPos()
    if not direction or not origin then return nil end

    local horizontalLength = max(sqrt(direction.x ^ 2 + direction.y ^ 2), 0.0001)
    local rightX, rightY = direction.y / horizontalLength, -direction.x / horizontalLength
    if horizontalLength == 0.0001 then rightX, rightY = 1, 0 end

    frame.x = camera and camera.x or origin.x
    frame.y = camera and camera.y or origin.y
    frame.z = camera and camera.z or origin.z + 1.615
    frame.originX, frame.originY, frame.originZ = origin.x, origin.y, origin.z
    frame.dx, frame.dy, frame.dz = direction.x, direction.y, direction.z
    frame.rightX, frame.rightY = rightX, rightY
    frame.upX = -rightY * direction.z
    frame.upY = rightX * direction.z
    frame.upZ = horizontalLength
    frame.radiusSquared = LootBeacon.Config.detectionRadius ^ 2
    return frame
end

local function refreshAnchor(highlighter, entry)
    local position = highlighter:getEntryMarkerPosition(entry)
    if not position then
        entry.markerX = nil
        return false
    end
    local height = entry.kind == "item" and 0.19 or anchorHeight
    entry.markerX, entry.markerY, entry.markerZ = position.x, position.y, position.z + height
    return true
end

function Highlighter:prepareMarkerFrame()
    local origin = player:GetPos()
    for _, entry in ipairs(self.highlightedEntities) do
        if refreshAnchor(self, entry) then
            local dx, dy, dz = entry.markerX - origin.x, entry.markerY - origin.y, entry.markerZ - origin.z
            entry.scanDistance = dx * dx + dy * dy + dz * dz
        else
            entry.scanDistance = math.huge
        end
    end
    table.sort(self.highlightedEntities, function(left, right)
        return left.scanDistance < right.scanDistance
    end)
    self.anchorCursor = 0
    self.markerStartedAt = System.GetCurrTime()
    self.markerFrameId = nil
end

local function selectMarkers(highlighter, view, collect)
    local focused, bestDot, bestCameraDistance = nil, focusThreshold, math.huge
    local count = 0
    for _, entry in ipairs(highlighter.highlightedEntities) do
        local x, y, z = entry.markerX, entry.markerY, entry.markerZ
        if x then
            local px, py, pz = x - view.originX, y - view.originY, z - view.originZ
            local playerDistance = px * px + py * py + pz * pz
            if playerDistance <= view.radiusSquared then
                local dx, dy, dz = x - view.x, y - view.y, z - view.z
                local facing = dx * view.dx + dy * view.dy + dz * view.dz
                local cameraDistance = dx * dx + dy * dy + dz * dz
                if facing > 0.03 and facing * facing >= cameraDistance * 0.25 then
                    if collect and count < markerLimit then
                        count = count + 1
                        visible[count] = entry
                        entry.markerDistance = playerDistance
                    end
                    if facing * facing >= cameraDistance * focusThresholdSquared then
                        local dot = facing / sqrt(cameraDistance)
                        if dot >= focusThreshold and (not focused or dot > bestDot + 0.00005
                            or (math.abs(dot - bestDot) <= 0.00005 and cameraDistance < bestCameraDistance)) then
                            focused, bestDot, bestCameraDistance = entry, dot, cameraDistance
                            if collect then entry.markerDistance = playerDistance end
                        end
                    end
                end
            end
        end
    end
    return focused, count
end

local function point(target, entry, view, scale, x, y)
    local depthBias = min(0.09, scale * 2)
    target.x = entry.markerX + scale * (x * view.rightX + y * view.upX) - depthBias * view.dx
    target.y = entry.markerY + scale * (x * view.rightY + y * view.upY) - depthBias * view.dy
    target.z = entry.markerZ + scale * y * view.upZ - depthBias * view.dz
end

local function drawMarker(entry, view, focused, pulse)
    local distance = sqrt(entry.markerDistance)
    if entry.detailsNearby == nil then
        entry.detailsNearby = distance <= 20
    elseif entry.detailsNearby and distance > 20.5 then
        entry.detailsNearby = false
    elseif not entry.detailsNearby and distance < 19.5 then
        entry.detailsNearby = true
    end
    local shape = entry.detailsNearby and shapes[entry.kind] or shapes.diamond
    local scale = max(0.032, min(0.50, distance * 0.013))
    local checked = entry.checked
    local red, green, blue = 1.0, 0.88, 0.53
    if checked then red, green, blue = 0.88, 0.85, 0.80 end

    point(from, entry, view, scale, shape[1], shape[2])
    for index = 3, #shape, 2 do
        point(to, entry, view, scale, shape[index], shape[index + 1])
        System.DrawLine(from, to, red, green, blue, 1)
        from.x, from.y, from.z = to.x, to.y, to.z
    end

    if not checked then
        point(from, entry, view, scale, 0, -0.66)
        point(to, entry, view, scale, 0, 0.66)
        System.DrawLine(from, to, 1, 0.98, 0.91, 1)
        if focused then
            point(from, entry, view, scale, -0.27, 0)
            point(to, entry, view, scale, 0.27, 0)
            System.DrawLine(from, to, 1, 0.98, 0.91, 1)
        end
        if pulse > 0 and not entry.detailsNearby then
            to.z = to.z + 0.30
            System.DrawLine(from, to, 1, 0.83, 0.46, pulse)
        end
    end

    if focused then
        local meters = floor(distance + 0.5)
        local key = LootBeacon.Config.checkedKeyBinding
        if entry.labelMeters ~= meters or entry.labelChecked ~= checked or entry.labelKey ~= key then
            local name = labels[entry.kind] or labels[entry.displayClass] or "Loot"
            local action = checked and "Undo" or "Check"
            entry.label = string.format("%s  %dm  [%s] %s", name, meters, key:upper(), action)
            entry.labelMeters, entry.labelChecked, entry.labelKey = meters, checked, key
        end
        point(to, entry, view, scale, 8.0, 2.75)
        System.DrawLabel(to, 2.25, entry.label, 1, 0.97, 0.87, 1)
    end
end

function Highlighter:getFocusedMarkerEntry()
    local view = self.isActive and readView()
    if not view or not self.focusedEntry or not refreshAnchor(self, self.focusedEntry) then return nil end
    return selectMarkers(self, view, false)
end

function Highlighter:drawActiveWorldMarkers()
    local frameId = System.GetFrameID and System.GetFrameID()
    if frameId and self.markerFrameId == frameId then return end
    self.markerFrameId = frameId
    local view = readView()
    if not view or not System.DrawLine then
        self.focusedEntry = nil
        return
    end
    local entryCount = #self.highlightedEntities
    for _ = 1, min(entryCount, 12) do
        self.anchorCursor = self.anchorCursor % entryCount + 1
        refreshAnchor(self, self.highlightedEntities[self.anchorCursor])
    end

    local focused, count = selectMarkers(self, view, true)
    local pulse = max(0, 1 - (System.GetCurrTime() - self.markerStartedAt) / pulseDuration)
    local drawn, limit = 0, markerLimit - (focused and 1 or 0)
    for index = 1, count do
        local entry = visible[index]
        visible[index] = nil
        if entry ~= focused and drawn < limit then
            drawMarker(entry, view, false, pulse)
            drawn = drawn + 1
        end
    end
    if focused then drawMarker(focused, view, System.DrawLabel ~= nil, pulse) end
    local drawnFocus = System.DrawLabel and focused or nil
    if drawnFocus and drawnFocus ~= self.focusedEntry and drawnFocus.entity then
        drawnFocus.focusIdentity = self:getCheckedIdentity(drawnFocus.entity)
    end
    self.focusedEntry = drawnFocus
end
