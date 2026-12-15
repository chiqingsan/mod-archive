using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DaveQoLPack;

internal sealed class ProgressSnapshot
{
    public Dictionary<int, int> Fish { get; set; } = new();
    public float ExtraCapacity { get; set; }
    public float SwimBonus { get; set; }
    internal bool HasProgress => Fish.Count != 0 || ExtraCapacity > 0 || SwimBonus > 0;
}

internal sealed class ProgressStore
{
    internal const int MinimumCargoPercent = 100;
    internal const int DefaultCargoPercent = 200;
    internal const int MaximumCargoPercent = 300;
    private const string SlotFile = "progress.json";
    private readonly string directory;

    internal ProgressStore(string directory) => this.directory = directory;

    internal static string Fingerprint(string nativeSave)
    {
        try
        {
            using var stream = File.OpenRead(nativeSave);
            using var hash = SHA256.Create();
            return Convert.ToHexString(hash.ComputeHash(stream));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Progress is stored once per save slot (not per file fingerprint), so loading another version of
    // the same slot can never start from an older snapshot. Existing per-fingerprint files from
    // earlier builds are merged once when the slot file is missing.
    internal ProgressSnapshot ReadSlot(string nativeSave)
    {
        string slotDir = SlotDirectory(nativeSave);
        string file = Path.Combine(slotDir, SlotFile);
        if (File.Exists(file))
            return ReadFile(file) ?? throw new JsonException("Unreadable progress snapshot.");

        var merged = new ProgressSnapshot();
        if (!Directory.Exists(slotDir))
            return merged;
        foreach (var legacy in Directory.EnumerateFiles(slotDir, "*.json"))
        {
            if (string.Equals(Path.GetFileName(legacy), SlotFile, StringComparison.OrdinalIgnoreCase))
                continue;
            var snapshot = ReadFile(legacy);
            if (snapshot is not null)
                merged = Merge(merged, snapshot);
        }
        if (merged.HasProgress)
            WriteSlot(nativeSave, merged);
        return merged;
    }

    internal void WriteSlot(string nativeSave, ProgressSnapshot snapshot, bool replace = false)
    {
        string slotDir = SlotDirectory(nativeSave);
        Directory.CreateDirectory(slotDir);
        string file = Path.Combine(slotDir, SlotFile);
        var existing = !replace && File.Exists(file) ? ReadFile(file) : null;
        var merged = existing is null ? snapshot : Merge(existing, snapshot);
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(merged));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    internal void ArchiveSlot(string nativeSave)
    {
        string slot = SlotDirectory(nativeSave);
        if (Directory.Exists(slot))
            Directory.Move(slot, slot + ".previous-" + Guid.NewGuid().ToString("N"));
    }

    internal static ProgressSnapshot Merge(ProgressSnapshot first, ProgressSnapshot second)
    {
        var merged = new ProgressSnapshot
        {
            ExtraCapacity = Math.Max(first.ExtraCapacity, second.ExtraCapacity),
            SwimBonus = Math.Max(first.SwimBonus, second.SwimBonus)
        };
        foreach (var pair in first.Fish)
            merged.Fish[pair.Key] = pair.Value;
        foreach (var pair in second.Fish)
            merged.Fish[pair.Key] = Math.Max(merged.Fish.GetValueOrDefault(pair.Key), pair.Value);
        return merged;
    }

    private static ProgressSnapshot ReadFile(string file)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<ProgressSnapshot>(File.ReadAllBytes(file));
            if (snapshot?.Fish is null || !float.IsFinite(snapshot.ExtraCapacity) ||
                snapshot.ExtraCapacity < 0 || !float.IsFinite(snapshot.SwimBonus) ||
                snapshot.SwimBonus < 0 || snapshot.Fish.Any(pair => pair.Value < 0))
                return null;
            return snapshot;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string SlotDirectory(string nativeSave)
    {
        string identity = Path.GetFullPath(nativeSave).ToUpperInvariant();
        string slot = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(directory, slot);
    }

    internal static int GetBonusGrade(int priorCount, int original, int plusOne, int maxStars,
        int minimumBonus, int maximumBonus)
    {
        if (original < minimumBonus || original > maximumBonus)
            return original;
        if (priorCount >= maxStars)
            return maximumBonus;
        return priorCount >= plusOne ? Math.Min(maximumBonus, original + 1) : original;
    }

    internal static float AddSwimBonus(float bonus, float increment, float capPercent)
    {
        return MathF.Round(Math.Min(Math.Clamp(capPercent, 0f, 100f), Math.Max(0f, bonus + increment)));
    }

    internal static float AddCapacity(float extra, float nativeCapacity, float increment, int capPercent)
    {
        float bonusLimit = Math.Clamp(capPercent, MinimumCargoPercent, MaximumCargoPercent) / 100f - 1f;
        return extra + Math.Min(increment, Math.Max(0, nativeCapacity * bonusLimit - extra));
    }
}



