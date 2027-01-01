using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>Archivo de partida, sea una ruta normal o un documento prestado por otro emulador.</summary>
public interface ISaveSource
{
    string Name { get; }
    byte[] Read();
    void Write(byte[] data);
}

/// <summary>Partida abierta junto con los bytes exactos que había en disco.</summary>
public sealed record OpenSave(ISaveSource File, byte[] Original, LoadedSave Loaded)
{
    public SaveFile Save => Loaded.Save;

    public static OpenSave? Open(ISaveSource file, string path)
    {
        var data = file.Read();
        return SaveBytes.Load(data, path) is { } loaded ? new(file, data, loaded) : null;
    }
}

/// <summary>Escribe las dos partidas o ninguna.</summary>
public static class SaveTransaction
{
    /// <param name="backup">Guarda la copia de seguridad; si falla, no se escribe nada.</param>
    /// <returns>null si todo salió bien, o el motivo del fallo.</returns>
    public static string? Commit(OpenSave source, SaveFile newSource, OpenSave dest, SaveFile newDest, Action<string, byte[]> backup)
        => Commit([(source, newSource), (dest, newDest)], backup, null, null);

    /// <summary>Partida a banco: primero se guarda en el banco; si la partida falla, se retira de él.</summary>
    public static string? CommitDeposit(OpenSave source, SaveFile newSource, Bank bank, IReadOnlyList<(int Slot, PKM Pokemon)> entries, Action<string, byte[]> backup)
    {
        var added = new List<int>();
        return Commit([(source, newSource)], backup, () =>
        {
            foreach (var (slot, pk) in entries)
            {
                bank.Add(slot, pk);
                added.Add(slot);
            }
        }, () => added.ForEach(bank.Remove));
    }

    /// <summary>Banco a partida: el banco solo lo suelta cuando la partida ya está escrita.</summary>
    public static string? CommitWithdraw(Bank bank, IEnumerable<int> slots, OpenSave dest, SaveFile newDest, Action<string, byte[]> backup)
    {
        if (Commit([(dest, newDest)], backup, null, null) is { } error)
            return error;
        try
        {
            foreach (int slot in slots)
                bank.Remove(slot);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"El Pokémon llegó al juego, pero no se pudo quitar del banco: {ex.Message}";
        }
    }

    private static string? Commit((OpenSave Old, SaveFile New)[] saves, Action<string, byte[]> backup, Action? before, Action? undo)
    {
        var bytes = new byte[saves.Length][];
        try
        {
            if (saves.Any(z => !z.Old.File.Read().AsSpan().SequenceEqual(z.Old.Original)))
                return "Una de las partidas cambió desde que la abriste. Vuelve a abrirla e inténtalo de nuevo.";
            for (int i = 0; i < saves.Length; i++)
            {
                bytes[i] = saves[i].Old.Loaded.Export(saves[i].New);
                if (!IsFaithful(saves[i].New, bytes[i], saves[i].Old.File.Name))
                    return "La partida resultante no pasó la comprobación. No se guardó nada.";
            }
            foreach (var (old, _) in saves)
                backup(old.File.Name, old.Original);
            before?.Invoke();
        }
        catch (Exception ex)
        {
            try { undo?.Invoke(); } // el banco pudo recibir solo algunos
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"La partida no cambió, pero quedó una copia de un Pokémon en el banco: {ex.Message}"; }
            return $"No se guardó nada: {ex.Message}";
        }

        try
        {
            // Primero el destino: si se corta la energía en medio, el Pokémon queda repetido y no perdido.
            for (int i = saves.Length - 1; i >= 0; i--)
                Write(saves[i].Old.File, bytes[i]);
            return null;
        }
        catch (Exception ex)
        {
            bool restored = true;
            foreach (var (old, _) in saves)
                restored &= TryRestore(old);
            if (!restored)
                return $"Falló el guardado y no se pudo deshacer. Restaura la partida desde Copias de seguridad. {ex.Message}";
            try { undo?.Invoke(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"No se pudo guardar la partida, y quedó una copia del Pokémon en el banco: {ex.Message}"; }
            return $"No se pudo guardar y todo quedó como estaba: {ex.Message}";
        }
    }

    /// <summary>Cambia el archivo entero por otra partida; si falla, lo deja como estaba.</summary>
    public static string? Replace(ISaveSource file, byte[] old, byte[] data)
    {
        try
        {
            Write(file, data);
            return null;
        }
        catch (Exception ex)
        {
            try { Write(file, old); }
            catch (Exception) { return $"Falló la escritura y no se pudo dejar como estaba. Usa «Deshacer un cambio». {ex.Message}"; }
            return $"No se pudo escribir y todo quedó como estaba: {ex.Message}";
        }
    }

    internal static void Write(ISaveSource file, byte[] data)
    {
        file.Write(data);
        if (!file.Read().AsSpan().SequenceEqual(data))
            throw new IOException($"{file.Name} no se escribió completo.");
    }

    private static bool TryRestore(OpenSave save)
    {
        try
        {
            if (!save.File.Read().AsSpan().SequenceEqual(save.Original))
                Write(save.File, save.Original);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsFaithful(SaveFile expected, byte[] data, string name) => SaveBytes.Load(data, name)?.Save is { } actual
        && actual.GetType() == expected.GetType() && SaveBytes.IsIntact(actual) && Contents(actual).SequenceEqual(Contents(expected));

    /// <summary>Mismos Pokémon, sin importar la casilla: los juegos de GB compactan las cajas al guardar.</summary>
    private static IEnumerable<(ushort, uint, uint)> Contents(SaveFile sav)
    {
        var all = new List<(ushort, uint, uint)>();
        for (int i = 0; i < sav.SlotCount; i++)
            Add(sav.GetBoxSlotAtIndex(i));
        for (int i = 0; TradeService.HasParty(sav) && i < sav.PartyCount; i++)
            Add(sav.GetPartySlotAtIndex(i));
        all.Sort();
        return all;

        void Add(PKM pk)
        {
            if (pk.Species != 0)
                all.Add((pk.Species, pk.EXP, pk is GBPKM gb ? gb.DV16 : pk.PID));
        }
    }
}
