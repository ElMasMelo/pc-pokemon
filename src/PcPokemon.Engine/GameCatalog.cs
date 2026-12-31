using PKHeX.Core;
using static PKHeX.Core.GameVersion;

namespace PcPokemon.Engine;

/// <param name="Color">Color de la edición (ARGB).</param>
/// <param name="Mascot">Pokémon de la portada, para cuando no hay imagen.</param>
/// <param name="Cover">Nombre del archivo en thumbnails.libretro.com; null si allí no existe.</param>
public sealed record GameInfoEntry(GameVersion Version, string Title, string Console, uint Color, Species Mascot, string? Cover);

public static class GameCatalog
{
    public static readonly IReadOnlyList<string> Consoles = ["Game Boy", "Game Boy Color", "Game Boy Advance", "Nintendo 64", "GameCube", "Nintendo DS", "Nintendo 3DS", "Switch", "Wii"];

    private static readonly GameInfoEntry[] Games =
    [
        new(RD, "Pokémon Rojo", "Game Boy", 0xFFC8342C, Species.Charizard, "Pokemon - Edicion Roja (Spain)"),
        new(GN, "Pokémon Verde", "Game Boy", 0xFF3C8C44, Species.Venusaur, "Pocket Monsters - Midori (Japan) (SGB Enhanced)"),
        new(BU, "Pokémon Azul", "Game Boy", 0xFF3058B0, Species.Blastoise, "Pokemon - Edicion Azul (Spain)"),
        new(YW, "Pokémon Amarillo", "Game Boy", 0xFFE8B820, Species.Pikachu, "Pokemon - Edicion Amarilla (Spain)[CGB-SGB]"),
        new(RBY, "Pokémon Rojo / Azul", "Game Boy", 0xFF7A4C84, Species.Charizard, "Pokemon - Edicion Roja (Spain)"),
        new(GD, "Pokémon Oro", "Game Boy Color", 0xFFC89428, Species.HoOh, "Pokemon - Edicion Oro (Spain)[GBC][SGB]"),
        new(SI, "Pokémon Plata", "Game Boy Color", 0xFF8898A8, Species.Lugia, "Pokemon - Edicion Plata (Spain)[GBC][SGB]"),
        new(GS, "Pokémon Oro / Plata", "Game Boy Color", 0xFFB09048, Species.HoOh, "Pokemon - Edicion Oro (Spain)[GBC][SGB]"),
        new(C, "Pokémon Cristal", "Game Boy Color", 0xFF4898B8, Species.Suicune, "Pokemon - Edicion Cristal (Spain)"),
        new(R, "Pokémon Rubí", "Game Boy Advance", 0xFFB82840, Species.Groudon, "Pokemon - Edicion Rubi (Spain)"),
        new(S, "Pokémon Zafiro", "Game Boy Advance", 0xFF2850A8, Species.Kyogre, "Pokemon - Edicion Zafiro (Spain)"),
        new(RS, "Pokémon Rubí / Zafiro", "Game Boy Advance", 0xFF703C74, Species.Groudon, "Pokemon - Edicion Rubi (Spain)"),
        new(E, "Pokémon Esmeralda", "Game Boy Advance", 0xFF20805C, Species.Rayquaza, "Pokemon - Edicion Esmeralda (Spain)"),
        new(FR, "Pokémon Rojo Fuego", "Game Boy Advance", 0xFFD85028, Species.Charizard, "Pokemon - Edicion Rojo Fuego (Spain)"),
        new(LG, "Pokémon Verde Hoja", "Game Boy Advance", 0xFF58A038, Species.Venusaur, "Pokemon - Edicion Verde Hoja (Spain)"),
        new(FRLG, "Pokémon Rojo Fuego / Verde Hoja", "Game Boy Advance", 0xFFA87830, Species.Charizard, "Pokemon - Edicion Rojo Fuego (Spain)"),
        new(StadiumJ, "Pokémon Stadium (Japón)", "Nintendo 64", 0xFF5868A0, Species.Mewtwo, null),
        new(Stadium, "Pokémon Stadium", "Nintendo 64", 0xFF4860A8, Species.Mewtwo, "Pokemon Stadium (USA) (Rev 1)"),
        new(Stadium2, "Pokémon Stadium 2", "Nintendo 64", 0xFFA88830, Species.Lugia, "Pokemon Stadium 2 (USA)"),
        new(COLO, "Pokémon Colosseum", "GameCube", 0xFFA06830, Species.Entei, "Pokemon Colosseum (USA)"),
        new(XD, "Pokémon XD", "GameCube", 0xFF584888, Species.Lugia, "Pokemon XD - Gale of Darkness (USA)"),
        new(RSBOX, "Pokémon Box", "GameCube", 0xFF3C7CA0, Species.Azurill, "Pokemon Box - Ruby _ Sapphire (USA) (Rev 1)"),
        new(D, "Pokémon Diamante", "Nintendo DS", 0xFF4878B0, Species.Dialga, "Pokemon - Edicion Diamante (Spain) (Rev 5)"),
        new(P, "Pokémon Perla", "Nintendo DS", 0xFFB87898, Species.Palkia, "Pokemon - Edicion Perla (Spain) (Rev 5)"),
        new(DP, "Pokémon Diamante / Perla", "Nintendo DS", 0xFF7C78A8, Species.Dialga, "Pokemon - Edicion Diamante (Spain) (Rev 5)"),
        new(Pt, "Pokémon Platino", "Nintendo DS", 0xFF707884, Species.Giratina, "Pokemon - Platinum Version (USA)"),
        new(HG, "Pokémon HeartGold", "Nintendo DS", 0xFFC08C28, Species.HoOh, "Pokemon - Edicion Oro HeartGold (Spain)"),
        new(SS, "Pokémon SoulSilver", "Nintendo DS", 0xFF7C90A8, Species.Lugia, "Pokemon - SoulSilver Version (USA, Australia)"),
        new(BATREV, "Pokémon Battle Revolution", "Wii", 0xFF3870A0, Species.Dialga, null),
        new(B, "Pokémon Negro", "Nintendo DS", 0xFF383C44, Species.Reshiram, "Pokemon - Edicion Negra (Spain) (NDSi Enhanced)"),
        new(W, "Pokémon Blanco", "Nintendo DS", 0xFF9098A0, Species.Zekrom, "Pokemon - White Version (USA, Europe) (NDSi Enhanced)"),
        new(B2, "Pokémon Negro 2", "Nintendo DS", 0xFF28506C, Species.Kyurem, "Pokemon - Edicion Negra 2 (Spain) (NDSi Enhanced)"),
        new(W2, "Pokémon Blanco 2", "Nintendo DS", 0xFFB06060, Species.Kyurem, "Pokemon - Edicion Blanca 2 (Spain) (NDSi Enhanced)"),
        new(X, "Pokémon X", "Nintendo 3DS", 0xFF2C64A8, Species.Xerneas, "Pokemon X (USA)"),
        new(Y, "Pokémon Y", "Nintendo 3DS", 0xFFB83440, Species.Yveltal, "Pokemon Y (USA)"),
        new(OR, "Pokémon Rubí Omega", "Nintendo 3DS", 0xFFC03828, Species.Groudon, "Pokemon Omega Ruby (USA)"),
        new(AS, "Pokémon Zafiro Alfa", "Nintendo 3DS", 0xFF2858A8, Species.Kyogre, "Pokemon Alpha Sapphire (USA)"),
        new(SN, "Pokémon Sol", "Nintendo 3DS", 0xFFD87828, Species.Solgaleo, "Pokemon Sun (USA) (En,Ja,Fr,De,Es,It,Zh,Ko)"),
        new(MN, "Pokémon Luna", "Nintendo 3DS", 0xFF5C50A0, Species.Lunala, "Pokemon Moon (USA) (En,Ja,Fr,De,Es,It,Zh,Ko)"),
        new(US, "Pokémon Ultrasol", "Nintendo 3DS", 0xFFC86020, Species.Necrozma, "Pokemon Ultra Sun (Europe) (En,Ja,Fr,De,Es,It,Zh,Ko)"),
        new(UM, "Pokémon Ultraluna", "Nintendo 3DS", 0xFF503C90, Species.Necrozma, "Pokemon Ultra Moon (USA) (En,Ja,Fr,De,Es,It,Zh,Ko)"),
        new(GP, "Let's Go, Pikachu!", "Switch", 0xFFD8A020, Species.Pikachu, null),
        new(GE, "Let's Go, Eevee!", "Switch", 0xFFA87040, Species.Eevee, null),
        new(SW, "Pokémon Espada", "Switch", 0xFF2888B0, Species.Zacian, null),
        new(SH, "Pokémon Escudo", "Switch", 0xFFB02C5C, Species.Zamazenta, null),
        new(BD, "Pokémon Diamante Brillante", "Switch", 0xFF3C88B8, Species.Dialga, null),
        new(SP, "Pokémon Perla Reluciente", "Switch", 0xFFC0709C, Species.Palkia, null),
        new(PLA, "Leyendas Pokémon: Arceus", "Switch", 0xFF486888, Species.Arceus, null),
        new(SL, "Pokémon Escarlata", "Switch", 0xFFC83028, Species.Koraidon, null),
        new(VL, "Pokémon Púrpura", "Switch", 0xFF704498, Species.Miraidon, null),
        new(ZA, "Leyendas Pokémon: Z-A", "Switch", 0xFF28886C, Species.Zygarde, null),
    ];

    public static GameInfoEntry Get(SaveFile sav) => Get(sav switch
    {
        SAV3Colosseum => COLO,
        SAV3XD => XD,
        SAV3RSBox => RSBOX,
        SAV4BR => BATREV,
        SAV1StadiumJ => StadiumJ,
        SAV1Stadium => Stadium,
        SAV2Stadium => Stadium2,
        _ => sav.Version,
    });

    public static GameInfoEntry Get(GameVersion version) => Array.Find(Games, z => z.Version == version)
        ?? Array.Find(Games, z => z.Version is RBY or GS or RS or FRLG or DP && z.Version.Contains(version))
        ?? new(version, $"Pokémon ({version})", "Otros", 0xFF607080, Species.Bulbasaur, null);

    public static string? GetCoverUrl(GameInfoEntry game)
    {
        if (game.Cover is null)
            return null;
        var system = $"Nintendo - {game.Console}";
        return $"https://thumbnails.libretro.com/{Uri.EscapeDataString(system)}/Named_Boxarts/{Uri.EscapeDataString(game.Cover)}.png";
    }
}
