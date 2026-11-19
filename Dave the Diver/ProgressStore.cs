using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DaveQoLPack;

internal sealed class ProgressSnapshot
{
    public Dictionary<int, int> Fish { get; set; } = new();
    public float ExtraCapacity { get; set; }
}

internal sealed class ProgressStore
{
    internal const int MinimumCargoPercent = 100;
    internal const int DefaultCargoPercent = 200;
    internal const int MaximumCargoPercent = 300;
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

    internal ProgressSnapshot Read(string nativeSave, string fingerprint)
    {
        string file = SnapshotPath(nativeSave, fingerprint);
        try
        {
            var snapshot = JsonSerializer.Deserialize<ProgressSnapshot>(File.ReadAllBytes(file));
            if (snapshot?.Fish is null || !float.IsFinite(snapshot.ExtraCapacity) ||
                snapshot.ExtraCapacity < 0 || snapshot.Fish.Any(pair => pair.Value < 0))
                throw new JsonException("Invalid mod progress snapshot.");
            return snapshot;
        }
        catch (FileNotFoundException)
        {
            return new ProgressSnapshot();
        }
        catch (DirectoryNotFoundException)
        {
            return new ProgressSnapshot();
        }
    }

    internal void Write(string nativeSave, string fingerprint, ProgressSnapshot snapshot)
    {
        string file = SnapshotPath(nativeSave, fingerprint);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(snapshot));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    private string SnapshotPath(string nativeSave, string fingerprint)
    {
        string identity = Path.GetFullPath(nativeSave).ToUpperInvariant();
        string slot = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(directory, slot, fingerprint + ".json");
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

    internal static float AddCapacity(float extra, float nativeCapacity, float increment, int capPercent)
    {
        float bonusLimit = Math.Clamp(capPercent, MinimumCargoPercent, MaximumCargoPercent) / 100f - 1f;
        return extra + Math.Min(increment, Math.Max(0, nativeCapacity * bonusLimit - extra));
    }
}
