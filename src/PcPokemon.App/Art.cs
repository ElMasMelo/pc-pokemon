using System.Text;
using Android.Graphics;
using PcPokemon.Engine;
using PKHeX.Core;
using Path = System.IO.Path;

namespace PcPokemon.App;

/// <summary>Imágenes: sprites y fondos de PKHeX, y portadas descargadas una sola vez.</summary>
public static class Art
{
    private static readonly Android.Util.LruCache Cache = new(600);
    private static readonly HashSet<string> Assets = [.. Application.Context.Assets!.List("spr")!.Select(z => "spr/" + z), .. Application.Context.Assets!.List("box")!.Select(z => "box/" + z), .. Application.Context.Assets!.List("ball")!.Select(z => "ball/" + z), .. Application.Context.Assets!.List("ribbon")!.Select(z => "ribbon/" + z)];

    private static Bitmap? Load(string name)
    {
        if (Cache.Get(name) is Bitmap hit)
            return hit;
        if (!Assets.Contains(name))
            return null;
        using var stream = Application.Context.Assets!.Open(name);
        var bitmap = BitmapFactory.DecodeStream(stream);
        if (bitmap is not null && name.StartsWith("spr/", StringComparison.Ordinal))
            bitmap = Trim(bitmap);
        if (bitmap is not null)
            Cache.Put(name, bitmap);
        return bitmap;
    }

    /// <summary>Quita el margen transparente para que el Pokémon llene su casilla.</summary>
    private static Bitmap Trim(Bitmap image)
    {
        int w = image.Width, h = image.Height, left = w, top = h, right = -1, bottom = -1;
        var pixels = new int[w * h];
        image.GetPixels(pixels, 0, w, 0, 0, w, h);
        for (int i = 0; i < pixels.Length; i++)
        {
            if ((uint)pixels[i] >> 24 < 16)
                continue;
            (left, right) = (Math.Min(left, i % w), Math.Max(right, i % w));
            (top, bottom) = (Math.Min(top, i / w), Math.Max(bottom, i / w));
        }
        return right < 0 ? image : Bitmap.CreateBitmap(image, left, top, right - left + 1, bottom - top + 1);
    }

    public static Bitmap? PokeBall => Load("ball/_ball4.png");

    public static Bitmap? Ball(PKM pk) => pk.Format < 3 ? null : Load($"ball/_ball{pk.Ball}.png");

    public static Bitmap? Ribbon(string name) => Load($"ribbon/{name}.png");

    public static Bitmap? Sprite(PKM pk)
    {
        if (pk.IsEgg)
            return Load("spr/b_egg.png");
        return Sprite(pk.Species, pk.Form, pk.Gender, pk is IFormArgument f ? f.FormArgument : 0, pk.Context, pk.IsShiny);
    }

    public static Bitmap? Sprite(ushort species, byte form, byte gender, uint argument, EntityContext context, bool shiny)
    {
        var name = GetSpriteName(species, form, gender, argument, context);
        // Pixel art en los juegos clásicos, ilustración en los de Switch.
        string[] sets = context.Generation >= 8 ? ["a", "b"] : ["b", "a"];
        foreach (var file in new[] { name, species.ToString() })
        {
            foreach (var set in sets)
            {
                if (shiny && Load($"spr/{set}_{file}s.png") is { } s)
                    return s;
            }
            foreach (var set in sets)
            {
                if (Load($"spr/{set}_{file}.png") is { } n)
                    return n;
            }
        }
        return Load("spr/b_unknown.png");
    }

    /// <summary>Adaptado de PKHeX.Drawing.PokeSprite/SpriteName.cs (GPLv3).</summary>
    private static string GetSpriteName(ushort species, byte form, byte gender, uint argument, EntityContext context)
    {
        if ((Species)species is Species.Mothim or Species.Scatterbug or Species.Spewpa or Species.Rockruff or Species.Mimikyu or Species.Sinistea or Species.Polteageist
            or Species.Urshifu or Species.Dudunsparce or Species.Poltchageist or Species.Sinistcha)
            form = 0;
        if (species == (int)Species.Xerneas && context == EntityContext.Gen9a)
            form = 1;
        var sb = new StringBuilder(12).Append(species);
        if (form != 0)
        {
            sb.Append('-').Append(form);
            if (species == (int)Species.Pikachu && context == EntityContext.Gen6)
                sb.Append('c');
            else if ((species == (int)Species.Pikachu && form == 8) || (species == (int)Species.Eevee && form == 1))
                sb.Append('p');
        }
        if (gender == 1 && (Species)species is Species.Hippopotas or Species.Hippowdon or Species.Unfezant or Species.Frillish or Species.Jellicent or Species.Pyroar)
            sb.Append('f');
        if (species == (int)Species.Alcremie)
            sb.Append(form == 0 ? "-0-" : "-").Append(argument);
        return sb.ToString();
    }

    /// <summary>Fondo que esa caja tiene dentro del juego. Adaptado de PKHeX.Drawing.Misc/WallpaperUtil.cs (GPLv3).</summary>
    public static Bitmap? Wallpaper(SaveFile sav, int box)
    {
        if (sav is SAV9ZA)
            return Load("box/box_wp02bdsp.png");
        if (sav is SAV8LA)
            return Load("box/box_wp01bdsp.png");
        int index = 1 + (sav is SAV3Colosseum or SAV3XD ? box : sav is SAV4BR ? box % 16 : sav is IBoxDetailWallpaper wp ? wp.GetBoxWallpaper(box) : -1);
        if (index == 0)
            return null;
        var suffix = sav switch
        {
            SAV3Colosseum => "colo",
            SAV3XD => "xd",
            SAV3E => "e",
            SAV3FRLG when index > 12 => "frlg",
            SAV3 or SAV3RSBox => "rs",
            SAV4Pt when index > 16 => "pt",
            SAV4HGSS when index > 16 => "hgss",
            SAV5B2W2 when index > 16 => "b2w2",
            SAV6AO when index > 16 => "ao",
            _ => sav.Context switch
            {
                EntityContext.Gen4 => "dp", EntityContext.Gen5 => "bw", EntityContext.Gen6 or EntityContext.Gen7 => "xy",
                EntityContext.Gen8 => "swsh", EntityContext.Gen8b => "bdsp", EntityContext.Gen9 => "sv", _ => "",
            },
        };
        var variant = index != 20 ? "" : sav.Version switch { GameVersion.SL => "_n", GameVersion.VL => "_u", _ => "" };
        return Load($"box/box_wp{index:00}{suffix}{variant}.png") ?? Load("box/box_wp16xy.png");
    }

    public static Bitmap? BankWallpaper(int box) => Load($"box/box_wp{box % 16 + 1:00}xy.png");

    private static readonly string CoverFolder = Directory.CreateDirectory(Path.Combine(Application.Context.FilesDir!.AbsolutePath, "covers")).FullName;

    public static string CustomCoverPath(GameVersion version) => Path.Combine(CoverFolder, $"{version}-propia.png");

    public static void ForgetCover(GameVersion version) => Cache.Remove($"cover/{version}");

    public static Bitmap? CachedCover(GameVersion version) => Cache.Get($"cover/{version}") as Bitmap;

    public static async Task<Bitmap?> CoverAsync(GameInfoEntry game)
    {
        if (CachedCover(game.Version) is { } hit)
            return hit;
        string custom = CustomCoverPath(game.Version), path = Path.Combine(CoverFolder, $"{game.Version}.png");
        if (File.Exists(custom))
            path = custom;
        if (!File.Exists(path))
        {
            if (GameCatalog.GetCoverUrl(game) is not { } url || !await Web.DownloadAsync(url, path))
                return null;
        }
        var bitmap = await Task.Run(() => Decode(path));
        if (bitmap is not null)
            Cache.Put($"cover/{game.Version}", bitmap);
        return bitmap;
    }

    private static Bitmap? Decode(string path)
    {
        var options = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(path, options);
        options.InSampleSize = Math.Max(1, Math.Max(options.OutWidth, options.OutHeight) / 512);
        options.InJustDecodeBounds = false;
        return BitmapFactory.DecodeFile(path, options);
    }
}
