function LootBeacon.Highlighter:isCustomTargetUnavailable(entity)
    local class = entity.class
    if class == "Lockpickable" then
        -- An unlocked Lockpickable supplies no player action. Lootable chests
        -- use the Stash entity class instead.
        return entity.bLocked == false
    end

    if class == "CarryItemPile" then
        -- CarryItemPile:GetActions offers only deposit (or no action) when
        -- both retrieval queries return zero.
        if player and player.id and CIPileBind and CIPileBind.CanPackAndPick and CIPileBind.CanPickUp then
            return CIPileBind.CanPackAndPick(player.id, entity.id) == 0
                and CIPileBind.CanPickUp(player.id, entity.id) == 0
        end
        return false
    end

    if class == "Nest" and entity.inventoryId and entity.inventoryId ~= 0
        and EntityModule and EntityModule.CanUseInventory and EntityModule.HasPlayerVisibleItems then
        -- ShootableStashBase:Open passes inventoryId directly to the transfer UI.
        if EntityModule.CanUseInventory(entity.inventoryId) then
            return EntityModule.HasPlayerVisibleItems(entity.inventoryId) == true
        end
    elseif (class == "Stash" or class == "StashCorpse") and entity.GetInventoryToOpen
        and entity.HasPlayerVisibleItems and EntityModule and EntityModule.CanUseInventory then
        local inventory = entity:GetInventoryToOpen()
        if inventory and inventory ~= 0 and EntityModule.CanUseInventory(inventory) then
            -- The shipped Stash:GetActions appends @ui_empty_stash when this
            -- query is true, despite its name.
            return entity:HasPlayerVisibleItems() == true
        end
    end

    return false
end
