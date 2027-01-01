using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Sprite">Nombre de su dibujo en PKHeX.</param>
public sealed record OwnedRibbon(string Name, string Sprite);

public static class Ribbons
{
    private static readonly string[] Ranks = ["", "Super", "Hyper", "Master"];

    /// <summary>Las cintas e insignias que lleva puestas, con un renglón por cada una que se ganó.</summary>
    public static IReadOnlyList<OwnedRibbon> Of(PKM pk)
    {
        var result = new List<OwnedRibbon>();
        foreach (var ribbon in RibbonInfo.GetRibbonInfo(pk))
        {
            if (ribbon.HasRibbon)
                result.Add(Get(ribbon.Name));
            else if (ribbon.RibbonCount > 0 && ribbon.MaxCount == Ranks.Length) // concursos de GBA: se guarda el nivel más alto
                result.AddRange(Ranks.Take(ribbon.RibbonCount).Select(z => Get(ribbon.Name.Replace("Count", "") + z)));
            else if (ribbon.RibbonCount > 0 && Get(ribbon.Name) is var memory)
                result.Add(new($"{memory.Name}: {ribbon.RibbonCount}", memory.Sprite + (ribbon.RibbonCount >= ribbon.MaxCount ? "2" : "")));
        }
        return result;

        static OwnedRibbon Get(string key) => new(GameInfo.Strings.Ribbons.GetNameSafe(key, out var text) ? text : key, key.ToLowerInvariant());
    }
}
