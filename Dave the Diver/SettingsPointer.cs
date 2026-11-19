namespace DaveQoLPack;

internal enum PointerPhase { None, Down, Drag, Up }

internal sealed class SettingsPointer
{
    private string owner;

    internal PointerPhase Phase { get; private set; }

    internal void Begin(PointerPhase phase)
    {
        Phase = phase;
        if (phase == PointerPhase.Down)
            owner = null;
    }

    internal bool Owns(string id, bool inside)
    {
        if (Phase == PointerPhase.Down && owner is null && inside)
            owner = id;
        return Phase != PointerPhase.None && owner == id;
    }

    internal bool Button(string id, bool inside) => Owns(id, inside) && Phase == PointerPhase.Up && inside;

    internal void End()
    {
        if (Phase == PointerPhase.Up)
            Cancel();
    }

    internal void Cancel()
    {
        owner = null;
        Phase = PointerPhase.None;
    }
}
