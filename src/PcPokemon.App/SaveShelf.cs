using Android.Content;
using PcPokemon.Engine;
using Uri = Android.Net.Uri;

namespace PcPokemon.App;

/// <param name="Path">Archivo en el teléfono, o null si solo está en la nube.</param>
/// <param name="CloudName">Nombre dentro de la nube, o null si solo está en el teléfono.</param>
public sealed record ShelfItem(StoredSave Save, string? Path, string? CloudName);

/// <summary>Partidas guardadas en Documentos/PcPokemon/Partidas. Ahí también se pueden copiar las del PC por cable.</summary>
public static class SaveShelf
{
    public static readonly string Folder = Path.Combine(Vault.Folder, "Partidas");
    /// <summary>Lo que había en el destino cuando no era una partida que la app sepa deshacer.</summary>
    private static readonly string Replaced = Path.Combine(Vault.Folder, "Reemplazadas");
    private static readonly Dictionary<(string, long, DateTime), StoredSave?> Seen = []; // sin los datos: solo la ficha

    /// <returns>Las partidas, sin sus datos, y cuántos archivos no se reconocieron.</returns>
    public static (List<ShelfItem> Items, int Unknown) List(IEnumerable<StoredSave> cloud)
    {
        Directory.CreateDirectory(Folder);
        var items = new List<ShelfItem>();
        int unknown = 0;
        foreach (var file in new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var key = (file.FullName, file.Length, file.LastWriteTime);
            if (!Seen.TryGetValue(key, out var save))
            {
                var found = SaveBytes.IsSizePlausible(file.Length) ? SaveFiles.Read(File.ReadAllBytes(file.FullName), file.Name, file.LastWriteTime) : null;
                Seen[key] = save = found is null ? null : found with { Data = [] };
            }
            if (save is null)
                unknown++;
            else if (!items.Exists(z => z.Save.Id == save.Id))
                items.Add(new(save, file.FullName, null));
        }
        foreach (var save in cloud)
        {
            int i = items.FindIndex(z => z.Save.Id == save.Id);
            if (i < 0)
                items.Add(new(save, null, save.Name));
            else
                items[i] = items[i] with { CloudName = save.Name };
        }
        return ([.. items.OrderByDescending(z => z.Save.Date)], unknown);
    }

    public static StoredSave Load(ShelfItem item) => item.Path is null ? item.Save with { Data = SaveArchive.Get(Cloud.Read(), item.CloudName!) }
        : SaveFiles.Read(File.ReadAllBytes(item.Path), Path.GetFileName(item.Path), item.Save.Date) ?? throw new InvalidDataException("esa partida ya no se puede leer.");

    public static void Add(StoredSave save)
    {
        if (List([]).Items.Exists(z => z.Save.Id == save.Id))
            return;
        var path = Path.Combine(Folder, SaveArchive.GetFreeName(save.Name, z => File.Exists(Path.Combine(Folder, z))));
        File.WriteAllBytes(path, save.Data);
        File.SetLastWriteTime(path, save.Date);
    }

    /// <summary>My Boy! solo acepta partidas desde una carpeta con este nombre, que el usuario le señala en sus ajustes.</summary>
    public static void PrepareForMyBoy(StoredSave save, GameEntry game)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Vault.Folder, "MyBoy", "save")).FullName;
        File.WriteAllBytes(Path.Combine(folder, Path.GetFileNameWithoutExtension(game.Rom!.Name) + ".sav"), save.Data);
    }

    /// <summary>Pone la partida donde la lee el emulador, con copia de lo que hubiera.</summary>
    /// <returns>null si salió bien, o el motivo del fallo.</returns>
    public static string? Apply(StoredSave save, GameEntry game, GameFile target)
    {
        try
        {
            bool isNew = target.Document is null && !File.Exists(target.Path);
            var old = isNew ? [] : target.Read();
            var data = SaveFiles.Fit(save, old, target.Name);
            if (SaveBytes.Load(old, target.Path) is not null)
            {
                Vault.History.Record($"Importar partida en {game.Title}", [(Vault.Describe(target, game.Title), old)], [], []);
            }
            else if (old.AsSpan().ContainsAnyExcept((byte)0, (byte)0xFF))
            {
                Directory.CreateDirectory(Replaced);
                File.WriteAllBytes(Path.Combine(Replaced, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} {game.Version} {target.Name}"), old);
            }
            if (isNew)
                Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
            var error = SaveTransaction.Replace(target, old, data);
            if (error is not null && isNew)
                File.Delete(target.Path);
            if (error is null)
                Vault.History.Prune();
            return error;
        }
        catch (Exception ex) { return $"No se cambió nada: {ex.Message}"; }
    }
}

/// <summary>
/// La nube es un solo .zip que el usuario crea con el selector de Android en su Drive, OneDrive u otro servicio.
/// La app no ve su cuenta ni sus otros archivos, y no hay que registrar nada.
/// </summary>
public static class Cloud
{
    private const string Key = "nube";
    private static readonly string Copy = Path.Combine(Application.Context.FilesDir!.AbsolutePath, "nube.zip");
    private static readonly Lock Busy = new();

    private static Uri? Address => Prefs.Get(Key) is { } text ? Uri.Parse(text) : null;
    public static bool IsConnected => Address is not null;

    public static string Service => Address?.Authority switch
    {
        null => "",
        var z when z.StartsWith("com.google.android.apps.docs", StringComparison.Ordinal) => "Google Drive",
        var z when z.Contains("skydrive") => "OneDrive",
        var z when z.Contains("dropbox") => "Dropbox",
        _ => "la nube",
    };

    /// <summary>Comprueba que se puede leer y escribir antes de darla por buena.</summary>
    public static void Connect(Uri uri)
    {
        var resolver = Application.Context.ContentResolver!;
        resolver.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        var previous = Prefs.Get(Key);
        try
        {
            lock (Busy)
            {
                var zip = ReadFrom(uri);
                SaveArchive.List(zip); // rechaza un .zip ajeno antes de tocarlo
                if (zip.Length == 0)
                    WriteTo(uri, SaveArchive.Remove([], ""));
                File.Delete(Copy); // era de la nube anterior
                Prefs.Set(Key, uri.ToString());
            }
        }
        catch
        {
            if (previous != uri.ToString())
                resolver.ReleasePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            throw;
        }
    }

    /// <summary>Deja de usarla. El archivo sigue en la cuenta del usuario.</summary>
    public static void Disconnect()
    {
        try { Application.Context.ContentResolver!.ReleasePersistableUriPermission(Address!, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); }
        catch (Java.Lang.SecurityException) { } // ya lo había retirado el usuario
        Prefs.Set(Key, null);
        File.Delete(Copy);
    }

    public static byte[] Read()
    {
        lock (Busy)
        {
            var zip = ReadFrom(Address!);
            // Una nube sin conexión puede responder vacía: escribir encima borraría todas las partidas.
            if (zip.Length == 0 && File.Exists(Copy))
                throw new IOException("la nube respondió vacía. Comprueba tu conexión e inténtalo otra vez.");
            if (zip.Length != 0)
                File.WriteAllBytes(Copy, zip);
            return zip;
        }
    }

    public static byte[] Edit(Func<byte[], byte[]> change)
    {
        lock (Busy)
        {
            var old = Read();
            var zip = change(old);
            SaveArchive.List(zip);
            try { WriteTo(Address!, zip); }
            catch (Exception ex)
            {
                try { WriteTo(Address!, old); }
                catch (Exception)
                {
                    File.WriteAllBytes(Path.Combine(Vault.Folder, "Copia de la nube.zip"), old);
                    throw new IOException($"{ex.Message} Lo que había en la nube quedó en Documentos/PcPokemon/Copia de la nube.zip.");
                }
                throw;
            }
            File.WriteAllBytes(Copy, zip);
            return zip;
        }
    }

    private static byte[] ReadFrom(Uri uri) => ToFile(uri).Read();

    private static void WriteTo(Uri uri, byte[] zip)
    {
        var file = ToFile(uri);
        file.Write(zip);
        if (!file.Read().AsSpan().SequenceEqual(zip))
            throw new IOException("la nube no guardó el archivo completo.");
    }

    private static GameFile ToFile(Uri uri) => new("", "la nube", 0, 0, uri.ToString());
}
