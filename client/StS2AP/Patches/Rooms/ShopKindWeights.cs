using MegaCrit.Sts2.Core.Entities.Players;

namespace StS2AP.Patches;

/// <summary>The weighted slot-kind rolls shared by Random Shop Cards and Random Shop Stock.</summary>
internal static class ShopKindWeights
{
    /// <summary>The positive weights from a YAML weight table, keyed by the kinds they name.</summary>
    internal static Dictionary<TKind, int> Parse<TKind>(Dictionary<string, int> source)
        where TKind : struct, Enum
    {
        var weights = new Dictionary<TKind, int>();
        foreach ((string name, int weight) in source)
        {
            if (Enum.TryParse(name, ignoreCase: true, out TKind kind) && weight > 0)
                weights[kind] = weight;
        }
        return weights;
    }

    internal static TKind Roll<TKind>(Player player, Dictionary<TKind, int> weights)
        where TKind : struct, Enum
    {
        int roll = player.PlayerRng.Shops.NextInt(weights.Values.Sum());
        // Walk the kinds in a fixed order so every replica maps the roll to the same kind.
        foreach (TKind kind in Enum.GetValues<TKind>())
        {
            if (!weights.TryGetValue(kind, out int weight))
                continue;
            if (roll < weight)
                return kind;
            roll -= weight;
        }
        throw new InvalidOperationException($"Weighted {typeof(TKind).Name} roll fell outside the weights.");
    }
}
