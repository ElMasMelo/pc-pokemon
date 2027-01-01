using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>RetroArch junta toda la memoria de un juego de N64 en un .srm; la partida es solo un trozo.</summary>
public static class RetroArchN64Srm
{
    public const int SramOffset = 0x20800, SramSize = 0x8000;
    public const int FlashOffset = SramOffset + SramSize, FlashSize = 0x20000;
    public const int Size = FlashOffset + FlashSize;
}

/// <summary>Partida abierta, con lo necesario para volver a escribir el archivo original completo.</summary>
public sealed class LoadedSave
{
    public SaveFile Save { get; }
    private readonly byte[] _container;
    private readonly int _offset;

    internal LoadedSave(SaveFile save, byte[] container, int offset) => (Save, _container, _offset) = (save, container, offset);

    public byte[] Export(SaveFile edited)
    {
        var data = SaveBytes.Serialize(edited);
        if (_offset < 0)
            return data;
        var result = (byte[])_container.Clone();
        data.CopyTo(result, _offset);
        return result;
    }
}

public static class SaveBytes
{
    public static bool IsSizePlausible(long size) => size == RetroArchN64Srm.Size || SaveUtil.IsSizeValid(size);

    public static LoadedSave? Load(byte[] data, string path)
    {
        if (data.Length == RetroArchN64Srm.Size)
        {
            return Slice(data, RetroArchN64Srm.FlashOffset, RetroArchN64Srm.FlashSize)
                ?? Slice(data, RetroArchN64Srm.SramOffset, RetroArchN64Srm.SramSize);
        }
        // PKHeX trabaja sobre el mismo arreglo; se le da una copia para conservar el original.
        if (!SaveUtil.TryGetSaveFile((byte[])data.Clone(), out var sav, path))
            return null;
        sav.Metadata.SetExtraInfo(path);
        if (sav.Generation <= 3)
            SaveLanguage.TryRevise(sav); // GB y GBA no guardan idioma ni versión exacta.
        return new LoadedSave(sav, data, -1);
    }

    private static LoadedSave? Slice(byte[] data, int offset, int size)
        => SaveUtil.TryGetSaveFile(data.AsSpan(offset, size).ToArray(), out var sav) && sav is SAV_STADIUM or SAV1StadiumJ ? new LoadedSave(sav, data, offset) : null;

    /// <summary>
    /// PKHeX también suma los bloques opcionales de GBA (combate grabado, e-Reader). El juego los ignora si no cuadran:
    /// la partida solo está dañada si falla uno de sus sectores.
    /// </summary>
    public static bool IsIntact(SaveFile sav) => sav.ChecksumsValid
        || (sav is SAV3 && !sav.ChecksumInfo.Split('\n').Any(z => z.StartsWith("Sector", StringComparison.Ordinal)));

    public static byte[] Serialize(SaveFile sav)
    {
        if (sav is IStorageCleanup cleanup)
            cleanup.FixStoragePreWrite();
        return sav.Write().ToArray();
    }
}
