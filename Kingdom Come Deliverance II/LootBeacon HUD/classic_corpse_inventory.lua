function LootBeacon.Highlighter:confirmCorpseEmptyAfterLoot(entry, entity)
    local inventoryEmpty = self:getInventoryEmptyState(entity)
    if inventoryEmpty == false then
        entry.corpseInventoryWasNonEmpty = true
        entry.corpseInventoryTableWasNonEmpty = true
        entry.emptyInventoryChecks = 0
        return false
    end

    -- A previously populated loot inventory takes precedence over the actor's
    -- broader inventory status, which can still include equipment.
    local confirmedEmpty = inventoryEmpty == true and entry.corpseInventoryTableWasNonEmpty == true
    if not confirmedEmpty then
        local ok, actorHasItems = pcall(function()
            local actor = entity.actor
            if actor and actor.HasItemsInInventory then
                return actor:HasItemsInInventory()
            end
        end)
        if ok and actorHasItems == true then
            entry.corpseInventoryWasNonEmpty = true
        end
        -- A corpse can report empty until the loot view initializes. Keep the
        -- marker until either inventory source has reported actual contents.
        confirmedEmpty = entry.corpseInventoryWasNonEmpty == true and ok and actorHasItems == false
    end

    if not confirmedEmpty then
        entry.emptyInventoryChecks = 0
        return false
    end

    entry.emptyInventoryChecks = entry.emptyInventoryChecks + 1
    if entry.emptyInventoryChecks >= 3 then
        self:rememberEmptyEntity(entity)
        return true
    end
    return false
end
