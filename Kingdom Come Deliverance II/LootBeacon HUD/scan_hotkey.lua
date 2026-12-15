function LootBeacon.Config:scanFromTilde()
    -- CryConsole executes the key bind before its own tilde handler. Keep the
    -- console closed for that event, then restore its original CVar.
    local variable = "sys_DeactivateConsole"
    local previous = tonumber(System.GetCVar(variable))
    if previous == 0 then
        System.SetCVar(variable, 1)
        Script.SetTimer(1, function()
            if tonumber(System.GetCVar(variable)) == 1 then
                System.SetCVar(variable, previous)
            end
        end)
    end
    LootBeacon.Highlighter:activateHighlights()
end
